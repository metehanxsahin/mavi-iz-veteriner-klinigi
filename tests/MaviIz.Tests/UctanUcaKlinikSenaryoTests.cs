using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

namespace MaviIz.Tests;

/// <summary>
/// P18 kapsamında iki üye, iki veteriner, bir admin ve sabit saat içeren yalıtılmış örnek veri
/// üzerinde MVC, REST API ve MCP giriş noktalarından geçen uçtan uca yetki, randevu, ret/onay,
/// bitişe bitişik saat, tarife değişikliği sonrası ciro korunumu ve iki ayrı SQLite bağlantısıyla
/// eşzamanlı yazma kilidi senaryolarını doğrular.
/// </summary>
public class UctanUcaKlinikSenaryoTests
{
    private const string TestAdminEposta = "test.admin@maviiz.local";
    private const string TestAdminParola = "kisa";
    private const string TestOrtakParola = "Senaryo18";

    // Sabit klinik zamanı: 2026-12-07 Pazartesi 08:00 Europe/Istanbul (05:00 UTC)
    private static readonly DateOnly PazartesiTarihi = new(2026, 12, 7);

    private sealed class SabitZamanSaglayici : TimeProvider
    {
        private readonly DateTimeOffset _sabitUtc;

        public SabitZamanSaglayici(DateTimeOffset sabitUtc)
        {
            _sabitUtc = sabitUtc;
        }

        public override DateTimeOffset GetUtcNow() => _sabitUtc;
    }

    private sealed class SahteOturumServisi : IOturumKullaniciServisi
    {
        private readonly string? _rol;

        public SahteOturumServisi(string? kullaniciId, string? rol)
        {
            KullaniciId = kullaniciId;
            _rol = rol;
        }

        public bool OturumAcikMi => !string.IsNullOrWhiteSpace(KullaniciId);
        public string? KullaniciId { get; }
        public string? Eposta => OturumAcikMi ? "es.test@maviiz.local" : null;
        public string ZorunluKullaniciIdGetir() => KullaniciId ?? throw new UnauthorizedAccessException();
        public bool RolundeMi(string rolAdi) => OturumAcikMi && _rol == rolAdi;
    }

    // TEST KURULUMUNUN ROLÜ (Yalıtılmış geçici SQLite dosyası ve denetlenebilir sabit saat):
    // 1) Aynı geçici SQLite dosyası (Guid.NewGuid() ile her test için ayrı dosya, Pooling=False):
    //    İstek hatları (MVC, REST, MCP) ve paralel test bağlantıları aynı gerçek SQLite dosyasında
    //    birleşir; böylece testler arası kayıt kirliliği oluşmaz ve tekrarlı çalıştırmada yalıtım korunur.
    // 2) Denetlenebilir sabit saat (SabitZamanSaglayici: 2026-12-07 08:00 Europe/Istanbul):
    //    "Geçmiş saat" kontrolü günün çalıştırıldığı gerçek duvar saatine bağlı kalmaz; proje hangi tarihte
    //    test edilirse edilsin "dotnet test" tekrarlı çalıştırmalarda aynı belirlenimci (deterministic) sonucu verir.
    private sealed class YalitilmisKlinikFabrikasi : WebApplicationFactory<Program>
    {
        public string SqliteDosyaYolu { get; } =
            Path.Combine(Path.GetTempPath(), $"maviiz_p18_{Guid.NewGuid():N}.db");

        public string BaglantiDizesi => $"Data Source={SqliteDosyaYolu};Pooling=False";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configBuilder) =>
            {
                configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = BaglantiDizesi,
                    ["DemoAdmin:Email"] = TestAdminEposta,
                    ["DemoAdmin:Password"] = TestAdminParola,
                    ["DemoAdmin:AdSoyad"] = "Test Klinik Yöneticisi"
                });
            });

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(
                    new SabitZamanSaglayici(new DateTimeOffset(2026, 12, 7, 5, 0, 0, TimeSpan.Zero)));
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
                        try
                        {
                            File.Delete(yol);
                        }
                        catch (IOException)
                        {
                            // Windows üzerinde eşzamanlı kapanış anındaki kısa dosya tutucu yarışı yoksayılır.
                        }
                    }
                }
            }
        }
    }

    // İki ayrı SQLite bağlantısı ve iki ayrı ApplicationDbContext + RandevuServisi örneği açan yardımcı:
    // Tek DbContext aynı anda iki paralel işlemde kullanılamaz ve bellek içi paylaşımla yarışı gizler.
    // Aynı geçici SQLite dosyasına açılan iki bağımsız SqliteConnection ise gerçek iki istemcinin
    // yazma kilidinde (BEGIN IMMEDIATE) yarışmasını bire bir simüle eder.
    private static (SqliteConnection Baglanti, ApplicationDbContext Baglam, RandevuServisi Servis)
        AyniDosyadaBagimsizServisAc(
            string baglantiDizesi,
            string kullaniciId,
            DateTimeOffset sabitUtc)
    {
        var sqlBaglanti = new SqliteConnection(baglantiDizesi);
        sqlBaglanti.Open();

        var secenekler = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(sqlBaglanti)
            .Options;

        var baglam = new ApplicationDbContext(secenekler);
        var saatServisi = new KlinikSaatServisi(new SabitZamanSaglayici(sabitUtc));
        var uygunlukServisi = new RandevuUygunlukServisi(baglam, saatServisi);
        var oturumServisi = new SahteOturumServisi(kullaniciId, Roller.Uye);
        var randevuServisi = new RandevuServisi(baglam, oturumServisi, saatServisi, uygunlukServisi);

        return (sqlBaglanti, baglam, randevuServisi);
    }

    private sealed record KurgusalOrtamVerisi(
        string Uye1Id,
        string Uye2Id,
        int CakilId,
        int ZeytinId,
        int MuayeneId,
        int AsiHizmetId,
        int Hekim1Id,
        int Hekim2Id);

    private static HttpClient YonetimliIstemciOlustur(WebApplicationFactory<Program> fabrika) =>
        fabrika.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

    private static HttpClient CerezsizIstemciOlustur(WebApplicationFactory<Program> fabrika) =>
        fabrika.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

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

    private static async Task GirisYapAsync(HttpClient istemci, string eposta, string parola)
    {
        var token = await AntiforgeryTokenAlAsync(istemci, "/Hesap/Giris");
        using var yanit = await istemci.PostAsync("/Hesap/Giris", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Eposta"] = eposta,
            ["Parola"] = parola
        }));
        Assert.Equal(HttpStatusCode.Redirect, yanit.StatusCode);
    }

    private static async Task UyeKaydetVeOturumAcAsync(HttpClient istemci, string adSoyad, string eposta)
    {
        var token = await AntiforgeryTokenAlAsync(istemci, "/Hesap/Kayit");
        using var yanit = await istemci.PostAsync("/Hesap/Kayit", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["AdSoyad"] = adSoyad,
            ["Eposta"] = eposta,
            ["Parola"] = TestOrtakParola,
            ["ParolaTekrar"] = TestOrtakParola
        }));
        Assert.Equal(HttpStatusCode.Redirect, yanit.StatusCode);
    }

    private static async Task<string> KisaOmurluBearerBelirteciAlAsync(HttpClient oturumluIstemci)
    {
        var csrf = await AntiforgeryTokenAlAsync(oturumluIstemci, "/Hesap/ErisimBelirteci");
        using var yanit = await oturumluIstemci.PostAsync(
            "/Hesap/ErisimBelirteciOlustur",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = csrf
            }));

        Assert.Equal(HttpStatusCode.OK, yanit.StatusCode);
        using var json = JsonDocument.Parse(await yanit.Content.ReadAsStringAsync());
        var accessToken = json.RootElement.GetProperty("accessToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(accessToken));
        return accessToken!;
    }

    private static async Task<McpClient> YetkiliMcpIstemcisiOlusturAsync(
        WebApplicationFactory<Program> fabrika,
        string bearerBelirteci)
    {
        var httpIstemci = CerezsizIstemciOlustur(fabrika);
        httpIstemci.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerBelirteci);
        var tasima = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(httpIstemci.BaseAddress!, "/mcp")
            },
            httpIstemci,
            loggerFactory: null,
            ownsHttpClient: true);

        return await McpClient.CreateAsync(tasima);
    }

    private static string IlkMetinIceriginiAl(CallToolResult sonuc)
    {
        var metin = Assert.IsType<TextContentBlock>(Assert.Single(sonuc.Content));
        return metin.Text!;
    }

    private static async Task<KurgusalOrtamVerisi> IkiUyeIkiVeterinerBirAdminKurAsync(
        IServiceProvider kokServisler,
        string uye1Eposta,
        string uye2Eposta,
        string hekim1Eposta,
        string hekim2Eposta)
    {
        await using var kapsam = kokServisler.CreateAsyncScope();
        var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var userManager = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();

        var uye1 = await userManager.FindByEmailAsync(uye1Eposta);
        var uye2 = await userManager.FindByEmailAsync(uye2Eposta);
        Assert.NotNull(uye1);
        Assert.NotNull(uye2);

        var hekimKullanici1 = new UygulamaKullanicisi
        {
            UserName = hekim1Eposta,
            Email = hekim1Eposta,
            AdSoyad = "Dr. Elif Demir",
            EmailConfirmed = true
        };
        var hekimKullanici2 = new UygulamaKullanicisi
        {
            UserName = hekim2Eposta,
            Email = hekim2Eposta,
            AdSoyad = "Dr. Mert Yılmaz",
            EmailConfirmed = true
        };
        Assert.True((await userManager.CreateAsync(hekimKullanici1, TestOrtakParola)).Succeeded);
        Assert.True((await userManager.CreateAsync(hekimKullanici2, TestOrtakParola)).Succeeded);
        await userManager.AddToRoleAsync(hekimKullanici1, Roller.Veteriner);
        await userManager.AddToRoleAsync(hekimKullanici2, Roller.Veteriner);

        var klinik = new Klinik
        {
            Ad = "Mavi İz Veteriner Kliniği",
            SaatDilimi = "Europe/Istanbul"
        };
        var sabah = new KlinikCalismaAraligi
        {
            Klinik = klinik,
            Gun = DayOfWeek.Monday,
            BaslangicSaati = new TimeOnly(9, 0),
            BitisSaati = new TimeOnly(12, 0)
        };
        var ogledenSonra = new KlinikCalismaAraligi
        {
            Klinik = klinik,
            Gun = DayOfWeek.Monday,
            BaslangicSaati = new TimeOnly(13, 0),
            BitisSaati = new TimeOnly(17, 0)
        };

        var muayene = new Hizmet
        {
            Klinik = klinik,
            Ad = "Genel Muayene",
            SureDakika = 30,
            UcretKurus = 60_000,
            AktifMi = true
        };
        var asi = new Hizmet
        {
            Klinik = klinik,
            Ad = "Aşı Uygulaması",
            SureDakika = 15,
            UcretKurus = 35_000,
            AktifMi = true
        };

        // Hekim 1 (Dr. Elif Demir): Genel Muayene ve Aşı Uygulaması verir.
        // Hekim 2 (Dr. Mert Yılmaz): Yalnız Genel Muayene verir.
        var hekim1 = new Veteriner
        {
            Klinik = klinik,
            AdSoyad = "Dr. Elif Demir",
            Unvan = "Uzman Veteriner Hekim",
            KullaniciId = hekimKullanici1.Id
        };
        var hekim2 = new Veteriner
        {
            Klinik = klinik,
            AdSoyad = "Dr. Mert Yılmaz",
            Unvan = "Veteriner Hekim",
            KullaniciId = hekimKullanici2.Id
        };

        var h1Muayene = new VeterinerHizmet { Veteriner = hekim1, Hizmet = muayene };
        var h1Asi = new VeterinerHizmet { Veteriner = hekim1, Hizmet = asi };
        var h2Muayene = new VeterinerHizmet { Veteriner = hekim2, Hizmet = muayene };

        var musait1 = new VeterinerMusaitlik
        {
            Veteriner = hekim1,
            Gun = DayOfWeek.Monday,
            BaslangicSaati = new TimeOnly(9, 0),
            BitisSaati = new TimeOnly(17, 0)
        };
        var musait2 = new VeterinerMusaitlik
        {
            Veteriner = hekim2,
            Gun = DayOfWeek.Monday,
            BaslangicSaati = new TimeOnly(9, 0),
            BitisSaati = new TimeOnly(17, 0)
        };

        var cakil = new EvcilHayvan
        {
            SahipId = uye1!.Id,
            Ad = "Çakıl",
            Tur = "Kedi",
            Irk = "Tekir",
            DogumTarihi = new DateOnly(2023, 5, 14),
            KiloKg = 4.5m
        };
        var zeytin = new EvcilHayvan
        {
            SahipId = uye2!.Id,
            Ad = "Zeytin",
            Tur = "Köpek",
            Irk = "Golden Retriever",
            DogumTarihi = new DateOnly(2022, 8, 20),
            KiloKg = 14.2m
        };

        var cakilAsi = new AsiKaydi
        {
            EvcilHayvan = cakil,
            Veteriner = hekim1,
            AsiAdi = "Kuduz Aşısı",
            UygulamaTarihi = new DateOnly(2026, 11, 20),
            SonrakiDozTarihi = new DateOnly(2026, 12, 20),
            Notlar = "Çakıl yıllık doz"
        };
        var zeytinAsi = new AsiKaydi
        {
            EvcilHayvan = zeytin,
            Veteriner = hekim2,
            AsiAdi = "Karma Aşı",
            UygulamaTarihi = new DateOnly(2026, 11, 25),
            SonrakiDozTarihi = new DateOnly(2026, 12, 25),
            Notlar = "Zeytin yıllık doz"
        };

        baglam.AddRange(
            klinik, sabah, ogledenSonra,
            muayene, asi,
            hekim1, hekim2,
            h1Muayene, h1Asi, h2Muayene,
            musait1, musait2,
            cakil, zeytin,
            cakilAsi, zeytinAsi);
        await baglam.SaveChangesAsync();

        return new KurgusalOrtamVerisi(
            uye1.Id,
            uye2.Id,
            cakil.Id,
            zeytin.Id,
            muayene.Id,
            asi.Id,
            hekim1.Id,
            hekim2.Id);
    }

    // KORUDUĞU KULLANICI HİKÂYESİ:
    // Bir üye MCP aracıyla randevu aldığında kayıt MVC ekranında hemen "Bekliyor" görünür; aynı veya
    // örtüşen saate başka bir kanaldan (REST API) gelen çakışan istek HTTP 409 ile reddedilir ve
    // yalnızca ilgili hekim onay verebilir (ikinci/ilgisiz hekimin onay isteği kesinlikle reddedilir).
    [Fact]
    public async Task McpIleOlusturulanRandevu_MvcDeBekliyorGorunur_RestCakisanIstegiReddeder_VeIlgisizHekimOnaylayamaz()
    {
        await using var fabrika = new YalitilmisKlinikFabrikasi();
        using var uye1Cerez = YonetimliIstemciOlustur(fabrika);
        using var uye2Cerez = YonetimliIstemciOlustur(fabrika);
        using var hekim2Cerez = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1Cerez, "Ayşe Kaya", "ayse.s1@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2Cerez, "Can Yılmaz", "can.s1@maviiz.local");

        var veri = await IkiUyeIkiVeterinerBirAdminKurAsync(
            fabrika.Services,
            "ayse.s1@maviiz.local",
            "can.s1@maviiz.local",
            "elif.s1@maviiz.local",
            "mert.s1@maviiz.local");

        await GirisYapAsync(hekim2Cerez, "mert.s1@maviiz.local", TestOrtakParola);

        var uye1Token = await KisaOmurluBearerBelirteciAlAsync(uye1Cerez);
        var uye2Token = await KisaOmurluBearerBelirteciAlAsync(uye2Cerez);

        // 1) MCP: Üye 1, Çakıl için Dr. Elif Demir'e 10:00–10:30 randevusu oluşturur.
        int mcpRandevuId;
        await using (var mcpUye1 = await YetkiliMcpIstemcisiOlusturAsync(fabrika, uye1Token))
        {
            var yazmaSonuc = await mcpUye1.CallToolAsync(
                "randevu_olustur",
                new Dictionary<string, object?>
                {
                    ["hayvanId"] = veri.CakilId,
                    ["hizmetId"] = veri.MuayeneId,
                    ["hekimId"] = veri.Hekim1Id,
                    ["baslangic"] = "2026-12-07T10:00:00+03:00"
                });
            Assert.NotEqual(true, yazmaSonuc.IsError);
            using var j = JsonDocument.Parse(IlkMetinIceriginiAl(yazmaSonuc));
            mcpRandevuId = j.RootElement.GetProperty("randevuId").GetInt32();
            Assert.Equal("Bekliyor", j.RootElement.GetProperty("durum").GetString());
        }

        // 2) MVC: Aynı kayıt Üye 1'in listesinde ve detayında "Bekliyor" olarak görünür.
        var mvcListeHtml = await uye1Cerez.GetStringAsync("/Randevularim");
        Assert.Contains("Çakıl", mvcListeHtml, StringComparison.Ordinal);
        Assert.Contains("Bekliyor", mvcListeHtml, StringComparison.Ordinal);

        var mvcDetayHtml = await uye1Cerez.GetStringAsync($"/Randevularim/Detay/{mcpRandevuId}");
        Assert.Contains("Dr. Elif Demir", mvcDetayHtml, StringComparison.Ordinal);
        Assert.Contains("10:00–10:30", mvcDetayHtml, StringComparison.Ordinal);
        Assert.Contains("Bekliyor", mvcDetayHtml, StringComparison.Ordinal);

        // 3) REST: Üye 2 aynı hekim (Dr. Elif Demir) için örtüşen 10:15 ve aynı 10:00 saatini ister -> HTTP 409 Conflict.
        using (var restUye2 = CerezsizIstemciOlustur(fabrika))
        {
            restUye2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", uye2Token);

            using var cakisan1 = await restUye2.PostAsJsonAsync("/api/randevular", new
            {
                hayvanId = veri.ZeytinId,
                hizmetId = veri.MuayeneId,
                hekimId = veri.Hekim1Id,
                baslangic = "2026-12-07T10:15:00+03:00"
            });
            Assert.Equal(HttpStatusCode.Conflict, cakisan1.StatusCode);

            using var cakisan2 = await restUye2.PostAsJsonAsync("/api/randevular", new
            {
                hayvanId = veri.ZeytinId,
                hizmetId = veri.MuayeneId,
                hekimId = veri.Hekim1Id,
                baslangic = "2026-12-07T10:00:00+03:00"
            });
            Assert.Equal(HttpStatusCode.Conflict, cakisan2.StatusCode);
        }

        // 4) İlgisiz hekim (Dr. Mert Yılmaz / Hekim 2), Hekim 1'in randevusunu göremez ve onaylayamaz.
        using (var detayDeneme = await hekim2Cerez.GetAsync($"/Veteriner/Randevu/{mcpRandevuId}"))
        {
            Assert.Equal(HttpStatusCode.Redirect, detayDeneme.StatusCode);
            Assert.Contains("/Hesap/ErisimEngellendi", detayDeneme.Headers.Location?.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        var hekim2AntiToken = await AntiforgeryTokenAlAsync(hekim2Cerez, "/Veteriner");
        using (var onayDeneme = await hekim2Cerez.PostAsync(
            $"/Veteriner/Randevu/{mcpRandevuId}/Onayla",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = hekim2AntiToken
            })))
        {
            Assert.Equal(HttpStatusCode.Redirect, onayDeneme.StatusCode);
            Assert.Contains("/Hesap/ErisimEngellendi", onayDeneme.Headers.Location?.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        // NEDEN VERİTABANI SATIR SAYISINA DA BAKILIR?
        // HTTP 409 yanıtı hata mesajının döndüğünü gösterir; ancak satır sayısını doğrudan
        // veritabanından kontrol etmek çakışan veya yetkisiz çağrıların arka planda fazladan satır
        // eklemediğini ve randevu durumunun hâlâ Bekliyor kaldığını kesin olarak kanıtlar.
        await using var kontrolKapsam = fabrika.Services.CreateAsyncScope();
        var db = kontrolKapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.Randevular.CountAsync());
        var kayit = await db.Randevular.SingleAsync();
        Assert.Equal(RandevuDurumu.Bekliyor, kayit.Durum);
    }

    // KORUDUĞU KULLANICI HİKÂYESİ:
    // İki ayrı hayvan sahibinin evcil hayvanları, randevuları ve aşı kayıtları MVC, REST API ve
    // MCP aracında birbirinden yalıtılmış kalır; ikinci sahip birinci sahibin randevusu için API
    // veya MVC detayı istediğinde HTTP 404 alır.
    [Fact]
    public async Task IkiUyeninHayvanRandevuVeAsilari_MvcRestVeMcpUzerindeBirbirindenAyriKalir()
    {
        await using var fabrika = new YalitilmisKlinikFabrikasi();
        using var uye1Cerez = YonetimliIstemciOlustur(fabrika);
        using var uye2Cerez = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1Cerez, "Ayşe Kaya", "ayse.s2@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2Cerez, "Can Yılmaz", "can.s2@maviiz.local");

        var veri = await IkiUyeIkiVeterinerBirAdminKurAsync(
            fabrika.Services,
            "ayse.s2@maviiz.local",
            "can.s2@maviiz.local",
            "elif.s2@maviiz.local",
            "mert.s2@maviiz.local");

        var uye1Token = await KisaOmurluBearerBelirteciAlAsync(uye1Cerez);
        var uye2Token = await KisaOmurluBearerBelirteciAlAsync(uye2Cerez);

        // Her iki üye kendi hayvanı için ayrı randevu oluşturur.
        int uye1RandevuId;
        using (var rest1 = CerezsizIstemciOlustur(fabrika))
        {
            rest1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", uye1Token);
            using var r1 = await rest1.PostAsJsonAsync("/api/randevular", new
            {
                hayvanId = veri.CakilId,
                hizmetId = veri.MuayeneId,
                hekimId = veri.Hekim1Id,
                baslangic = "2026-12-07T09:30:00+03:00"
            });
            Assert.Equal(HttpStatusCode.Created, r1.StatusCode);
            using var j1 = JsonDocument.Parse(await r1.Content.ReadAsStringAsync());
            uye1RandevuId = j1.RootElement.GetProperty("id").GetInt32();
        }

        using (var rest2 = CerezsizIstemciOlustur(fabrika))
        {
            rest2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", uye2Token);
            using var r2 = await rest2.PostAsJsonAsync("/api/randevular", new
            {
                hayvanId = veri.ZeytinId,
                hizmetId = veri.MuayeneId,
                hekimId = veri.Hekim2Id,
                baslangic = "2026-12-07T11:00:00+03:00"
            });
            Assert.Equal(HttpStatusCode.Created, r2.StatusCode);

            // REST (Bearer): İkinci sahip birinci sahibin randevusunu ister -> HTTP 404 NotFound.
            using var caprazApi = await rest2.GetAsync($"/api/randevular/{uye1RandevuId}");
            Assert.Equal(HttpStatusCode.NotFound, caprazApi.StatusCode);
        }

        // REST (Çerez oturumu): İkinci sahibin çereziyle de HTTP 404 NotFound döner.
        using (var caprazApiCerez = await uye2Cerez.GetAsync($"/api/randevular/{uye1RandevuId}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, caprazApiCerez.StatusCode);
        }

        // MVC: İkinci sahibin listesinde yalnız Zeytin vardır; Çakıl detayı ve randevusu 404 döner.
        var uye2HayvanlarHtml = await uye2Cerez.GetStringAsync("/Hayvanlarim");
        Assert.Contains("Zeytin", uye2HayvanlarHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("Çakıl", uye2HayvanlarHtml, StringComparison.Ordinal);

        var uye2RandevularHtml = await uye2Cerez.GetStringAsync("/Randevularim");
        Assert.Contains("Zeytin", uye2RandevularHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("Çakıl", uye2RandevularHtml, StringComparison.Ordinal);

        using (var yabanciHayvanDetay = await uye2Cerez.GetAsync($"/Hayvanlarim/Detay/{veri.CakilId}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, yabanciHayvanDetay.StatusCode);
        }
        using (var yabanciRandevuDetay = await uye2Cerez.GetAsync($"/Randevularim/Detay/{uye1RandevuId}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, yabanciRandevuDetay.StatusCode);
        }

        // MCP: İkinci üyenin aşı takvimi yalnız kendi Karma Aşı kaydını döner; Çakıl'ın kimliği hata alır.
        await using var mcpUye2 = await YetkiliMcpIstemcisiOlusturAsync(fabrika, uye2Token);
        var uye2AsiSonucu = await mcpUye2.CallToolAsync(
            "asi_takvimi",
            new Dictionary<string, object?> { ["hayvanAdi"] = "Zeytin" });
        Assert.NotEqual(true, uye2AsiSonucu.IsError);
        var uye2AsiMetni = IlkMetinIceriginiAl(uye2AsiSonucu);
        Assert.Contains("Karma Aşı", uye2AsiMetni, StringComparison.Ordinal);
        Assert.DoesNotContain("Kuduz Aşısı", uye2AsiMetni, StringComparison.Ordinal);

        var caprazMcpAsi = await mcpUye2.CallToolAsync(
            "asi_takvimi",
            new Dictionary<string, object?> { ["hayvanId"] = veri.CakilId });
        Assert.True(caprazMcpAsi.IsError);

        await using var kontrolKapsam = fabrika.Services.CreateAsyncScope();
        var db = kontrolKapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(2, await db.Randevular.CountAsync());
    }

    // KORUDUĞU KULLANICI HİKÂYESİ:
    // Bir randevu bitişine bitişik hemen sonraki saat (10:00–10:30 ardından 10:30–11:00) alınabilir;
    // hekimin reddettiği randevunun saati uygunluk sorgusunda hemen yeniden açılır; hizmet ücreti
    // sonradan değişse bile tamamlanmış eski randevunun ücreti ve ciro raporu önceki tarifede sabit kalır.
    [Fact]
    public async Task ReddedilenSaatYenidenAcilir_BitiseBitisikSaatAlinir_VeUcretDegisikligiCiroyuEtkilemez()
    {
        await using var fabrika = new YalitilmisKlinikFabrikasi();
        using var adminCerez = YonetimliIstemciOlustur(fabrika);
        using var hekim1Cerez = YonetimliIstemciOlustur(fabrika);
        using var uye1Cerez = YonetimliIstemciOlustur(fabrika);
        using var uye2Cerez = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1Cerez, "Ayşe Kaya", "ayse.s3@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2Cerez, "Can Yılmaz", "can.s3@maviiz.local");

        var veri = await IkiUyeIkiVeterinerBirAdminKurAsync(
            fabrika.Services,
            "ayse.s3@maviiz.local",
            "can.s3@maviiz.local",
            "elif.s3@maviiz.local",
            "mert.s3@maviiz.local");

        await GirisYapAsync(adminCerez, TestAdminEposta, TestAdminParola);
        await GirisYapAsync(hekim1Cerez, "elif.s3@maviiz.local", TestOrtakParola);

        var uye1Token = await KisaOmurluBearerBelirteciAlAsync(uye1Cerez);
        var uye2Token = await KisaOmurluBearerBelirteciAlAsync(uye2Cerez);

        // 1) Üye 1: 10:00–10:30 alır (600 TL = 60.000 kuruş).
        int r1Id;
        using (var rest1 = CerezsizIstemciOlustur(fabrika))
        {
            rest1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", uye1Token);
            using var r1 = await rest1.PostAsJsonAsync("/api/randevular", new
            {
                hayvanId = veri.CakilId,
                hizmetId = veri.MuayeneId,
                hekimId = veri.Hekim1Id,
                baslangic = "2026-12-07T10:00:00+03:00"
            });
            Assert.Equal(HttpStatusCode.Created, r1.StatusCode);
            using var j1 = JsonDocument.Parse(await r1.Content.ReadAsStringAsync());
            r1Id = j1.RootElement.GetProperty("id").GetInt32();
        }

        // 2) Bitişe bitişik saat: Üye 2 hemen 10:30–11:00 saatini aynı hekimden alır -> 201 Created.
        int r2Id;
        using (var rest2 = CerezsizIstemciOlustur(fabrika))
        {
            rest2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", uye2Token);
            using var r2 = await rest2.PostAsJsonAsync("/api/randevular", new
            {
                hayvanId = veri.ZeytinId,
                hizmetId = veri.MuayeneId,
                hekimId = veri.Hekim1Id,
                baslangic = "2026-12-07T10:30:00+03:00"
            });
            Assert.Equal(HttpStatusCode.Created, r2.StatusCode);
            using var j2 = JsonDocument.Parse(await r2.Content.ReadAsStringAsync());
            r2Id = j2.RootElement.GetProperty("id").GetInt32();
        }

        // 3) Dr. Elif Demir ilk randevuyu reddeder -> 10:00 saati uygun saat API'sinde yeniden açılır ve alınabilir.
        var reddetToken = await AntiforgeryTokenAlAsync(hekim1Cerez, $"/Veteriner/Randevu/{r1Id}");
        using (var reddetYanit = await hekim1Cerez.PostAsync(
            $"/Veteriner/Randevu/{r1Id}/Reddet",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = reddetToken
            })))
        {
            Assert.Equal(HttpStatusCode.Redirect, reddetYanit.StatusCode);
        }

        var saatApiMetni = await uye1Cerez.GetStringAsync(
            $"/api/uygun-saatler?hizmetId={veri.MuayeneId}&tarih=2026-12-07");
        using (var saatJson = JsonDocument.Parse(saatApiMetni))
        {
            var hekim1Saatler = saatJson.RootElement
                .GetProperty("hekimler")
                .EnumerateArray()
                .First(h => h.GetProperty("veterinerId").GetInt32() == veri.Hekim1Id)
                .GetProperty("uygunSaatler")
                .EnumerateArray()
                .Select(s => s.GetProperty("baslangic").GetString())
                .ToHashSet();

            Assert.Contains("10:00", hekim1Saatler);
            Assert.DoesNotContain("10:30", hekim1Saatler);
        }

        // Üye 1 reddedilen 10:00–10:30 saatini yeniden Bekliyor olarak alabilir.
        using (var rest1 = CerezsizIstemciOlustur(fabrika))
        {
            rest1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", uye1Token);
            using var tekrar10 = await rest1.PostAsJsonAsync("/api/randevular", new
            {
                hayvanId = veri.CakilId,
                hizmetId = veri.MuayeneId,
                hekimId = veri.Hekim1Id,
                baslangic = "2026-12-07T10:00:00+03:00"
            });
            Assert.Equal(HttpStatusCode.Created, tekrar10.StatusCode);
        }

        // 4) Dr. Elif Demir 10:30–11:00 randevusunu onaylayıp tamamlar (GecerliUcretKurus = 60.000).
        var onaylaToken = await AntiforgeryTokenAlAsync(hekim1Cerez, $"/Veteriner/Randevu/{r2Id}");
        using (var onayYanit = await hekim1Cerez.PostAsync(
            $"/Veteriner/Randevu/{r2Id}/Onayla",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = onaylaToken
            })))
        {
            Assert.Equal(HttpStatusCode.Redirect, onayYanit.StatusCode);
        }

        var tamamlaToken = await AntiforgeryTokenAlAsync(hekim1Cerez, $"/Veteriner/Randevu/{r2Id}");
        using (var tamamYanit = await hekim1Cerez.PostAsync(
            $"/Veteriner/Randevu/{r2Id}/Tamamla",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = tamamlaToken
            })))
        {
            Assert.Equal(HttpStatusCode.Redirect, tamamYanit.StatusCode);
        }

        // 5) Admin hizmet ücretini 600 TL'den 900 TL'ye yükseltir; rapor yalnız tamamlanan eski 60.000 kuruşu gösterir.
        var duzenleToken = await AntiforgeryTokenAlAsync(adminCerez, $"/Admin/Hizmetler/Duzenle/{veri.MuayeneId}");
        using (var fiyatYanit = await adminCerez.PostAsync(
            $"/Admin/Hizmetler/Duzenle/{veri.MuayeneId}",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = duzenleToken,
                ["Id"] = veri.MuayeneId.ToString(),
                ["Ad"] = "Genel Muayene",
                ["SureDakika"] = "30",
                ["UcretTl"] = "900",
                ["AktifMi"] = "true"
            })))
        {
            Assert.Equal(HttpStatusCode.Redirect, fiyatYanit.StatusCode);
        }

        var raporMetni = await adminCerez.GetStringAsync(
            "/api/raporlar/hizmetler?baslangic=2026-12-07&bitis=2026-12-07");
        using (var raporJson = JsonDocument.Parse(raporMetni))
        {
            var satir = Assert.Single(raporJson.RootElement.EnumerateArray());
            Assert.Equal("Genel Muayene", satir.GetProperty("hizmetAdi").GetString());
            Assert.Equal(1, satir.GetProperty("tamamlananAdet").GetInt32());
            Assert.Equal(60_000, satir.GetProperty("ciroKurus").GetInt64());
        }

        // Veritabanı doğrulaması: Hizmet ücreti 90.000 kuruşa çıksa da tamamlanan randevuda 60.000 kuruş korunur.
        await using var kontrolKapsam = fabrika.Services.CreateAsyncScope();
        var db = kontrolKapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var guncelHizmet = await db.Hizmetler.SingleAsync(h => h.Id == veri.MuayeneId);
        var tamamlananRandevu = await db.Randevular.SingleAsync(r => r.Id == r2Id);
        Assert.Equal(90_000, guncelHizmet.UcretKurus);
        Assert.Equal(60_000, tamamlananRandevu.GecerliUcretKurus);
        Assert.Equal(3, await db.Randevular.CountAsync()); // 1 Reddedildi + 1 Tamamlandi + 1 yeni Bekliyor
    }

    // KORUDUĞU KULLANICI HİKÂYESİ:
    // Aynı geçici SQLite dosyasına iki bağımsız bağlantıdan eşzamanlı olarak gelen çakışan
    // (10:00–10:30 ile 10:15–10:45) veya aynı saatli (14:00–14:30 ile 14:00–14:30) iki randevu
    // isteğinden yalnızca biri kaydedilir; veritabanında tek satır kalır ve çift rezervasyon önlenir.
    [Fact]
    public async Task IkiAyriSqliteBaglantisiyla_AyniDosyadaEszamanliIkiRandevuIstegi_YalnizTekSatirBirakir()
    {
        await using var fabrika = new YalitilmisKlinikFabrikasi();
        using var uye1Cerez = YonetimliIstemciOlustur(fabrika);
        using var uye2Cerez = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1Cerez, "Ayşe Kaya", "ayse.s4@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2Cerez, "Can Yılmaz", "can.s4@maviiz.local");

        var veri = await IkiUyeIkiVeterinerBirAdminKurAsync(
            fabrika.Services,
            "ayse.s4@maviiz.local",
            "can.s4@maviiz.local",
            "elif.s4@maviiz.local",
            "mert.s4@maviiz.local");

        var sabitUtc = new DateTimeOffset(2026, 12, 7, 5, 0, 0, TimeSpan.Zero);

        // 1) Aynı geçici SQLite dosyasına iki ayrı SqliteConnection üzerinden örtüşen 10:00 ve 10:15 yarışı
        var (c1, b1, s1) = AyniDosyadaBagimsizServisAc(fabrika.BaglantiDizesi, veri.Uye1Id, sabitUtc);
        var (c2, b2, s2) = AyniDosyadaBagimsizServisAc(fabrika.BaglantiDizesi, veri.Uye2Id, sabitUtc);
        await using (c1)
        await using (b1)
        await using (c2)
        await using (b2)
        {
            using var kapi1 = new Barrier(2);

            var g1 = Task.Run(async () =>
            {
                kapi1.SignalAndWait();
                return await s1.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                    veri.CakilId, veri.MuayeneId, veri.Hekim1Id, PazartesiTarihi, new TimeOnly(10, 0)));
            });
            var g2 = Task.Run(async () =>
            {
                kapi1.SignalAndWait();
                return await s2.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                    veri.ZeytinId, veri.MuayeneId, veri.Hekim1Id, PazartesiTarihi, new TimeOnly(10, 15)));
            });

            var sonuclar1 = await Task.WhenAll(g1, g2);
            var kazanan1 = Assert.Single(sonuclar1, r => r.BasariliMi);
            var kaybeden1 = Assert.Single(sonuclar1, r => !r.BasariliMi);
            Assert.Equal(RandevuDurumu.Bekliyor, kazanan1.Veri!.Durum);
            Assert.Equal(IslemDurumu.Cakisma, kaybeden1.Durum);
        }

        // 2) İkinci eşzamanlı pencere: 14:00–14:30 için aynı başlangıç saatine iki ayrı bağlantı yarışı
        var (c3, b3, s3) = AyniDosyadaBagimsizServisAc(fabrika.BaglantiDizesi, veri.Uye1Id, sabitUtc);
        var (c4, b4, s4) = AyniDosyadaBagimsizServisAc(fabrika.BaglantiDizesi, veri.Uye2Id, sabitUtc);
        await using (c3)
        await using (b3)
        await using (c4)
        await using (b4)
        {
            using var kapi2 = new Barrier(2);

            var g3 = Task.Run(async () =>
            {
                kapi2.SignalAndWait();
                return await s3.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                    veri.CakilId, veri.MuayeneId, veri.Hekim2Id, PazartesiTarihi, new TimeOnly(14, 0)));
            });
            var g4 = Task.Run(async () =>
            {
                kapi2.SignalAndWait();
                return await s4.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                    veri.ZeytinId, veri.MuayeneId, veri.Hekim2Id, PazartesiTarihi, new TimeOnly(14, 0)));
            });

            var sonuclar2 = await Task.WhenAll(g3, g4);
            Assert.Single(sonuclar2, r => r.BasariliMi);
            var kaybeden2 = Assert.Single(sonuclar2, r => !r.BasariliMi);
            Assert.Equal(IslemDurumu.Cakisma, kaybeden2.Durum);
        }

        // DOĞRULAMADA NEDEN VERİTABANI SATIR SAYISINA BAKILIR?
        // Her yarış sonunda bir çağrı başarı, diğeri Cakisma sonucu alsa bile gerçek dosya üzerindeki
        // yazma kilidinin tek satır bıraktığını kesinleştirmek için üçüncü bağımsız bağlantıyla
        // hekim/pencere başına tam 1 kayıt (toplam 2 kayıt) kaldığı doğrulanır.
        await using var kontrolKapsam = fabrika.Services.CreateAsyncScope();
        var db = kontrolKapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.Randevular.CountAsync(r => r.VeterinerId == veri.Hekim1Id));
        Assert.Equal(1, await db.Randevular.CountAsync(r => r.VeterinerId == veri.Hekim2Id));
        Assert.Equal(2, await db.Randevular.CountAsync());
    }
}
