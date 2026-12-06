using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Security;

namespace MaviIz.Web.Services;

/// <summary>
/// Üye rolündeki hayvan sahiplerinin kendi evcil hayvanları üzerindeki CRUD işlemlerini,
/// oturum tabanlı sahiplik denetimini, kilo/doğum tarihi doğrulamasını ve klinik geçmişi
/// olan hayvanlarda silme korumasını yöneten ortak iş servisi.
/// </summary>
public sealed partial class EvcilHayvanServisi : IEvcilHayvanServisi
{
    private const decimal EnYuksekKiloKg = 500m;
    private static readonly DateOnly EnEskiDogumTarihi = new(1980, 1, 1);

    private readonly ApplicationDbContext _baglam;
    private readonly IOturumKullaniciServisi _oturumServisi;
    private readonly IKlinikSaatServisi _saatServisi;

    /// <summary>
    /// Veritabanı bağlamını, güvenilir oturum servisini ve İstanbul saat dilimi servisini alır.
    /// </summary>
    public EvcilHayvanServisi(
        ApplicationDbContext baglam,
        IOturumKullaniciServisi oturumServisi,
        IKlinikSaatServisi saatServisi)
    {
        _baglam = baglam;
        _oturumServisi = oturumServisi;
        _saatServisi = saatServisi;
    }

    [GeneratedRegex(@"^\d+([.,]\d{1,2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex GecerliKiloDeseni();

    /// <summary>
    /// Kullanıcı formundan metin olarak gelen kilo değerini (virgül veya nokta ondalık ayırıcılı)
    /// doğrular; sıfırdan büyük ve en fazla iki ondalık basamaklı <see cref="decimal"/> değere çevirir.
    /// </summary>
    public static bool TryKiloMetnindenCevir(string? kiloMetni, out decimal kiloKg, out string? hataMesaji)
    {
        kiloKg = 0m;

        if (string.IsNullOrWhiteSpace(kiloMetni))
        {
            hataMesaji = "Kilo bilgisi zorunludur.";
            return false;
        }

        var temizMetin = kiloMetni.Trim();
        if (!GecerliKiloDeseni().IsMatch(temizMetin))
        {
            hataMesaji = "Kilo sıfırdan büyük, en fazla iki ondalık basamaklı geçerli bir sayı olmalıdır (ör. 4,5).";
            return false;
        }

        var standartMetin = temizMetin.Replace(',', '.');
        if (!decimal.TryParse(standartMetin, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out kiloKg)
            || kiloKg <= 0m)
        {
            hataMesaji = "Kilo sıfırdan büyük olmalıdır (ör. 4,5).";
            return false;
        }

        if (kiloKg > EnYuksekKiloKg)
        {
            hataMesaji = $"Kilo en fazla {EnYuksekKiloKg:0} kg olabilir.";
            return false;
        }

        hataMesaji = null;
        return true;
    }

    /// <summary>Veritabanındaki kilo değerini ekranda gösterilecek Türkçe metne çevirir (ör. <c>4,5 kg</c>).</summary>
    public static string KiloMetnineCevir(decimal kiloKg) =>
        $"{kiloKg.ToString("0.##", ParaBirimiDonusturucu.TurkceKultur)} kg";

    /// <summary>Düzenleme formundaki giriş alanına uygun Türkçe ondalıklı kilo metni üretir (ör. <c>4,5</c>).</summary>
    public static string KilodanFormDegerine(decimal kiloKg) =>
        kiloKg.ToString("0.##", ParaBirimiDonusturucu.TurkceKultur);

    /// <inheritdoc />
    public async Task<IslemSonucu<IReadOnlyList<EvcilHayvan>>> UyeninHayvanlariniListeleAsync(
        CancellationToken iptal = default)
    {
        if (!UyeYetkisiVarMi())
        {
            return IslemSonucu<IReadOnlyList<EvcilHayvan>>.YetkisizIslem(
                "Evcil hayvanları görüntülemek için Üye rolüyle oturum açmanız gerekir.");
        }

        var sahipId = _oturumServisi.ZorunluKullaniciIdGetir();
        var turkceSiralamasi = StringComparer.Create(ParaBirimiDonusturucu.TurkceKultur, ignoreCase: true);

        // Liste sorgusu yalnızca oturumdaki üyenin sahip olduğu kayıtları veritabanından çeker;
        // aynı adlı başka üyelere ait hayvanlar (ör. ikinci üyenin kendi "Çakıl"ı) sorguya girmez.
        var hayvanlar = await _baglam.EvcilHayvanlar
            .AsNoTracking()
            .Where(h => h.SahipId == sahipId)
            .ToListAsync(iptal);

        var sirali = hayvanlar
            .OrderBy(h => h.Ad, turkceSiralamasi)
            .ThenBy(h => h.Id)
            .ToList();

        return IslemSonucu<IReadOnlyList<EvcilHayvan>>.Tamam(sirali);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<EvcilHayvanDetayBilgisi>> UyeninHayvanDetayiniGetirAsync(
        int hayvanId,
        CancellationToken iptal = default)
    {
        if (!UyeYetkisiVarMi())
        {
            return IslemSonucu<EvcilHayvanDetayBilgisi>.YetkisizIslem(
                "Evcil hayvan ayrıntılarını görüntülemek için Üye rolüyle oturum açmanız gerekir.");
        }

        var sahipId = _oturumServisi.ZorunluKullaniciIdGetir();

        // SAHİPLİK SINIRLAMA KARARI — Neden hayvanId ve oturumdaki sahipId birlikte aranır?
        // Sorgu yalnızca "h.Id == hayvanId" ile yazılsaydı, oturum açmış ikinci bir üye adres çubuğundaki
        // kimliği değiştirerek başka bir üyenin Çakıl kaydını okuyabilirdi (IDOR açığı).
        // Sorguda "h.Id == hayvanId && h.SahipId == sahipId" koşulu birlikte kullanıldığında ise
        // yabancı kayıt veritabanından hiç gelmez ve oturumdaki üyeye "Bulunamadi" (HTTP 404) döner;
        // böylece hem erişim engellenir hem de başka üyede o kimliğin var olup olmadığı sızdırılmaz.
        var hayvan = await _baglam.EvcilHayvanlar
            .AsNoTracking()
            .FirstOrDefaultAsync(h => h.Id == hayvanId && h.SahipId == sahipId, iptal);

        if (hayvan is null)
        {
            return IslemSonucu<EvcilHayvanDetayBilgisi>.BulunamadiIslem(
                "İstenen evcil hayvan kaydı bulunamadı.");
        }

        var randevuSayisi = await _baglam.Randevular.CountAsync(r => r.EvcilHayvanId == hayvanId, iptal);
        var asiSayisi = await _baglam.AsiKayitlari.CountAsync(a => a.EvcilHayvanId == hayvanId, iptal);

        return IslemSonucu<EvcilHayvanDetayBilgisi>.Tamam(
            new EvcilHayvanDetayBilgisi(hayvan, randevuSayisi, asiSayisi));
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<EvcilHayvan>> HayvanOlusturAsync(
        string ad,
        string tur,
        string irk,
        DateOnly dogumTarihi,
        string kiloKgMetni,
        CancellationToken iptal = default)
    {
        if (!UyeYetkisiVarMi())
        {
            return IslemSonucu<EvcilHayvan>.YetkisizIslem(
                "Evcil hayvan eklemek için Üye rolüyle oturum açmanız gerekir.");
        }

        var dogrulama = AlanlariDogrula(ad, tur, irk, dogumTarihi, kiloKgMetni);
        if (!dogrulama.BasariliMi)
        {
            return IslemSonucu<EvcilHayvan>.Gecersiz(dogrulama.HataMesaji!, dogrulama.AlanAdi);
        }

        // OLUŞTURMADA SAHİPLİK KAYNAĞI:
        // Yeni kaydın SahipId alanı formdan, gizli input'tan veya rota/sorgu parametresinden kesinlikle alınmaz.
        // Yalnızca sunucu tarafında doğrulanmış HTTP oturumunun (ClaimsPrincipal) ürettiği
        // _oturumServisi.ZorunluKullaniciIdGetir() değerinden atanır; böylece hiçbir üye başka bir üye adına
        // sahte kayıt ekleyemez (over-posting koruması).
        var sahipId = _oturumServisi.ZorunluKullaniciIdGetir();
        var (temizAd, temizTur, temizIrk, kiloKg) = dogrulama.Veri!;

        var yeniHayvan = new EvcilHayvan
        {
            SahipId = sahipId,
            Ad = temizAd,
            Tur = temizTur,
            Irk = temizIrk,
            DogumTarihi = dogumTarihi,
            KiloKg = kiloKg
        };

        _baglam.EvcilHayvanlar.Add(yeniHayvan);
        await _baglam.SaveChangesAsync(iptal);

        return IslemSonucu<EvcilHayvan>.Tamam(yeniHayvan);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<EvcilHayvan>> HayvanGuncelleAsync(
        int hayvanId,
        string ad,
        string tur,
        string irk,
        DateOnly dogumTarihi,
        string kiloKgMetni,
        CancellationToken iptal = default)
    {
        if (!UyeYetkisiVarMi())
        {
            return IslemSonucu<EvcilHayvan>.YetkisizIslem(
                "Evcil hayvan güncellemek için Üye rolüyle oturum açmanız gerekir.");
        }

        var dogrulama = AlanlariDogrula(ad, tur, irk, dogumTarihi, kiloKgMetni);
        if (!dogrulama.BasariliMi)
        {
            return IslemSonucu<EvcilHayvan>.Gecersiz(dogrulama.HataMesaji!, dogrulama.AlanAdi);
        }

        // DÜZENLEMEDE SAHİPLİK KAYNAĞI VE SORGU SINIRLAMASI:
        // İstemciden SahipId parametresi kabul edilmez; oturumdaki sahipId ve hayvanId birlikte aranır.
        // Başka üyeye ait bir kimlik gönderildiğinde kayıt bulunamaz (HTTP 404) ve mevcut SahipId hiçbir
        // koşulda değiştirilmez.
        var sahipId = _oturumServisi.ZorunluKullaniciIdGetir();
        var hayvan = await _baglam.EvcilHayvanlar
            .FirstOrDefaultAsync(h => h.Id == hayvanId && h.SahipId == sahipId, iptal);

        if (hayvan is null)
        {
            return IslemSonucu<EvcilHayvan>.BulunamadiIslem(
                "Güncellenecek evcil hayvan kaydı bulunamadı.");
        }

        var (temizAd, temizTur, temizIrk, kiloKg) = dogrulama.Veri!;
        hayvan.Ad = temizAd;
        hayvan.Tur = temizTur;
        hayvan.Irk = temizIrk;
        hayvan.DogumTarihi = dogumTarihi;
        hayvan.KiloKg = kiloKg;

        await _baglam.SaveChangesAsync(iptal);

        return IslemSonucu<EvcilHayvan>.Tamam(hayvan);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu> HayvanSilAsync(int hayvanId, CancellationToken iptal = default)
    {
        if (!UyeYetkisiVarMi())
        {
            return IslemSonucu.YetkisizIslem(
                "Evcil hayvan silmek için Üye rolüyle oturum açmanız gerekir.");
        }

        var sahipId = _oturumServisi.ZorunluKullaniciIdGetir();

        // SİLMEDE SON SAHİPLİK DENETİMİ:
        // Tarayıcıdaki onay formundan gelen kimlik güvenilmez kabul edilir; son silme sorgusu da
        // mutlaka hayvanId ve oturumdaki sahipId çiftiyle yapılır. Sınır örneği: 1. üyenin Çakıl
        // kaydının numarasıyla 2. üye POST isteği gönderirse sonuç null olur ve kayıt asla silinmez.
        var hayvan = await _baglam.EvcilHayvanlar
            .FirstOrDefaultAsync(h => h.Id == hayvanId && h.SahipId == sahipId, iptal);

        if (hayvan is null)
        {
            return IslemSonucu.BulunamadiIslem("Silinecek evcil hayvan kaydı bulunamadı.");
        }

        var randevuVarMi = await _baglam.Randevular.AnyAsync(r => r.EvcilHayvanId == hayvanId, iptal);
        var asiVarMi = await _baglam.AsiKayitlari.AnyAsync(a => a.EvcilHayvanId == hayvanId, iptal);

        if (randevuVarMi || asiVarMi)
        {
            return IslemSonucu.CakismaHatasi(
                $"'{hayvan.Ad}' adlı evcil hayvanın geçmiş randevu veya aşı kayıtları bulunduğu için silinemez. Klinik geçmişi korunmaktadır.");
        }

        _baglam.EvcilHayvanlar.Remove(hayvan);
        await _baglam.SaveChangesAsync(iptal);

        return IslemSonucu.Tamam();
    }

    private bool UyeYetkisiVarMi() =>
        _oturumServisi.OturumAcikMi
        && _oturumServisi.RolundeMi(Roller.Uye)
        && !string.IsNullOrWhiteSpace(_oturumServisi.KullaniciId);

    private IslemSonucu<(string Ad, string Tur, string Irk, decimal KiloKg)> AlanlariDogrula(
        string ad,
        string tur,
        string irk,
        DateOnly dogumTarihi,
        string kiloKgMetni)
    {
        var temizAd = (ad ?? string.Empty).Trim();
        if (temizAd.Length < 2 || temizAd.Length > 80)
        {
            return IslemSonucu<(string, string, string, decimal)>.Gecersiz(
                "Hayvan adı 2 ile 80 karakter arasında olmalıdır.",
                nameof(EvcilHayvan.Ad));
        }

        var temizTur = (tur ?? string.Empty).Trim();
        if (temizTur.Length < 2 || temizTur.Length > 60)
        {
            return IslemSonucu<(string, string, string, decimal)>.Gecersiz(
                "Hayvan türü 2 ile 60 karakter arasında olmalıdır.",
                nameof(EvcilHayvan.Tur));
        }

        var temizIrk = (irk ?? string.Empty).Trim();
        if (temizIrk.Length < 2 || temizIrk.Length > 80)
        {
            return IslemSonucu<(string, string, string, decimal)>.Gecersiz(
                "Hayvan ırkı 2 ile 80 karakter arasında olmalıdır.",
                nameof(EvcilHayvan.Irk));
        }

        var bugun = _saatServisi.BugunKlinikTarihi;
        if (dogumTarihi > bugun)
        {
            return IslemSonucu<(string, string, string, decimal)>.Gecersiz(
                "Doğum tarihi bugünden ileri bir tarih olamaz.",
                nameof(EvcilHayvan.DogumTarihi));
        }

        if (dogumTarihi < EnEskiDogumTarihi)
        {
            return IslemSonucu<(string, string, string, decimal)>.Gecersiz(
                "Doğum tarihi 1980 yılından önce olamaz.",
                nameof(EvcilHayvan.DogumTarihi));
        }

        if (!TryKiloMetnindenCevir(kiloKgMetni, out var kiloKg, out var kiloHata))
        {
            return IslemSonucu<(string, string, string, decimal)>.Gecersiz(
                kiloHata!,
                nameof(EvcilHayvan.KiloKg));
        }

        return IslemSonucu<(string, string, string, decimal)>.Tamam((temizAd, temizTur, temizIrk, kiloKg));
    }
}
