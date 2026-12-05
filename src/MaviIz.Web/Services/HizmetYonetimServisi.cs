using Microsoft.EntityFrameworkCore;
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Security;

namespace MaviIz.Web.Services;

/// <summary>
/// Tek kliniğe bağlı hizmetlerin CRUD işlemlerini, TL→kuruş dönüşümünü,
/// Admin rol denetimini ve geçmiş randevuya bağlı silme korumasını uygular.
/// </summary>
public sealed class HizmetYonetimServisi : IHizmetYonetimServisi
{
    private readonly ApplicationDbContext _baglam;
    private readonly IOturumKullaniciServisi _oturumServisi;

    /// <summary>
    /// Veritabanı bağlamını ve güvenilir oturum kullanıcısı servisini alır.
    /// </summary>
    public HizmetYonetimServisi(
        ApplicationDbContext baglam,
        IOturumKullaniciServisi oturumServisi)
    {
        _baglam = baglam;
        _oturumServisi = oturumServisi;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Hizmet>> TumHizmetleriListeleAsync(CancellationToken iptal = default)
    {
        var hizmetler = await _baglam.Hizmetler
            .AsNoTracking()
            .ToListAsync(iptal);

        return hizmetler
            .OrderBy(h => h.Ad, StringComparer.Create(ParaBirimiDonusturucu.TurkceKultur, ignoreCase: true))
            .ToList();
    }

    /// <inheritdoc />
    public async Task<HizmetDetayBilgisi?> HizmetDetayGetirAsync(int id, CancellationToken iptal = default)
    {
        var hizmet = await _baglam.Hizmetler
            .AsNoTracking()
            .Include(h => h.Klinik)
            .FirstOrDefaultAsync(h => h.Id == id, iptal);

        if (hizmet is null)
        {
            return null;
        }

        var randevuSayisi = await _baglam.Randevular.CountAsync(r => r.HizmetId == id, iptal);
        var veterinerSayisi = await _baglam.VeterinerHizmetleri.CountAsync(vh => vh.HizmetId == id, iptal);

        return new HizmetDetayBilgisi(hizmet, randevuSayisi, veterinerSayisi);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Amaç: Kliniğin tarife listesine yeni hizmet ekler.
    /// Veri akışı: Admin rolü ve tek kliniğin varlığı doğrulanır, süre (> 0 dk) kontrol edilir,
    /// formdan gelen TL metni tek nokta olan <see cref="ParaBirimiDonusturucu"/> üzerinden tam sayı kuruşa çevrilir.
    /// Önemli ret koşulu: Sıfır/negatif süre, geçersiz TL biçimi veya aynı klinikte yinelenen hizmet adı reddedilir.
    /// </remarks>
    public async Task<IslemSonucu<Hizmet>> HizmetOlusturAsync(
        string ad,
        string? aciklama,
        int sureDakika,
        string ucretTlMetni,
        bool aktifMi,
        CancellationToken iptal = default)
    {
        // Servis katmanındaki rol denetimi: MVC özniteliğine ek olarak servis doğrudan başka bir
        // katmandan çağrılsa bile Admin olmayan oturumlar burada kesin olarak durdurulur.
        if (!_oturumServisi.OturumAcikMi || !_oturumServisi.RolundeMi(Roller.Admin))
        {
            return IslemSonucu<Hizmet>.YetkisizIslem("Hizmet ekleme işlemini yalnızca Admin rolündeki kullanıcılar yapabilir.");
        }

        var klinik = await _baglam.Klinikler.OrderBy(k => k.Id).FirstOrDefaultAsync(iptal);
        if (klinik is null)
        {
            return IslemSonucu<Hizmet>.Gecersiz(
                "Hizmet eklemeden önce Klinik Saatleri ekranından tek kliniği başlatmalısınız.");
        }

        var dogrulamaSonucu = AlanlariDogrulaVeKurusaCevir(ad, aciklama, sureDakika, ucretTlMetni, out var temizAd, out var temizAciklama, out var ucretKurus);
        if (dogrulamaSonucu is not null)
        {
            return dogrulamaSonucu;
        }

        var mevcutAdlar = await _baglam.Hizmetler
            .Where(h => h.KlinikId == klinik.Id)
            .Select(h => h.Ad)
            .ToListAsync(iptal);

        var turkceKarsilastirici = StringComparer.Create(ParaBirimiDonusturucu.TurkceKultur, ignoreCase: true);
        if (mevcutAdlar.Any(m => turkceKarsilastirici.Equals(m, temizAd)))
        {
            return IslemSonucu<Hizmet>.CakismaHatasi($"'{temizAd}' adında bir hizmet zaten kayıtlı.", "Ad");
        }

        var hizmet = new Hizmet
        {
            KlinikId = klinik.Id,
            Ad = temizAd,
            Aciklama = temizAciklama,
            SureDakika = sureDakika,
            UcretKurus = ucretKurus,
            AktifMi = aktifMi
        };

        _baglam.Hizmetler.Add(hizmet);
        await _baglam.SaveChangesAsync(iptal);

        return IslemSonucu<Hizmet>.Tamam(hizmet);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Amaç: Var olan hizmetin adını, süresini, TL ücretini ve aktiflik durumunu günceller.
    /// Daha önce alınmış randevular kendi <c>GecerliSureDakika</c> ve <c>GecerliUcretKurus</c>
    /// alanlarını sakladığı için geçmiş raporlar bu güncellemeden etkilenmez.
    /// </remarks>
    public async Task<IslemSonucu<Hizmet>> HizmetGuncelleAsync(
        int id,
        string ad,
        string? aciklama,
        int sureDakika,
        string ucretTlMetni,
        bool aktifMi,
        CancellationToken iptal = default)
    {
        if (!_oturumServisi.OturumAcikMi || !_oturumServisi.RolundeMi(Roller.Admin))
        {
            return IslemSonucu<Hizmet>.YetkisizIslem("Hizmet güncelleme işlemini yalnızca Admin rolündeki kullanıcılar yapabilir.");
        }

        var hizmet = await _baglam.Hizmetler.FirstOrDefaultAsync(h => h.Id == id, iptal);
        if (hizmet is null)
        {
            return IslemSonucu<Hizmet>.BulunamadiIslem("Güncellenmek istenen hizmet bulunamadı.");
        }

        var dogrulamaSonucu = AlanlariDogrulaVeKurusaCevir(ad, aciklama, sureDakika, ucretTlMetni, out var temizAd, out var temizAciklama, out var ucretKurus);
        if (dogrulamaSonucu is not null)
        {
            return dogrulamaSonucu;
        }

        var digerAdlar = await _baglam.Hizmetler
            .Where(h => h.KlinikId == hizmet.KlinikId && h.Id != id)
            .Select(h => h.Ad)
            .ToListAsync(iptal);

        var turkceKarsilastirici = StringComparer.Create(ParaBirimiDonusturucu.TurkceKultur, ignoreCase: true);
        if (digerAdlar.Any(m => turkceKarsilastirici.Equals(m, temizAd)))
        {
            return IslemSonucu<Hizmet>.CakismaHatasi($"'{temizAd}' adında başka bir hizmet zaten kayıtlı.", "Ad");
        }

        hizmet.Ad = temizAd;
        hizmet.Aciklama = temizAciklama;
        hizmet.SureDakika = sureDakika;
        hizmet.UcretKurus = ucretKurus;
        hizmet.AktifMi = aktifMi;

        await _baglam.SaveChangesAsync(iptal);
        return IslemSonucu<Hizmet>.Tamam(hizmet);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Amaç: Randevu geçmişi bulunmayan bağımsız bir hizmeti sistemden kaldırır.
    /// Önemli ret koşulu: Geçmiş veya bekleyen herhangi bir randevuda kullanılmış hizmet silinemez.
    /// </remarks>
    public async Task<IslemSonucu> HizmetSilAsync(int id, CancellationToken iptal = default)
    {
        if (!_oturumServisi.OturumAcikMi || !_oturumServisi.RolundeMi(Roller.Admin))
        {
            return IslemSonucu.YetkisizIslem("Hizmet silme işlemini yalnızca Admin rolündeki kullanıcılar yapabilir.");
        }

        var hizmet = await _baglam.Hizmetler.FirstOrDefaultAsync(h => h.Id == id, iptal);
        if (hizmet is null)
        {
            return IslemSonucu.BulunamadiIslem("Silinmek istenen hizmet bulunamadı.");
        }

        // GEÇMİŞ KAYDA BAĞLI HİZMETİN SİLİNMESİNİ ENGELLEME KARARI:
        // Randevu tablosu Hizmet tablosuna DeleteBehavior.Restrict ile bağlıdır; çünkü tamamlanmış
        // muayeneler ve ciro raporları hangi hizmetin verildiğini bilmek zorundadır. Doğrudan
        // Remove() çağrılsaydı SQLite yabancı anahtar ihlali (DbUpdateException) fırlatıp kullanıcıya
        // teknik 500 hatası gösterirdi. Burada önce AnyAsync ile kullanımı denetleyip anlaşılır bir
        // Türkçe mesajla silmeyi durduruyoruz; yönetici hizmeti yeni randevulara kapatmak isterse
        // düzenleme ekranından "Aktif" işaretini kaldırabilir.
        var randevudaKullaniliyorMu = await _baglam.Randevular.AnyAsync(r => r.HizmetId == id, iptal);
        if (randevudaKullaniliyorMu)
        {
            return IslemSonucu.CakismaHatasi(
                $"'{hizmet.Ad}' hizmeti geçmiş veya aktif randevu kayıtlarında kullanıldığı için silinemez. Yeni randevulara kapatmak için hizmeti düzenleyip pasif duruma getirebilirsiniz.");
        }

        _baglam.Hizmetler.Remove(hizmet);
        await _baglam.SaveChangesAsync(iptal);

        return IslemSonucu.Tamam();
    }

    private static IslemSonucu<Hizmet>? AlanlariDogrulaVeKurusaCevir(
        string ad,
        string? aciklama,
        int sureDakika,
        string ucretTlMetni,
        out string temizAd,
        out string? temizAciklama,
        out long ucretKurus)
    {
        temizAd = ad?.Trim() ?? string.Empty;
        temizAciklama = string.IsNullOrWhiteSpace(aciklama) ? null : aciklama.Trim();
        ucretKurus = 0;

        if (temizAd.Length < 2 || temizAd.Length > 120)
        {
            return IslemSonucu<Hizmet>.Gecersiz("Hizmet adı 2 ile 120 karakter arasında olmalıdır.", "Ad");
        }

        if (temizAciklama is not null && temizAciklama.Length > 500)
        {
            return IslemSonucu<Hizmet>.Gecersiz("Açıklama en fazla 500 karakter olabilir.", "Aciklama");
        }

        // Süre her zaman sıfırdan büyük pozitif dakika olmalıdır (0 veya negatif kabul edilmez).
        if (sureDakika <= 0 || sureDakika > 480)
        {
            return IslemSonucu<Hizmet>.Gecersiz(
                "Hizmet süresi 1 ile 480 dakika arasında pozitif bir tam sayı olmalıdır.",
                "SureDakika");
        }

        // Tek para birimi dönüşüm noktası: Kullanıcı formundan TL olarak gelen metin burada
        // tam sayı kuruşa dönüştürülür ve doğrulanır (ör. "600" -> 60000, "350" -> 35000).
        if (!ParaBirimiDonusturucu.TryTlMetnindenKurusaCevir(ucretTlMetni, out ucretKurus, out var ucretHata))
        {
            return IslemSonucu<Hizmet>.Gecersiz(ucretHata!, "UcretTl");
        }

        return null;
    }
}
