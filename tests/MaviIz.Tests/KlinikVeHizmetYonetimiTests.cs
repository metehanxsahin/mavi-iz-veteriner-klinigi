using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

namespace MaviIz.Tests;

/// <summary>
/// Tek kliniğin başlatılmasını, 09.00–12.00 / 13.00–17.00 öğle arası ve kapalı gün yönetimini,
/// hatalı çalışma aralığı ve sıfır dakikalık hizmetin reddedilmesini, hizmet CRUD işlemlerini,
/// geçmiş randevuya bağlı hizmet silme korumasını ve servis katmanındaki Admin rol denetimini doğrular.
/// </summary>
public class KlinikVeHizmetYonetimiTests
{
    private const string TestAdminEposta = "test.admin@maviiz.local";
    private const string TestAdminParola = "kisa";

    private sealed class YalitilmisKlinikFabrikasi : WebApplicationFactory<Program>
    {
        public string SqliteDosyaYolu { get; } =
            Path.Combine(Path.GetTempPath(), $"maviiz_klinik_test_{Guid.NewGuid():N}.db");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configBuilder) =>
            {
                configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = $"Data Source={SqliteDosyaYolu}",
                    ["DemoAdmin:Email"] = TestAdminEposta,
                    ["DemoAdmin:Password"] = TestAdminParola,
                    ["DemoAdmin:AdSoyad"] = "Test Klinik Yöneticisi"
                });
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                SqliteConnection.ClearAllPools();
                foreach (var ek in new[] { "", "-wal", "-shm" })
                {
                    var yol = SqliteDosyaYolu + ek;
                    if (File.Exists(yol))
                    {
                        File.Delete(yol);
                    }
                }
            }
        }
    }

    private sealed class SahteOturumServisi : IOturumKullaniciServisi
    {
        private readonly string? _rol;

        public SahteOturumServisi(bool oturumAcikMi, string? kullaniciId, string? rol)
        {
            OturumAcikMi = oturumAcikMi;
            KullaniciId = kullaniciId;
            _rol = rol;
        }

        public bool OturumAcikMi { get; }
        public string? KullaniciId { get; }
        public string? Eposta => OturumAcikMi ? "sahte@maviiz.local" : null;
        public string ZorunluKullaniciIdGetir() => KullaniciId ?? throw new UnauthorizedAccessException();
        public bool RolundeMi(string rolAdi) => OturumAcikMi && _rol == rolAdi;
    }

    private static async Task<string> AntiforgeryTokenAlAsync(HttpClient istemci, string sayfaYolu)
    {
        var html = await istemci.GetStringAsync(sayfaYolu);
        var eslesme = Regex.Match(
            html,
            "<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"",
            RegexOptions.IgnoreCase);

        Assert.True(eslesme.Success, $"'{sayfaYolu}' sayfasında __RequestVerificationToken bulunamadı.");
        return WebUtility.HtmlDecode(eslesme.Groups[1].Value);
    }

    private static async Task AdminOlarakGirisYapAsync(HttpClient istemci)
    {
        var token = await AntiforgeryTokenAlAsync(istemci, "/Hesap/Giris");
        using var yanit = await istemci.PostAsync("/Hesap/Giris", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Eposta"] = TestAdminEposta,
            ["Parola"] = TestAdminParola
        }));
        Assert.Equal(HttpStatusCode.Redirect, yanit.StatusCode);
    }

    /// <summary>
    /// Boş veritabanından gelen ilk yöneticinin panelden tek kliniği başlatabildiğini, Pazartesi için
    /// 09.00–12.00 ve 13.00–17.00 öğle arası düzenini kaydedebildiğini, buna karşılık bitişi başlangıçtan
    /// erken veya mevcut saatle örtüşen aralıkların reddedildiğini doğrular.
    /// </summary>
    [Fact]
    public async Task BosVeritabaninda_AdminKlinikBaslatir_VeOgleArasiIleCalismaSaatleriniKaydeder()
    {
        // Düzenle (Arrange):
        using var fabrika = new YalitilmisKlinikFabrikasi();
        using var istemci = fabrika.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        await AdminOlarakGirisYapAsync(istemci);

        // Çalıştır 1 (Tek kliniği boş DB'de başlatma):
        var klinikToken = await AntiforgeryTokenAlAsync(istemci, "/Admin/Klinik");
        using var klinikKayitYaniti = await istemci.PostAsync("/Admin/Klinik", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = klinikToken,
            ["Ad"] = "Mavi İz Veteriner Kliniği",
            ["Adres"] = "Serdivan / Sakarya",
            ["Telefon"] = "0264 000 00 00"
        }));
        Assert.Equal(HttpStatusCode.Redirect, klinikKayitYaniti.StatusCode);

        // Çalıştır 2 (09.00–12.00 ve 13.00–17.00 öğle arası aralıkları ekleme):
        var aralikToken1 = await AntiforgeryTokenAlAsync(istemci, "/Admin/Klinik");
        using var sabahYaniti = await istemci.PostAsync("/Admin/CalismaAraligiEkle", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = aralikToken1,
            ["Gun"] = ((int)DayOfWeek.Monday).ToString(),
            ["BaslangicSaati"] = "09:00",
            ["BitisSaati"] = "12:00"
        }));
        Assert.Equal(HttpStatusCode.Redirect, sabahYaniti.StatusCode);

        var aralikToken2 = await AntiforgeryTokenAlAsync(istemci, "/Admin/Klinik");
        using var ogledenSonraYaniti = await istemci.PostAsync("/Admin/CalismaAraligiEkle", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = aralikToken2,
            ["Gun"] = ((int)DayOfWeek.Monday).ToString(),
            ["BaslangicSaati"] = "13:00",
            ["BitisSaati"] = "17:00"
        }));
        Assert.Equal(HttpStatusCode.Redirect, ogledenSonraYaniti.StatusCode);

        // Çalıştır 3 (Sınır koşulu: Bitişi başlangıçtan erken 17.00–13.00 aralık reddi):
        var aralikToken3 = await AntiforgeryTokenAlAsync(istemci, "/Admin/Klinik");
        using var tersAralikYaniti = await istemci.PostAsync("/Admin/CalismaAraligiEkle", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = aralikToken3,
            ["Gun"] = ((int)DayOfWeek.Tuesday).ToString(),
            ["BaslangicSaati"] = "17:00",
            ["BitisSaati"] = "13:00"
        }));
        var tersGovde = await tersAralikYaniti.Content.ReadAsStringAsync();

        // Çalıştır 4 (Sınır koşulu: Mevcut 09.00–12.00 ile örtüşen 11.30–14.00 aralık reddi):
        var aralikToken4 = await AntiforgeryTokenAlAsync(istemci, "/Admin/Klinik");
        using var ortusenYanit = await istemci.PostAsync("/Admin/CalismaAraligiEkle", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = aralikToken4,
            ["Gun"] = ((int)DayOfWeek.Monday).ToString(),
            ["BaslangicSaati"] = "11:30",
            ["BitisSaati"] = "14:00"
        }));
        var ortusenGovde = await ortusenYanit.Content.ReadAsStringAsync();

        // Doğrula (Assert):
        Assert.Equal(HttpStatusCode.OK, tersAralikYaniti.StatusCode);
        Assert.Contains("Bitiş saati başlangıç saatinden sonra olmalıdır", tersGovde);
        Assert.Equal(HttpStatusCode.OK, ortusenYanit.StatusCode);
        Assert.Contains("örtüşüyor", ortusenGovde);

        await using var kapsam = fabrika.Services.CreateAsyncScope();
        var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var klinik = await baglam.Klinikler.Include(k => k.CalismaAraliklari).SingleAsync();
        Assert.Equal("Mavi İz Veteriner Kliniği", klinik.Ad);
        Assert.Equal("Europe/Istanbul", klinik.SaatDilimi);
        Assert.Equal(2, klinik.CalismaAraliklari.Count);
    }

    /// <summary>
    /// Admin kullanıcısının Genel Muayene (30 dk / 600 TL), Aşı Uygulaması (15 dk / 350 TL) ve
    /// bağımsız bir deneme hizmetini ekleyip detayını görüntüleyebildiğini, düzenleyebildiğini ve
    /// bağımsız deneme hizmetini silebildiğini doğrular.
    /// </summary>
    [Fact]
    public async Task Admin_HizmetEklemeDetayDuzenlemeVeBagimsizSilmeAkisiniTamamlar()
    {
        // Düzenle (Arrange):
        using var fabrika = new YalitilmisKlinikFabrikasi();
        using var istemci = fabrika.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        await AdminOlarakGirisYapAsync(istemci);

        // Önce tek kliniği başlat
        var klinikToken = await AntiforgeryTokenAlAsync(istemci, "/Admin/Klinik");
        using var _ = await istemci.PostAsync("/Admin/Klinik", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = klinikToken,
            ["Ad"] = "Mavi İz Veteriner Kliniği"
        }));

        // Çalıştır 1 (Genel Muayene 30 dk / 600 TL ve Aşı Uygulaması 15 dk / 350 TL + Deneme Hizmeti ekleme):
        foreach (var (ad, sure, tl) in new[]
                 {
                     ("Genel Muayene", "30", "600"),
                     ("Aşı Uygulaması", "15", "350"),
                     ("Deneme Hizmeti", "20", "250")
                 })
        {
            var token = await AntiforgeryTokenAlAsync(istemci, "/Admin/Hizmetler/Olustur");
            using var olusturYaniti = await istemci.PostAsync("/Admin/Hizmetler/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["Ad"] = ad,
                ["Aciklama"] = $"{ad} açıklaması",
                ["SureDakika"] = sure,
                ["UcretTl"] = tl,
                ["AktifMi"] = "true"
            }));
            Assert.Equal(HttpStatusCode.Redirect, olusturYaniti.StatusCode);
        }

        int denemeId;
        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var muayene = await baglam.Hizmetler.SingleAsync(h => h.Ad == "Genel Muayene");
            var asi = await baglam.Hizmetler.SingleAsync(h => h.Ad == "Aşı Uygulaması");
            var deneme = await baglam.Hizmetler.SingleAsync(h => h.Ad == "Deneme Hizmeti");
            denemeId = deneme.Id;

            Assert.Equal(30, muayene.SureDakika);
            Assert.Equal(60_000, muayene.UcretKurus);
            Assert.Equal(15, asi.SureDakika);
            Assert.Equal(35_000, asi.UcretKurus);
        }

        // Çalıştır 2 (Detay görüntüleme ve düzenleme):
        var detayHtml = await istemci.GetStringAsync($"/Admin/Hizmetler/Detay/{denemeId}");
        Assert.Contains("Deneme Hizmeti", detayHtml);
        Assert.Contains("250,00 TL", detayHtml);

        var duzenleToken = await AntiforgeryTokenAlAsync(istemci, $"/Admin/Hizmetler/Duzenle/{denemeId}");
        using var duzenleYaniti = await istemci.PostAsync($"/Admin/Hizmetler/Duzenle/{denemeId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = duzenleToken,
            ["Id"] = denemeId.ToString(),
            ["Ad"] = "Deneme Hizmeti Güncel",
            ["Aciklama"] = "Güncellendi",
            ["SureDakika"] = "45",
            ["UcretTl"] = "425,50",
            ["AktifMi"] = "true"
        }));
        Assert.Equal(HttpStatusCode.Redirect, duzenleYaniti.StatusCode);

        // Çalıştır 3 (Bağımsız hizmeti silme):
        var silToken = await AntiforgeryTokenAlAsync(istemci, $"/Admin/Hizmetler/Sil/{denemeId}");
        using var silYaniti = await istemci.PostAsync($"/Admin/Hizmetler/Sil/{denemeId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = silToken
        }));
        Assert.Equal(HttpStatusCode.Redirect, silYaniti.StatusCode);

        // Doğrula (Assert):
        await using var dogrulamaKapsami = fabrika.Services.CreateAsyncScope();
        var dogrulamaBaglami = dogrulamaKapsami.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Null(await dogrulamaBaglami.Hizmetler.FindAsync(denemeId));
        Assert.Equal(2, await dogrulamaBaglami.Hizmetler.CountAsync());
    }

    /// <summary>
    /// Sıfır dakikalık hizmet süresi veya negatif TL ücreti gönderildiğinde formun sunucuda
    /// anlaşılır Türkçe hata mesajlarıyla reddedildiğini ve kayıt eklenmediğini doğrular.
    /// </summary>
    [Fact]
    public async Task HizmetFormu_SifirDakikaVeNegatifUcreti_SunucudaReddeder()
    {
        // Düzenle (Arrange):
        using var fabrika = new YalitilmisKlinikFabrikasi();
        using var istemci = fabrika.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        await AdminOlarakGirisYapAsync(istemci);

        var klinikToken = await AntiforgeryTokenAlAsync(istemci, "/Admin/Klinik");
        using var _ = await istemci.PostAsync("/Admin/Klinik", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = klinikToken,
            ["Ad"] = "Mavi İz Veteriner Kliniği"
        }));

        // Çalıştır (Act - 0 dk süre ve -100 TL ücret):
        var token = await AntiforgeryTokenAlAsync(istemci, "/Admin/Hizmetler/Olustur");
        using var yanit = await istemci.PostAsync("/Admin/Hizmetler/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Ad"] = "Hatalı Süre Hizmeti",
            ["SureDakika"] = "0",
            ["UcretTl"] = "-100",
            ["AktifMi"] = "true"
        }));
        var govde = await yanit.Content.ReadAsStringAsync();

        // Doğrula (Assert):
        Assert.Equal(HttpStatusCode.OK, yanit.StatusCode);
        Assert.Contains("1 ile 480 dakika arasında", govde);
        Assert.Contains("geçerli bir TL tutarı", govde);

        await using var kapsam = fabrika.Services.CreateAsyncScope();
        var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Empty(await baglam.Hizmetler.ToListAsync());
    }

    /// <summary>
    /// Geçmiş bir randevuda kullanılmış olan hizmetin silinmeye çalışıldığında engellendiğini,
    /// yöneticiye anlaşılır Türkçe açıklama gösterildiğini ve hizmet kaydının korunduğunu doğrular.
    /// </summary>
    [Fact]
    public async Task GecmisRandevudaKullanilanHizmet_Silinemez_VeAnlasilirAciklamaGosterir()
    {
        // Düzenle (Arrange):
        using var fabrika = new YalitilmisKlinikFabrikasi();
        using var istemci = fabrika.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        await AdminOlarakGirisYapAsync(istemci);

        int hizmetId;
        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var klinik = new Klinik { Ad = "Mavi İz Veteriner Kliniği" };
            var hizmet = new Hizmet { Klinik = klinik, Ad = "Genel Muayene", SureDakika = 30, UcretKurus = 60_000 };
            var hekimHesabi = new UygulamaKullanicisi { UserName = "hekim@maviiz.local", Email = "hekim@maviiz.local", AdSoyad = "Vet. Hek. Elif" };
            var uyeHesabi = new UygulamaKullanicisi { UserName = "uye@maviiz.local", Email = "uye@maviiz.local", AdSoyad = "Deniz Kaya" };
            var veteriner = new Veteriner { Klinik = klinik, Kullanici = hekimHesabi, AdSoyad = "Vet. Hek. Elif" };
            var cakil = new EvcilHayvan
            {
                Sahip = uyeHesabi,
                Ad = "Çakıl",
                Tur = "Kedi",
                Irk = "Tekir",
                DogumTarihi = new DateOnly(2023, 5, 10),
                KiloKg = 4.5m
            };
            var randevu = new Randevu
            {
                EvcilHayvan = cakil,
                Hizmet = hizmet,
                Veteriner = veteriner,
                BaslangicUtc = new DateTime(2026, 12, 1, 7, 0, 0, DateTimeKind.Utc),
                BitisUtc = new DateTime(2026, 12, 1, 7, 30, 0, DateTimeKind.Utc),
                Durum = RandevuDurumu.Tamamlandi,
                GecerliSureDakika = 30,
                GecerliUcretKurus = 60_000,
                OlusturmaTarihiUtc = new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc)
            };

            baglam.AddRange(klinik, hizmet, hekimHesabi, uyeHesabi, veteriner, cakil, randevu);
            await baglam.SaveChangesAsync();
            hizmetId = hizmet.Id;
        }

        // Çalıştır (Act):
        var silToken = await AntiforgeryTokenAlAsync(istemci, $"/Admin/Hizmetler/Sil/{hizmetId}");
        using var silYaniti = await istemci.PostAsync($"/Admin/Hizmetler/Sil/{hizmetId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = silToken
        }));
        var govde = await silYaniti.Content.ReadAsStringAsync();

        // Doğrula (Assert):
        Assert.Equal(HttpStatusCode.OK, silYaniti.StatusCode);
        Assert.Contains("geçmiş veya aktif randevu kayıtlarında kullanıldığı için silinemez", govde);

        await using var dogrulamaKapsami = fabrika.Services.CreateAsyncScope();
        var dogrulamaBaglami = dogrulamaKapsami.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.NotNull(await dogrulamaBaglami.Hizmetler.FindAsync(hizmetId));
    }

    /// <summary>
    /// MVC denetleyicisi devreye girmeden doğrudan servis katmanı çağrıldığında bile
    /// <see cref="KlinikYonetimServisi"/> ve <see cref="HizmetYonetimServisi"/> metotlarının
    /// anonim ve <c>Üye</c> oturumlarını <see cref="IslemDurumu.Yetkisiz"/> ile reddettiğini doğrular.
    /// </summary>
    [Fact]
    public async Task ServisKatmaniRolKontrolu_AdminOlmayanKullaniciyiReddeder()
    {
        // Düzenle (Arrange):
        var dosyaYolu = Path.Combine(Path.GetTempPath(), $"maviiz_servis_rol_{Guid.NewGuid():N}.db");
        var secenekler = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite($"Data Source={dosyaYolu}")
            .Options;

        try
        {
            await using var baglam = new ApplicationDbContext(secenekler);
            await baglam.Database.MigrateAsync();

            var saatServisi = new KlinikSaatServisi();
            var uyeOturum = new SahteOturumServisi(oturumAcikMi: true, kullaniciId: "uye-1", rol: Roller.Uye);
            var anonimOturum = new SahteOturumServisi(oturumAcikMi: false, kullaniciId: null, rol: null);

            var uyeKlinikServisi = new KlinikYonetimServisi(baglam, saatServisi, uyeOturum);
            var anonimHizmetServisi = new HizmetYonetimServisi(baglam, anonimOturum);
            var uyeHizmetServisi = new HizmetYonetimServisi(baglam, uyeOturum);

            // Çalıştır (Act):
            var klinikSonuc = await uyeKlinikServisi.KlinikBilgileriniKaydetAsync("Mavi İz", null, null);
            var aralikSonuc = await uyeKlinikServisi.CalismaAraligiEkleAsync(DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(12, 0));
            var anonimHizmetSonuc = await anonimHizmetServisi.HizmetOlusturAsync("Muayene", null, 30, "600", true);
            var uyeHizmetSilSonuc = await uyeHizmetServisi.HizmetSilAsync(1);

            // Doğrula (Assert):
            Assert.Equal(IslemDurumu.Yetkisiz, klinikSonuc.Durum);
            Assert.Equal(IslemDurumu.Yetkisiz, aralikSonuc.Durum);
            Assert.Equal(IslemDurumu.Yetkisiz, anonimHizmetSonuc.Durum);
            Assert.Equal(IslemDurumu.Yetkisiz, uyeHizmetSilSonuc.Durum);
            Assert.Empty(await baglam.Klinikler.ToListAsync());
            Assert.Empty(await baglam.Hizmetler.ToListAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var ek in new[] { "", "-wal", "-shm" })
            {
                var yol = dosyaYolu + ek;
                if (File.Exists(yol))
                {
                    File.Delete(yol);
                }
            }
        }
    }
}
