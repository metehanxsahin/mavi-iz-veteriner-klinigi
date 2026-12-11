using Microsoft.EntityFrameworkCore;
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Security;

namespace MaviIz.Web.Services;

/// <summary>
/// Aşı kayıtlarının CRUD işlemlerini, Admin ile hayvanla tamamlanmış randevusu olan veteriner
/// yetki kontrolünü, tarih doğrulamalarını ve hem MVC hem de MCP'nin ortak kullanacağı
/// geçmiş/yaklaşan doz takvimini yöneten servis.
/// </summary>
public sealed class AsiKaydiServisi : IAsiKaydiServisi
{
    private static readonly DateOnly EnEskiUygulamaTarihi = new(1980, 1, 1);

    private readonly ApplicationDbContext _baglam;
    private readonly IOturumKullaniciServisi _oturumServisi;
    private readonly IKlinikSaatServisi _saatServisi;

    /// <summary>
    /// Veritabanı bağlamını, güvenilir oturum servisini ve İstanbul saat dilimi servisini alır.
    /// </summary>
    public AsiKaydiServisi(
        ApplicationDbContext baglam,
        IOturumKullaniciServisi oturumServisi,
        IKlinikSaatServisi saatServisi)
    {
        _baglam = baglam;
        _oturumServisi = oturumServisi;
        _saatServisi = saatServisi;
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<IReadOnlyList<AsiKaydiSatiri>>> YonetimAsiKayitlariniListeleAsync(
        int? evcilHayvanId = null,
        CancellationToken iptal = default)
    {
        var rolSonucu = await YonetimRolVeHekimCozAsync(iptal);
        if (!rolSonucu.BasariliMi)
        {
            return IslemSonucu<IReadOnlyList<AsiKaydiSatiri>>.YetkisizIslem(rolSonucu.HataMesaji!);
        }

        var (adminMi, oturumVetId) = rolSonucu.Veri;

        var sorgu = _baglam.AsiKayitlari.AsNoTracking().AsQueryable();

        if (evcilHayvanId.HasValue)
        {
            sorgu = sorgu.Where(a => a.EvcilHayvanId == evcilHayvanId.Value);
        }

        if (!adminMi)
        {
            var vetId = oturumVetId!.Value;
            sorgu = sorgu.Where(a => _baglam.Randevular.Any(r =>
                r.EvcilHayvanId == a.EvcilHayvanId
                && r.VeterinerId == vetId
                && r.Durum == RandevuDurumu.Tamamlandi));
        }

        var satirlar = await sorgu
            .OrderByDescending(a => a.UygulamaTarihi)
            .ThenByDescending(a => a.Id)
            .Select(a => new AsiKaydiSatiri(
                a.Id,
                a.EvcilHayvanId,
                a.EvcilHayvan.Ad,
                a.EvcilHayvan.Sahip.AdSoyad,
                a.VeterinerId,
                a.Veteriner != null ? a.Veteriner.AdSoyad : null,
                a.AsiAdi,
                a.UygulamaTarihi,
                a.SonrakiDozTarihi,
                a.Notlar))
            .ToListAsync(iptal);

        return IslemSonucu<IReadOnlyList<AsiKaydiSatiri>>.Tamam(satirlar);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<IReadOnlyList<HayvanSecenekAdayi>>> YonetimIcinUygunHayvanlariListeleAsync(
        CancellationToken iptal = default)
    {
        var rolSonucu = await YonetimRolVeHekimCozAsync(iptal);
        if (!rolSonucu.BasariliMi)
        {
            return IslemSonucu<IReadOnlyList<HayvanSecenekAdayi>>.YetkisizIslem(rolSonucu.HataMesaji!);
        }

        var (adminMi, oturumVetId) = rolSonucu.Veri;

        var sorgu = _baglam.EvcilHayvanlar.AsNoTracking().AsQueryable();
        if (!adminMi)
        {
            var vetId = oturumVetId!.Value;
            sorgu = sorgu.Where(h => h.Randevular.Any(r =>
                r.VeterinerId == vetId && r.Durum == RandevuDurumu.Tamamlandi));
        }

        var ham = await sorgu
            .Select(h => new HayvanSecenekAdayi(h.Id, h.Ad, h.Tur, h.Irk, h.Sahip.AdSoyad))
            .ToListAsync(iptal);

        var turkce = StringComparer.Create(ParaBirimiDonusturucu.TurkceKultur, ignoreCase: true);
        return IslemSonucu<IReadOnlyList<HayvanSecenekAdayi>>.Tamam(
            ham.OrderBy(h => h.Ad, turkce).ThenBy(h => h.Id).ToList());
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<AsiKaydiSatiri>> AsiKaydiDetayGetirAsync(
        int asiKaydiId,
        CancellationToken iptal = default)
    {
        var rolSonucu = await YonetimRolVeHekimCozAsync(iptal);
        if (!rolSonucu.BasariliMi)
        {
            return IslemSonucu<AsiKaydiSatiri>.YetkisizIslem(rolSonucu.HataMesaji!);
        }

        var kayit = await SatirGetirAsync(asiKaydiId, iptal);
        if (kayit is null)
        {
            return IslemSonucu<AsiKaydiSatiri>.BulunamadiIslem("İstenen aşı kaydı bulunamadı.");
        }

        var yetki = await HayvanYonetimYetkisiDenetleAsync(rolSonucu.Veri, kayit.EvcilHayvanId, iptal);
        if (!yetki.BasariliMi)
        {
            return new IslemSonucu<AsiKaydiSatiri>(yetki.Durum, default, yetki.HataMesaji, yetki.AlanAdi);
        }

        return IslemSonucu<AsiKaydiSatiri>.Tamam(kayit);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<AsiKaydiSatiri>> AsiKaydiOlusturAsync(
        AsiKaydiOlusturmaIstegi istek,
        CancellationToken iptal = default)
    {
        var rolSonucu = await YonetimRolVeHekimCozAsync(iptal);
        if (!rolSonucu.BasariliMi)
        {
            return IslemSonucu<AsiKaydiSatiri>.YetkisizIslem(rolSonucu.HataMesaji!);
        }

        var yetki = await HayvanYonetimYetkisiDenetleAsync(rolSonucu.Veri, istek.EvcilHayvanId, iptal);
        if (!yetki.BasariliMi)
        {
            return new IslemSonucu<AsiKaydiSatiri>(yetki.Durum, default, yetki.HataMesaji, yetki.AlanAdi);
        }

        var dogrulama = AlanlariDogrula(
            istek.AsiAdi,
            istek.UygulamaTarihi,
            istek.SonrakiDozTarihi,
            istek.Notlar);
        if (!dogrulama.BasariliMi)
        {
            return IslemSonucu<AsiKaydiSatiri>.Gecersiz(dogrulama.HataMesaji!, dogrulama.AlanAdi);
        }

        var (temizAd, temizNotlar) = dogrulama.Veri;
        var (_, oturumVetId) = rolSonucu.Veri;

        var yeniKayit = new AsiKaydi
        {
            EvcilHayvanId = istek.EvcilHayvanId,
            VeterinerId = oturumVetId,
            AsiAdi = temizAd,
            UygulamaTarihi = istek.UygulamaTarihi,
            SonrakiDozTarihi = istek.SonrakiDozTarihi,
            Notlar = temizNotlar
        };

        _baglam.AsiKayitlari.Add(yeniKayit);
        await _baglam.SaveChangesAsync(iptal);

        var satir = await SatirGetirAsync(yeniKayit.Id, iptal);
        return satir is null
            ? IslemSonucu<AsiKaydiSatiri>.BulunamadiIslem("Oluşturulan aşı kaydı okunamadı.")
            : IslemSonucu<AsiKaydiSatiri>.Tamam(satir);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<AsiKaydiSatiri>> AsiKaydiGuncelleAsync(
        AsiKaydiGuncellemeIstegi istek,
        CancellationToken iptal = default)
    {
        var rolSonucu = await YonetimRolVeHekimCozAsync(iptal);
        if (!rolSonucu.BasariliMi)
        {
            return IslemSonucu<AsiKaydiSatiri>.YetkisizIslem(rolSonucu.HataMesaji!);
        }

        var kayit = await _baglam.AsiKayitlari.FirstOrDefaultAsync(a => a.Id == istek.Id, iptal);
        if (kayit is null)
        {
            return IslemSonucu<AsiKaydiSatiri>.BulunamadiIslem("Güncellenecek aşı kaydı bulunamadı.");
        }

        var yetki = await HayvanYonetimYetkisiDenetleAsync(rolSonucu.Veri, kayit.EvcilHayvanId, iptal);
        if (!yetki.BasariliMi)
        {
            return new IslemSonucu<AsiKaydiSatiri>(yetki.Durum, default, yetki.HataMesaji, yetki.AlanAdi);
        }

        var dogrulama = AlanlariDogrula(
            istek.AsiAdi,
            istek.UygulamaTarihi,
            istek.SonrakiDozTarihi,
            istek.Notlar);
        if (!dogrulama.BasariliMi)
        {
            return IslemSonucu<AsiKaydiSatiri>.Gecersiz(dogrulama.HataMesaji!, dogrulama.AlanAdi);
        }

        var (temizAd, temizNotlar) = dogrulama.Veri;
        kayit.AsiAdi = temizAd;
        kayit.UygulamaTarihi = istek.UygulamaTarihi;
        kayit.SonrakiDozTarihi = istek.SonrakiDozTarihi;
        kayit.Notlar = temizNotlar;

        await _baglam.SaveChangesAsync(iptal);

        var satir = await SatirGetirAsync(kayit.Id, iptal);
        return satir is null
            ? IslemSonucu<AsiKaydiSatiri>.BulunamadiIslem("Güncellenen aşı kaydı okunamadı.")
            : IslemSonucu<AsiKaydiSatiri>.Tamam(satir);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu> AsiKaydiSilAsync(
        int asiKaydiId,
        CancellationToken iptal = default)
    {
        var rolSonucu = await YonetimRolVeHekimCozAsync(iptal);
        if (!rolSonucu.BasariliMi)
        {
            return IslemSonucu.YetkisizIslem(rolSonucu.HataMesaji!);
        }

        var kayit = await _baglam.AsiKayitlari.FirstOrDefaultAsync(a => a.Id == asiKaydiId, iptal);
        if (kayit is null)
        {
            return IslemSonucu.BulunamadiIslem("Silinecek aşı kaydı bulunamadı.");
        }

        var yetki = await HayvanYonetimYetkisiDenetleAsync(rolSonucu.Veri, kayit.EvcilHayvanId, iptal);
        if (!yetki.BasariliMi)
        {
            return yetki;
        }

        _baglam.AsiKayitlari.Remove(kayit);
        await _baglam.SaveChangesAsync(iptal);

        return IslemSonucu.Tamam();
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<HayvanAsiTakvimiSonucu>> UyeninHayvanAsiTakviminiGetirAsync(
        int evcilHayvanId,
        CancellationToken iptal = default)
    {
        if (!UyeYetkisiVarMi())
        {
            return IslemSonucu<HayvanAsiTakvimiSonucu>.YetkisizIslem(
                "Aşı takvimini görüntülemek için Üye rolüyle oturum açmanız gerekir.");
        }

        var sahipId = _oturumServisi.ZorunluKullaniciIdGetir();
        var hayvan = await _baglam.EvcilHayvanlar
            .AsNoTracking()
            .FirstOrDefaultAsync(h => h.Id == evcilHayvanId && h.SahipId == sahipId, iptal);

        if (hayvan is null)
        {
            return IslemSonucu<HayvanAsiTakvimiSonucu>.BulunamadiIslem(
                "İstenen evcil hayvan kaydı bulunamadı.");
        }

        var takvim = await HayvanAsiTakviminiOlusturAsync(hayvan, iptal);
        return IslemSonucu<HayvanAsiTakvimiSonucu>.Tamam(takvim);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<UyeAsiTakvimiAramaSonucu>> UyeninHayvanAsiTakviminiAdaGoreGetirAsync(
        string? hayvanAdi,
        int? hayvanId = null,
        CancellationToken iptal = default)
    {
        if (!UyeYetkisiVarMi())
        {
            return IslemSonucu<UyeAsiTakvimiAramaSonucu>.YetkisizIslem(
                "Aşı takvimini sorgulamak için Üye rolüyle oturum açmanız gerekir.");
        }

        var sahipId = _oturumServisi.ZorunluKullaniciIdGetir();

        if (hayvanId.HasValue)
        {
            var seciliHayvan = await _baglam.EvcilHayvanlar
                .AsNoTracking()
                .FirstOrDefaultAsync(h => h.Id == hayvanId.Value && h.SahipId == sahipId, iptal);

            if (seciliHayvan is null)
            {
                return IslemSonucu<UyeAsiTakvimiAramaSonucu>.BulunamadiIslem(
                    "Belirtilen kimliğe sahip evcil hayvan hesabınızda bulunamadı.");
            }

            var takvim = await HayvanAsiTakviminiOlusturAsync(seciliHayvan, iptal);
            return IslemSonucu<UyeAsiTakvimiAramaSonucu>.Tamam(
                new UyeAsiTakvimiAramaSonucu(takvim, []));
        }

        var arananAd = (hayvanAdi ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(arananAd))
        {
            return IslemSonucu<UyeAsiTakvimiAramaSonucu>.Gecersiz(
                "Aşı takvimini sorgulamak için evcil hayvan adını veya kimliğini belirtin.");
        }

        var uyeHayvanlari = await _baglam.EvcilHayvanlar
            .AsNoTracking()
            .Include(h => h.Sahip)
            .Where(h => h.SahipId == sahipId)
            .OrderBy(h => h.Id)
            .ToListAsync(iptal);

        var turkceKiyas = StringComparer.Create(ParaBirimiDonusturucu.TurkceKultur, ignoreCase: true);
        var eslesenler = uyeHayvanlari
            .Where(h => turkceKiyas.Equals(h.Ad.Trim(), arananAd))
            .ToList();

        if (eslesenler.Count == 0)
        {
            return IslemSonucu<UyeAsiTakvimiAramaSonucu>.BulunamadiIslem(
                $"Hesabınızda '{arananAd}' adlı bir evcil hayvan bulunamadı.");
        }

        if (eslesenler.Count > 1)
        {
            var adaylar = eslesenler
                .Select(h => new HayvanSecenekAdayi(h.Id, h.Ad, h.Tur, h.Irk, h.Sahip.AdSoyad))
                .ToList();
            return IslemSonucu<UyeAsiTakvimiAramaSonucu>.Tamam(
                new UyeAsiTakvimiAramaSonucu(null, adaylar));
        }

        var tekTakvim = await HayvanAsiTakviminiOlusturAsync(eslesenler[0], iptal);
        return IslemSonucu<UyeAsiTakvimiAramaSonucu>.Tamam(
            new UyeAsiTakvimiAramaSonucu(tekTakvim, []));
    }

    private async Task<HayvanAsiTakvimiSonucu> HayvanAsiTakviminiOlusturAsync(
        EvcilHayvan hayvan,
        CancellationToken iptal)
    {
        var tumKayitlar = await _baglam.AsiKayitlari
            .AsNoTracking()
            .Where(a => a.EvcilHayvanId == hayvan.Id)
            .OrderByDescending(a => a.UygulamaTarihi)
            .ThenByDescending(a => a.Id)
            .Select(a => new AsiKaydiSatiri(
                a.Id,
                a.EvcilHayvanId,
                hayvan.Ad,
                a.EvcilHayvan.Sahip.AdSoyad,
                a.VeterinerId,
                a.Veteriner != null ? a.Veteriner.AdSoyad : null,
                a.AsiAdi,
                a.UygulamaTarihi,
                a.SonrakiDozTarihi,
                a.Notlar))
            .ToListAsync(iptal);

        var bugun = _saatServisi.BugunKlinikTarihi;
        var turkceSiralamasi = StringComparer.Create(ParaBirimiDonusturucu.TurkceKultur, ignoreCase: true);

        // YAKLAŞAN DOZ TAKVİMİNDE "BUGÜN DAHİL" SINIRI VE SONRAKİ DOZU OLMAYAN KAYDIN DAVRANIŞI:
        // 1) Bugün dahil (>= bugun): Klinik saat dilimindeki bugünün tarihine denk gelen bir sonraki doz
        //    henüz gün içinde uygulanmayı beklediği için ">" yerine ">=" koşuluyla yaklaşan dozlara dahil
        //    edilir ve en yakın tarih olduğundan listenin ilk sırasında gösterilir.
        // 2) Sonraki dozu olmayan (SonrakiDozTarihi == null) veya sonraki doz tarihi bugünden eski olan
        //    kayıtlar yaklaşan doz takvimine hiç girmez; bunlar yalnızca geçmişteki aşılar listesinde
        //    (GecmisAsilar) saklanır.
        var yaklasanDozlar = tumKayitlar
            .Where(a => a.SonrakiDozTarihi.HasValue && a.SonrakiDozTarihi.Value >= bugun)
            .OrderBy(a => a.SonrakiDozTarihi!.Value)
            .ThenBy(a => a.AsiAdi, turkceSiralamasi)
            .ThenBy(a => a.Id)
            .ToList();

        return new HayvanAsiTakvimiSonucu(
            hayvan.Id,
            hayvan.Ad,
            hayvan.Tur,
            hayvan.Irk,
            bugun,
            _saatServisi.SaatDilimiKimligi,
            tumKayitlar,
            yaklasanDozlar);
    }

    private async Task<IslemSonucu<(bool AdminMi, int? VeterinerId)>> YonetimRolVeHekimCozAsync(
        CancellationToken iptal)
    {
        if (!_oturumServisi.OturumAcikMi)
        {
            return IslemSonucu<(bool, int?)>.YetkisizIslem(
                "Aşı kayıtlarını yönetmek için oturum açmanız gerekir.");
        }

        if (_oturumServisi.RolundeMi(Roller.Admin))
        {
            return IslemSonucu<(bool, int?)>.Tamam((true, null));
        }

        if (_oturumServisi.RolundeMi(Roller.Veteriner))
        {
            var kullaniciId = _oturumServisi.KullaniciId;
            if (string.IsNullOrWhiteSpace(kullaniciId))
            {
                return IslemSonucu<(bool, int?)>.YetkisizIslem("Geçerli oturum kimliği bulunamadı.");
            }

            var vetId = await _baglam.Veterinerler
                .AsNoTracking()
                .Where(v => v.KullaniciId == kullaniciId)
                .Select(v => (int?)v.Id)
                .FirstOrDefaultAsync(iptal);

            if (!vetId.HasValue)
            {
                return IslemSonucu<(bool, int?)>.YetkisizIslem(
                    "Oturumdaki kullanıcıya bağlı etkin bir veteriner profili bulunamadı.");
            }

            return IslemSonucu<(bool, int?)>.Tamam((false, vetId.Value));
        }

        return IslemSonucu<(bool, int?)>.YetkisizIslem(
            "Aşı kayıtlarını yalnızca Admin veya ilgili hayvanla tamamlanmış randevusu olan Veteriner yönetebilir.");
    }

    // BİR HEKİMİN HANGİ HAYVAN İÇİN AŞI KAYDI GİREBİLDİĞİNİN DENETİMİ:
    // Admin klinikteki tüm mevcut evcil hayvanlar için kayıt yönetebilir.
    // Bir Veteriner hekim ise yalnız "Veteriner" rolüne sahip olmakla yetinmez; Randevular tablosunda
    // hedef evcil hayvanla kendi Veteriner.Id profili arasında durumu Tamamlandi olan en az bir
    // randevu kaydı bulunmak zorundadır. Bekliyor, Onaylandi veya Reddedildi randevular bu yetkiyi vermez.
    private async Task<IslemSonucu> HayvanYonetimYetkisiDenetleAsync(
        (bool AdminMi, int? VeterinerId) yetkiBilgisi,
        int evcilHayvanId,
        CancellationToken iptal)
    {
        var hayvanVarMi = await _baglam.EvcilHayvanlar
            .AsNoTracking()
            .AnyAsync(h => h.Id == evcilHayvanId, iptal);

        if (!hayvanVarMi)
        {
            return IslemSonucu.BulunamadiIslem("Hedef evcil hayvan bulunamadı.");
        }

        if (yetkiBilgisi.AdminMi)
        {
            return IslemSonucu.Tamam();
        }

        var vetId = yetkiBilgisi.VeterinerId!.Value;
        var tamamlanmisRandevuVarMi = await _baglam.Randevular
            .AsNoTracking()
            .AnyAsync(r =>
                r.EvcilHayvanId == evcilHayvanId
                && r.VeterinerId == vetId
                && r.Durum == RandevuDurumu.Tamamlandi,
                iptal);

        if (!tamamlanmisRandevuVarMi)
        {
            return IslemSonucu.YetkisizIslem(
                "Bu evcil hayvanla tamamlanmış bir randevunuz bulunmadığı için aşı kaydı yönetemezsiniz.");
        }

        return IslemSonucu.Tamam();
    }

    private IslemSonucu<(string AsiAdi, string? Notlar)> AlanlariDogrula(
        string asiAdi,
        DateOnly uygulamaTarihi,
        DateOnly? sonrakiDozTarihi,
        string? notlar)
    {
        var temizAd = (asiAdi ?? string.Empty).Trim();
        if (temizAd.Length < 2 || temizAd.Length > 120)
        {
            return IslemSonucu<(string, string?)>.Gecersiz(
                "Aşı adı 2 ile 120 karakter arasında olmalıdır.",
                nameof(AsiKaydi.AsiAdi));
        }

        var bugun = _saatServisi.BugunKlinikTarihi;
        if (uygulamaTarihi > bugun)
        {
            return IslemSonucu<(string, string?)>.Gecersiz(
                "Aşı uygulama tarihi bugünden ileri bir tarih olamaz.",
                nameof(AsiKaydi.UygulamaTarihi));
        }

        if (uygulamaTarihi < EnEskiUygulamaTarihi)
        {
            return IslemSonucu<(string, string?)>.Gecersiz(
                "Aşı uygulama tarihi 1980 yılından önce olamaz.",
                nameof(AsiKaydi.UygulamaTarihi));
        }

        if (sonrakiDozTarihi.HasValue && sonrakiDozTarihi.Value <= uygulamaTarihi)
        {
            return IslemSonucu<(string, string?)>.Gecersiz(
                "Sonraki doz tarihi, aşı uygulama tarihinden sonraki bir gün olmalıdır.",
                nameof(AsiKaydi.SonrakiDozTarihi));
        }

        var temizNotlar = string.IsNullOrWhiteSpace(notlar) ? null : notlar.Trim();
        if (temizNotlar is not null && temizNotlar.Length > 500)
        {
            return IslemSonucu<(string, string?)>.Gecersiz(
                "Aşı notları en fazla 500 karakter olabilir.",
                nameof(AsiKaydi.Notlar));
        }

        return IslemSonucu<(string, string?)>.Tamam((temizAd, temizNotlar));
    }

    private Task<AsiKaydiSatiri?> SatirGetirAsync(int asiKaydiId, CancellationToken iptal) =>
        _baglam.AsiKayitlari
            .AsNoTracking()
            .Where(a => a.Id == asiKaydiId)
            .Select(a => new AsiKaydiSatiri(
                a.Id,
                a.EvcilHayvanId,
                a.EvcilHayvan.Ad,
                a.EvcilHayvan.Sahip.AdSoyad,
                a.VeterinerId,
                a.Veteriner != null ? a.Veteriner.AdSoyad : null,
                a.AsiAdi,
                a.UygulamaTarihi,
                a.SonrakiDozTarihi,
                a.Notlar))
            .FirstOrDefaultAsync(iptal);

    private bool UyeYetkisiVarMi() =>
        _oturumServisi.OturumAcikMi
        && _oturumServisi.RolundeMi(Roller.Uye)
        && !string.IsNullOrWhiteSpace(_oturumServisi.KullaniciId);
}
