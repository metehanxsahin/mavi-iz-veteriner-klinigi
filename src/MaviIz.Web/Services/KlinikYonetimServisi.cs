using Microsoft.EntityFrameworkCore;
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Security;

namespace MaviIz.Web.Services;

/// <summary>
/// Tek kliniğin başlatılması, bilgilerinin düzenlenmesi ve haftalık çalışma aralıklarının
/// (kapalı günler ve öğle arası dahil) servis katmanında yönetilmesini sağlar.
/// </summary>
public sealed class KlinikYonetimServisi : IKlinikYonetimServisi
{
    private readonly ApplicationDbContext _baglam;
    private readonly IKlinikSaatServisi _saatServisi;
    private readonly IOturumKullaniciServisi _oturumServisi;

    /// <summary>
    /// Veritabanı bağlamını, klinik saat servisini ve güvenilir oturum kimliği servisini alır.
    /// </summary>
    public KlinikYonetimServisi(
        ApplicationDbContext baglam,
        IKlinikSaatServisi saatServisi,
        IOturumKullaniciServisi oturumServisi)
    {
        _baglam = baglam;
        _saatServisi = saatServisi;
        _oturumServisi = oturumServisi;
    }

    /// <inheritdoc />
    public async Task<Klinik?> TekKlinigiGetirAsync(CancellationToken iptal = default)
    {
        var klinik = await _baglam.Klinikler
            .Include(k => k.CalismaAraliklari)
            .OrderBy(k => k.Id)
            .FirstOrDefaultAsync(iptal);

        if (klinik is not null)
        {
            klinik.CalismaAraliklari = klinik.CalismaAraliklari
                .OrderBy(a => GunYardimcisi.HaftaSiraNo(a.Gun))
                .ThenBy(a => a.BaslangicSaati)
                .ToList();
        }

        return klinik;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Amaç: Boş veritabanından gelen ilk yöneticiye panelden tek kliniği başlatma veya mevcut
    /// klinik adını/iletişim bilgilerini güncelleme imkânı verir.
    /// Önemli ret koşulu: Oturum <c>Admin</c> rolünde değilse <see cref="IslemDurumu.Yetkisiz"/> döner;
    /// klinik adı boş veya 2 karakterden kısaysa <see cref="IslemDurumu.GecersizGirdi"/> döner.
    /// </remarks>
    public async Task<IslemSonucu<Klinik>> KlinikBilgileriniKaydetAsync(
        string ad,
        string? adres,
        string? telefon,
        CancellationToken iptal = default)
    {
        if (!_oturumServisi.OturumAcikMi || !_oturumServisi.RolundeMi(Roller.Admin))
        {
            return IslemSonucu<Klinik>.YetkisizIslem("Klinik ayarlarını yalnızca Admin rolündeki kullanıcılar değiştirebilir.");
        }

        var temizAd = ad?.Trim() ?? string.Empty;
        if (temizAd.Length < 2 || temizAd.Length > 150)
        {
            return IslemSonucu<Klinik>.Gecersiz("Klinik adı 2 ile 150 karakter arasında olmalıdır.", "Ad");
        }

        var temizAdres = string.IsNullOrWhiteSpace(adres) ? null : adres.Trim();
        if (temizAdres is not null && temizAdres.Length > 300)
        {
            return IslemSonucu<Klinik>.Gecersiz("Adres en fazla 300 karakter olabilir.", "Adres");
        }

        var temizTelefon = string.IsNullOrWhiteSpace(telefon) ? null : telefon.Trim();
        if (temizTelefon is not null && temizTelefon.Length > 30)
        {
            return IslemSonucu<Klinik>.Gecersiz("Telefon en fazla 30 karakter olabilir.", "Telefon");
        }

        var klinik = await _baglam.Klinikler.OrderBy(k => k.Id).FirstOrDefaultAsync(iptal);
        if (klinik is null)
        {
            // Uygulama tek klinik modeliyle çalıştığından boş veritabanında ilk kayıt burada başlatılır
            // ve saat dilimi KlinikSaatServisi üzerinden Europe/Istanbul olarak sabitlenir.
            klinik = new Klinik
            {
                Ad = temizAd,
                Adres = temizAdres,
                Telefon = temizTelefon,
                SaatDilimi = _saatServisi.SaatDilimiKimligi
            };
            _baglam.Klinikler.Add(klinik);
        }
        else
        {
            klinik.Ad = temizAd;
            klinik.Adres = temizAdres;
            klinik.Telefon = temizTelefon;
        }

        await _baglam.SaveChangesAsync(iptal);
        return IslemSonucu<Klinik>.Tamam(klinik);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Amaç: Haftanın seçilen gününe yeni bir açık zaman dilimi ekler.
    /// Veri akışı: Önce Admin yetkisi ve tek kliniğin varlığı doğrulanır; ardından saat sırası ve
    /// aynı gündeki mevcut aralıklarla örtüşme kontrolü yapılarak kayıt eklenir.
    /// </remarks>
    public async Task<IslemSonucu<KlinikCalismaAraligi>> CalismaAraligiEkleAsync(
        DayOfWeek gun,
        TimeOnly baslangicSaati,
        TimeOnly bitisSaati,
        CancellationToken iptal = default)
    {
        if (!_oturumServisi.OturumAcikMi || !_oturumServisi.RolundeMi(Roller.Admin))
        {
            return IslemSonucu<KlinikCalismaAraligi>.YetkisizIslem("Çalışma saatlerini yalnızca Admin rolündeki kullanıcılar yönetebilir.");
        }

        var klinik = await _baglam.Klinikler
            .Include(k => k.CalismaAraliklari)
            .OrderBy(k => k.Id)
            .FirstOrDefaultAsync(iptal);

        if (klinik is null)
        {
            return IslemSonucu<KlinikCalismaAraligi>.Gecersiz(
                "Çalışma saati eklemeden önce klinik bilgilerini kaydederek kliniği başlatmalısınız.");
        }

        if (bitisSaati <= baslangicSaati)
        {
            return IslemSonucu<KlinikCalismaAraligi>.Gecersiz(
                "Bitiş saati başlangıç saatinden sonra olmalıdır.",
                "BitisSaati");
        }

        // ÖĞLE ARASI, KAPALI GÜN VE ÖRTÜŞME KARARI:
        // 1) Bir gün için veritabanında hiç aralık kaydı yoksa klinik o gün kapalı kabul edilir
        //    (ör. Pazar gününe kayıt eklenmezse Pazar kapalıdır).
        // 2) Öğle arasını temsil etmek için aynı gün iki ayrı açık aralık kaydedilir:
        //    örneğin Pazartesi için 09.00–12.00 ve 13.00–17.00 satırları eklenince 12.00–13.00
        //    aralığı doğal olarak boşta kalır ve hiçbir randevu bu öğle arasına denk gelemez.
        // 3) Sınır örneği: İki aralık sıkı karşılaştırma ile (yeniBas < eskiBit && eskiBas < yeniBit)
        //    denetlenir. 09.00–12.00 varken 13.00–17.00 (hatta 12.00–13.00) eklenebilir; ancak
        //    11.30–14.00 aralığı mevcut 09.00–12.00 ile örtüştüğü için reddedilir.
        var gunAraliklari = klinik.CalismaAraliklari.Where(a => a.Gun == gun).ToList();
        var ortusuyor = gunAraliklari.Any(mevcut =>
            baslangicSaati < mevcut.BitisSaati && mevcut.BaslangicSaati < bitisSaati);

        if (ortusuyor)
        {
            return IslemSonucu<KlinikCalismaAraligi>.CakismaHatasi(
                $"{GunYardimcisi.TurkceGunAdi(gun)} günü için girilen saat aralığı mevcut bir çalışma aralığıyla örtüşüyor.",
                "BaslangicSaati");
        }

        var yeniAralik = new KlinikCalismaAraligi
        {
            KlinikId = klinik.Id,
            Gun = gun,
            BaslangicSaati = baslangicSaati,
            BitisSaati = bitisSaati
        };

        _baglam.KlinikCalismaAraliklari.Add(yeniAralik);
        await _baglam.SaveChangesAsync(iptal);

        return IslemSonucu<KlinikCalismaAraligi>.Tamam(yeniAralik);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu> CalismaAraligiSilAsync(int aralikId, CancellationToken iptal = default)
    {
        if (!_oturumServisi.OturumAcikMi || !_oturumServisi.RolundeMi(Roller.Admin))
        {
            return IslemSonucu.YetkisizIslem("Çalışma saatlerini yalnızca Admin rolündeki kullanıcılar silebilir.");
        }

        var aralik = await _baglam.KlinikCalismaAraliklari.FindAsync([aralikId], iptal);
        if (aralik is null)
        {
            return IslemSonucu.BulunamadiIslem("Silinmek istenen çalışma aralığı bulunamadı.");
        }

        _baglam.KlinikCalismaAraliklari.Remove(aralik);
        await _baglam.SaveChangesAsync(iptal);

        return IslemSonucu.Tamam();
    }
}
