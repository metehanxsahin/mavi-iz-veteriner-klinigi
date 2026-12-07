using Microsoft.EntityFrameworkCore;
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;

namespace MaviIz.Web.Services;

/// <summary>
/// Klinik çalışma saatleri, veteriner yetkinlik ve müsaitlikleri, 15 dakikalık başlangıç adımı,
/// hizmet süresi ve aktif randevu (<see cref="RandevuDurumu.Bekliyor"/> / <see cref="RandevuDurumu.Onaylandi"/>)
/// doluluğunu birleştirerek uygun saat listesi ile randevu kaydetme anındaki kontrolü
/// tek kural kaynağında birleştiren servis.
/// </summary>
public sealed class RandevuUygunlukServisi : IRandevuUygunlukServisi
{
    /// <summary>Takvimde üretilen ve kabul edilen başlangıç saatleri arasındaki dakika adımı.</summary>
    public const int SlotAdimDakika = 15;

    private const int GunlukToplamDakika = 24 * 60;

    private readonly ApplicationDbContext _baglam;
    private readonly IKlinikSaatServisi _saatServisi;

    /// <summary>
    /// Veritabanı bağlamını ve İstanbul saat dilimi servisini alır.
    /// </summary>
    public RandevuUygunlukServisi(
        ApplicationDbContext baglam,
        IKlinikSaatServisi saatServisi)
    {
        _baglam = baglam;
        _saatServisi = saatServisi;
    }

    /// <summary>
    /// Kliniğin açık olduğu aralıklarla hekimin haftalık müsaitlik aralıklarının
    /// her iki tarafın da açık olduğu gerçek çalışma kesişimlerini üretir.
    /// </summary>
    public static IReadOnlyList<SaatAraligi> AraliklariKesisimle(
        IReadOnlyList<SaatAraligi> klinikAraliklari,
        IReadOnlyList<SaatAraligi> hekimAraliklari)
    {
        var kesisimler = new List<SaatAraligi>();

        foreach (var klinik in klinikAraliklari)
        {
            foreach (var hekim in hekimAraliklari)
            {
                var baslangic = klinik.BaslangicSaati > hekim.BaslangicSaati
                    ? klinik.BaslangicSaati
                    : hekim.BaslangicSaati;
                var bitis = klinik.BitisSaati < hekim.BitisSaati
                    ? klinik.BitisSaati
                    : hekim.BitisSaati;

                if (baslangic < bitis)
                {
                    kesisimler.Add(new SaatAraligi(baslangic, bitis));
                }
            }
        }

        return kesisimler
            .OrderBy(a => a.BaslangicSaati)
            .ThenBy(a => a.BitisSaati)
            .ToList();
    }

    /// <summary>
    /// İki yarı açık zaman aralığının (<c>[baslangic, bitis)</c>) zaman paylaşıp paylaşmadığını
    /// sıkı küçüktür karşılaştırmasıyla denetler.
    /// </summary>
    public static bool AraliklarCakisiyorMu(
        DateTime yeniBaslangicUtc,
        DateTime yeniBitisUtc,
        DateTime eskiBaslangicUtc,
        DateTime eskiBitisUtc) =>
        // SIKI KARŞILAŞTIRMA ÖRNEĞİ (10.00–10.30 dolu randevu varken 30 dakikalık yeni hizmet):
        // - Yeni başlangıç 10.15 (10.15–10.45): 10.15 < 10.30 (Doğru) VE 10.00 < 10.45 (Doğru) => ÇAKIŞIR (10.15 dolu).
        // - Yeni başlangıç 10.30 (10.30–11.00): 10.30 < 10.30 (Yanlış!) => ÇAKIŞMAZ (10.30 uygun).
        // Sınırda "<=" kullanılsaydı 10.30'daki ardışık muayene haksız yere reddedilirdi.
        yeniBaslangicUtc < eskiBitisUtc && eskiBaslangicUtc < yeniBitisUtc;

    /// <summary>
    /// Giriş: Hizmet kimliği (<paramref name="hizmetId"/>), İstanbul yerel tarihi (<paramref name="klinikYerelTarihi"/>)
    /// ve varsa düzenleme sırasında hariç tutulacak <paramref name="haricTutulacakRandevuId"/> bilgisini alır.
    /// Dönüş: Yetkin hekim listesiyle her hekim için 15 dakikalık uygun saat seçeneklerini içeren
    /// <see cref="GunlukUygunlukSonucu"/> nesnesi döndürür.
    /// Saat Dilimi Kuralı: Klinik/hekim çalışma aralıkları <c>Europe/Istanbul</c> yerel saatindedir; aday her saat
    /// <see cref="IKlinikSaatServisi.YereldenUtcYeCevir(DateOnly, TimeOnly)"/> ile UTC'ye dönüştürülür,
    /// <see cref="IKlinikSaatServisi.SimdiUtc"/> ile karşılaştırılır ve SQLite'ta UTC tutulan randevularla kıyaslanır.
    /// </summary>
    public async Task<IslemSonucu<GunlukUygunlukSonucu>> UygunSaatleriHesaplaAsync(
        int hizmetId,
        DateOnly klinikYerelTarihi,
        int? haricTutulacakRandevuId = null,
        CancellationToken iptal = default)
    {
        var hizmet = await _baglam.Hizmetler
            .AsNoTracking()
            .FirstOrDefaultAsync(h => h.Id == hizmetId, iptal);

        if (hizmet is null)
        {
            return IslemSonucu<GunlukUygunlukSonucu>.BulunamadiIslem(
                "Uygunluk hesaplanacak hizmet bulunamadı.");
        }

        if (!hizmet.AktifMi || hizmet.SureDakika <= 0)
        {
            return IslemSonucu<GunlukUygunlukSonucu>.Gecersiz(
                $"'{hizmet.Ad}' hizmeti şu anda randevu alımına kapalı veya süresi geçersiz.");
        }

        var gun = klinikYerelTarihi.DayOfWeek;

        var klinikHamAraliklari = await _baglam.KlinikCalismaAraliklari
            .AsNoTracking()
            .Where(a => a.KlinikId == hizmet.KlinikId && a.Gun == gun)
            .Select(a => new { a.BaslangicSaati, a.BitisSaati })
            .ToListAsync(iptal);

        var klinikAraliklari = klinikHamAraliklari
            .Select(a => new SaatAraligi(a.BaslangicSaati, a.BitisSaati))
            .OrderBy(a => a.BaslangicSaati)
            .ToList();

        // Hizmeti verebilen hekimler ara tablo üzerinden doğrudan SQLite veritabanında LINQ ile filtrelenir;
        // bu hizmeti sunmayan hekimler sonuç kümesine hiç alınmaz.
        var yetkinHekimler = await _baglam.Veterinerler
            .AsNoTracking()
            .Where(v => v.KlinikId == hizmet.KlinikId
                && v.VeterinerHizmetleri.Any(vh => vh.HizmetId == hizmetId))
            .Select(v => new
            {
                v.Id,
                v.AdSoyad,
                v.Unvan,
                GunMusaitlikleri = v.MusaitlikAraliklari
                    .Where(m => m.Gun == gun)
                    .Select(m => new { m.BaslangicSaati, m.BitisSaati })
                    .ToList()
            })
            .ToListAsync(iptal);

        var turkceSiralamasi = StringComparer.Create(ParaBirimiDonusturucu.TurkceKultur, ignoreCase: true);
        var siraliHekimler = yetkinHekimler
            .OrderBy(v => v.AdSoyad, turkceSiralamasi)
            .ThenBy(v => v.Id)
            .ToList();

        var hekimSonuclari = new List<HekimUygunlukBilgisi>(siraliHekimler.Count);

        // Klinik seçilen günde kapalıysa veya bu hizmeti veren hiç hekim yoksa uygun saat listesi boştur.
        if (klinikAraliklari.Count == 0 || siraliHekimler.Count == 0)
        {
            foreach (var hekim in siraliHekimler)
            {
                hekimSonuclari.Add(new HekimUygunlukBilgisi(hekim.Id, hekim.AdSoyad, hekim.Unvan, []));
            }

            return IslemSonucu<GunlukUygunlukSonucu>.Tamam(new GunlukUygunlukSonucu(
                hizmet.Id,
                hizmet.Ad,
                hizmet.SureDakika,
                hizmet.UcretKurus,
                klinikYerelTarihi,
                _saatServisi.SaatDilimiKimligi,
                hekimSonuclari));
        }

        // Yerel takvim gününün tam sınırlarını UTC'ye çevirerek ilgili gündeki tekil doluluk sorgusunu daraltırız.
        var gunBaslangicUtc = _saatServisi.YereldenUtcYeCevir(klinikYerelTarihi, TimeOnly.MinValue);
        var gunBitisUtc = _saatServisi.YereldenUtcYeCevir(klinikYerelTarihi.AddDays(1), TimeOnly.MinValue);
        var hekimIdleri = siraliHekimler.Select(h => h.Id).ToList();

        // Yalnızca Bekliyor ve Onaylandi randevular saati tutar; Reddedildi kayıtlar sorguya girmediğinden
        // reddedilen bir randevunun saati hemen yeniden randevuya açılır.
        var doluRandevular = await _baglam.Randevular
            .AsNoTracking()
            .Where(r => hekimIdleri.Contains(r.VeterinerId)
                && (r.Durum == RandevuDurumu.Bekliyor || r.Durum == RandevuDurumu.Onaylandi)
                && r.BaslangicUtc < gunBitisUtc
                && gunBaslangicUtc < r.BitisUtc
                && (!haricTutulacakRandevuId.HasValue || r.Id != haricTutulacakRandevuId.Value))
            .Select(r => new { r.VeterinerId, r.BaslangicUtc, r.BitisUtc })
            .ToListAsync(iptal);

        var randevuSozlugu = doluRandevular
            .GroupBy(r => r.VeterinerId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(r => (r.BaslangicUtc, r.BitisUtc)).ToList());

        var simdiUtc = _saatServisi.SimdiUtc;

        foreach (var hekim in siraliHekimler)
        {
            var hekimGunAraliklari = hekim.GunMusaitlikleri
                .Select(m => new SaatAraligi(m.BaslangicSaati, m.BitisSaati))
                .OrderBy(a => a.BaslangicSaati)
                .ToList();

            // 1. BLOK — Klinik açık saatleri ile hekim müsaitlik aralıklarının kesişimi:
            // Örneğin klinik 09.00–12.00 ve 13.00–17.00 açık, hekim ise 10.00–15.00 müsaitse
            // kesişim yalnızca [10.00–12.00] ve [13.00–15.00] olur; öğle arası 12.00–13.00 elenir.
            var kesisimAraliklari = AraliklariKesisimle(klinikAraliklari, hekimGunAraliklari);
            randevuSozlugu.TryGetValue(hekim.Id, out var hekiminDoluRandevulari);

            var uygunSaatler = new List<UygunSaatSecenegi>();

            foreach (var aralik in kesisimAraliklari)
            {
                var aralikBaslangicDk = DakikayaCevir(aralik.BaslangicSaati);
                var aralikBitisDk = DakikayaCevir(aralik.BitisSaati);

                // İlk aday başlangıcı en yakın 15 dakikalık dilime (:00, :15, :30, :45) hizalarız.
                var adayBaslangicDk = ((aralikBaslangicDk + SlotAdimDakika - 1) / SlotAdimDakika) * SlotAdimDakika;

                // 2. BLOK — 15 dakikalık başlangıç seçenekleri ve hizmet süresinin eklenmesi:
                // Her adımda aday başlangıca hizmet.SureDakika eklenir; hizmetin tamamı öğle arası veya
                // kapanış öncesindeki kesişim aralığına sığmıyorsa (ör. 17.00 kapanışında 30 dk hizmet için
                // 16.45 → 17.15 olur) döngü koşulu gereği bu saat seçeneklere eklenmez.
                while (adayBaslangicDk + hizmet.SureDakika <= aralikBitisDk
                    && adayBaslangicDk + hizmet.SureDakika <= GunlukToplamDakika)
                {
                    var adayBaslangicSaati = DakikadanSaate(adayBaslangicDk);
                    var adayBitisSaati = DakikadanSaate(adayBaslangicDk + hizmet.SureDakika);
                    var adayBaslangicUtc = _saatServisi.YereldenUtcYeCevir(klinikYerelTarihi, adayBaslangicSaati);
                    var adayBitisUtc = adayBaslangicUtc.AddMinutes(hizmet.SureDakika);

                    // 3. BLOK — Geçmiş saatlerin ve dolu randevu aralıklarının elenmesi:
                    // Klinik saatine göre şu an veya geçmişte kalmış saatler elenir; ardından hekimin
                    // Bekliyor / Onaylandi durumundaki randevularıyla çakışan aday aralıklar çıkarılır.
                    var gecmisMi = adayBaslangicUtc <= simdiUtc;
                    var cakisiyorMu = hekiminDoluRandevulari is not null && hekiminDoluRandevulari.Any(dolu =>
                        AraliklarCakisiyorMu(adayBaslangicUtc, adayBitisUtc, dolu.BaslangicUtc, dolu.BitisUtc));

                    if (!gecmisMi && !cakisiyorMu)
                    {
                        uygunSaatler.Add(new UygunSaatSecenegi(
                            adayBaslangicSaati,
                            adayBitisSaati,
                            adayBaslangicUtc,
                            adayBitisUtc));
                    }

                    adayBaslangicDk += SlotAdimDakika;
                }
            }

            hekimSonuclari.Add(new HekimUygunlukBilgisi(hekim.Id, hekim.AdSoyad, hekim.Unvan, uygunSaatler));
        }

        return IslemSonucu<GunlukUygunlukSonucu>.Tamam(new GunlukUygunlukSonucu(
            hizmet.Id,
            hizmet.Ad,
            hizmet.SureDakika,
            hizmet.UcretKurus,
            klinikYerelTarihi,
            _saatServisi.SaatDilimiKimligi,
            hekimSonuclari));
    }

    /// <summary>
    /// Giriş: Seçilen hizmet, veteriner, İstanbul yerel tarihi ve başlangıç saatini alır.
    /// Dönüş: Takvim listelemesiyle birebir aynı 15 dakikalık adım, kesişim, sığma, geçmiş zaman ve
    /// sıkı çakışma kurallarını uygulayarak kaydetme anı için doğrulanmış zaman aralığını döndürür.
    /// </summary>
    public async Task<IslemSonucu<RandevuZamanAraligiBilgisi>> RandevuZamaniUygunMuAsync(
        int hizmetId,
        int veterinerId,
        DateOnly klinikYerelTarihi,
        TimeOnly baslangicSaati,
        int? haricTutulacakRandevuId = null,
        CancellationToken iptal = default)
    {
        if (!OnBesDakikaAdimindaMi(baslangicSaati))
        {
            return IslemSonucu<RandevuZamanAraligiBilgisi>.Gecersiz(
                "Randevu başlangıç saati 15 dakikalık adımlarla seçilmelidir (ör. 10:00, 10:15, 10:30).");
        }

        var hizmet = await _baglam.Hizmetler
            .AsNoTracking()
            .FirstOrDefaultAsync(h => h.Id == hizmetId, iptal);

        if (hizmet is null)
        {
            return IslemSonucu<RandevuZamanAraligiBilgisi>.BulunamadiIslem(
                "Seçilen hizmet bulunamadı.");
        }

        if (!hizmet.AktifMi || hizmet.SureDakika <= 0)
        {
            return IslemSonucu<RandevuZamanAraligiBilgisi>.Gecersiz(
                $"'{hizmet.Ad}' hizmeti şu anda randevu alımına kapalıdır.");
        }

        var gun = klinikYerelTarihi.DayOfWeek;

        // Hekimin varlığı, aynı kliniğe bağlılığı, seçilen hizmeti verip vermediği ve o günkü müsaitlikleri
        // veritabanından LINQ ile tek sorguda alınır.
        var hekim = await _baglam.Veterinerler
            .AsNoTracking()
            .Where(v => v.Id == veterinerId && v.KlinikId == hizmet.KlinikId)
            .Select(v => new
            {
                v.Id,
                HizmetiVerebiliyorMu = v.VeterinerHizmetleri.Any(vh => vh.HizmetId == hizmetId),
                GunMusaitlikleri = v.MusaitlikAraliklari
                    .Where(m => m.Gun == gun)
                    .Select(m => new { m.BaslangicSaati, m.BitisSaati })
                    .ToList()
            })
            .FirstOrDefaultAsync(iptal);

        if (hekim is null)
        {
            return IslemSonucu<RandevuZamanAraligiBilgisi>.BulunamadiIslem(
                "Seçilen veteriner hekim bulunamadı.");
        }

        if (!hekim.HizmetiVerebiliyorMu)
        {
            return IslemSonucu<RandevuZamanAraligiBilgisi>.Gecersiz(
                $"Seçilen veteriner hekim '{hizmet.Ad}' hizmetini vermemektedir.");
        }

        var klinikHamAraliklari = await _baglam.KlinikCalismaAraliklari
            .AsNoTracking()
            .Where(a => a.KlinikId == hizmet.KlinikId && a.Gun == gun)
            .Select(a => new { a.BaslangicSaati, a.BitisSaati })
            .ToListAsync(iptal);

        var klinikAraliklari = klinikHamAraliklari
            .Select(a => new SaatAraligi(a.BaslangicSaati, a.BitisSaati))
            .OrderBy(a => a.BaslangicSaati)
            .ToList();

        if (klinikAraliklari.Count == 0)
        {
            return IslemSonucu<RandevuZamanAraligiBilgisi>.Gecersiz(
                "Seçilen tarihte klinik kapalıdır.");
        }

        var hekimAraliklari = hekim.GunMusaitlikleri
            .Select(m => new SaatAraligi(m.BaslangicSaati, m.BitisSaati))
            .OrderBy(a => a.BaslangicSaati)
            .ToList();

        var kesisimAraliklari = AraliklariKesisimle(klinikAraliklari, hekimAraliklari);
        var baslangicDk = DakikayaCevir(baslangicSaati);

        if (!KesisimAraliginaSigiyorMu(kesisimAraliklari, baslangicDk, hizmet.SureDakika))
        {
            return IslemSonucu<RandevuZamanAraligiBilgisi>.Gecersiz(
                "Seçilen saat ve hizmet süresi klinik açık saatleri ile hekimin müsaitlik aralığına sığmamaktadır.");
        }

        var bitisSaati = DakikadanSaate(baslangicDk + hizmet.SureDakika);
        var yeniBaslangicUtc = _saatServisi.YereldenUtcYeCevir(klinikYerelTarihi, baslangicSaati);
        var yeniBitisUtc = yeniBaslangicUtc.AddMinutes(hizmet.SureDakika);

        if (yeniBaslangicUtc <= _saatServisi.SimdiUtc)
        {
            return IslemSonucu<RandevuZamanAraligiBilgisi>.Gecersiz(
                "Geçmiş bir tarih veya saat için randevu oluşturulamaz.");
        }

        // Kayıt sırasında SQLite üzerinde birebir aynı sıkı aralık çakışması denetlenir;
        // böylece uygunluk listesinin onayladığı her saat kabul edilirken dolu aralıklar kesin olarak reddedilir.
        var cakisanRandevu = await _baglam.Randevular
            .AsNoTracking()
            .Where(r => r.VeterinerId == veterinerId
                && (r.Durum == RandevuDurumu.Bekliyor || r.Durum == RandevuDurumu.Onaylandi)
                && r.BaslangicUtc < yeniBitisUtc
                && yeniBaslangicUtc < r.BitisUtc
                && (!haricTutulacakRandevuId.HasValue || r.Id != haricTutulacakRandevuId.Value))
            .Select(r => new { r.BaslangicUtc, r.BitisUtc })
            .FirstOrDefaultAsync(iptal);

        if (cakisanRandevu is not null
            && AraliklarCakisiyorMu(yeniBaslangicUtc, yeniBitisUtc, cakisanRandevu.BaslangicUtc, cakisanRandevu.BitisUtc))
        {
            return IslemSonucu<RandevuZamanAraligiBilgisi>.CakismaHatasi(
                "Seçilen saat aralığı hekimin başka bir randevusuyla çakışmaktadır. Lütfen uygun bir saat seçin.");
        }

        return IslemSonucu<RandevuZamanAraligiBilgisi>.Tamam(new RandevuZamanAraligiBilgisi(
            hizmet.Id,
            veterinerId,
            klinikYerelTarihi,
            baslangicSaati,
            bitisSaati,
            yeniBaslangicUtc,
            yeniBitisUtc,
            hizmet.SureDakika,
            hizmet.UcretKurus));
    }

    private static int DakikayaCevir(TimeOnly saat) => saat.Hour * 60 + saat.Minute;

    private static TimeOnly DakikadanSaate(int dakika) => new(dakika / 60, dakika % 60);

    private static bool OnBesDakikaAdimindaMi(TimeOnly saat) =>
        saat.Second == 0
        && saat.Millisecond == 0
        && saat.Microsecond == 0
        && (saat.Minute % SlotAdimDakika == 0);

    private static bool KesisimAraliginaSigiyorMu(
        IReadOnlyList<SaatAraligi> kesisimler,
        int baslangicDk,
        int sureDakika)
    {
        var bitisDk = baslangicDk + sureDakika;
        if (bitisDk > GunlukToplamDakika)
        {
            return false;
        }

        return kesisimler.Any(k =>
            DakikayaCevir(k.BaslangicSaati) <= baslangicDk
            && bitisDk <= DakikayaCevir(k.BitisSaati));
    }
}
