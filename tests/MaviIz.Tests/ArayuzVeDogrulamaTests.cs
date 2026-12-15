using System.Net;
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
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Security;

namespace MaviIz.Tests;

/// <summary>
/// P17 kapsamında Admin, Veteriner ve Üye girişinden sonra ana ekranda sunulan rol bazlı
/// hızlı işlemleri, Türkçe istemci/sunucu form doğrulamalarını (4,5 kg kabulü, JS kapalıyken
/// negatif kilo ve geçersiz ücret/süre/tarih reddi) ve randevu alıp onaylama akışını doğrular.
/// </summary>
public class ArayuzVeDogrulamaTests
{
    private const string TestAdminEposta = "test.admin@maviiz.local";
    private const string TestAdminParola = "kisa";
    private const string TestOrtakParola = "Arayuz17";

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

    private sealed class YalitilmisArayuzFabrikasi : WebApplicationFactory<Program>
    {
        public string SqliteDosyaYolu { get; } =
            Path.Combine(Path.GetTempPath(), $"maviiz_p17_{Guid.NewGuid():N}.db");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configBuilder) =>
            {
                configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = $"Data Source={SqliteDosyaYolu};Pooling=False",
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
                            // Windows üzerinde kapanış anındaki kısa dosya tutucu yarışı yoksayılır.
                        }
                    }
                }
            }
        }
    }

    private static HttpClient YonetimliIstemciOlustur(WebApplicationFactory<Program> fabrika) =>
        fabrika.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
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

    private static async Task<(int MuayeneId, int HekimId)> KlinikVeHekimKurAsync(
        IServiceProvider kokServisler,
        string hekimEposta)
    {
        await using var kapsam = kokServisler.CreateAsyncScope();
        var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var userManager = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();

        var hekimKullanici = new UygulamaKullanicisi
        {
            UserName = hekimEposta,
            Email = hekimEposta,
            AdSoyad = "Dr. Elif Demir",
            EmailConfirmed = true
        };
        Assert.True((await userManager.CreateAsync(hekimKullanici, TestOrtakParola)).Succeeded);
        await userManager.AddToRoleAsync(hekimKullanici, Roller.Veteriner);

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

        var hekim = new Veteriner
        {
            Klinik = klinik,
            AdSoyad = "Dr. Elif Demir",
            Unvan = "Veteriner Hekim",
            KullaniciId = hekimKullanici.Id
        };
        var yetki = new VeterinerHizmet
        {
            Veteriner = hekim,
            Hizmet = muayene
        };
        var musaitlik = new VeterinerMusaitlik
        {
            Veteriner = hekim,
            Gun = DayOfWeek.Monday,
            BaslangicSaati = new TimeOnly(9, 0),
            BitisSaati = new TimeOnly(17, 0)
        };

        baglam.AddRange(klinik, sabah, ogledenSonra, muayene, hekim, yetki, musaitlik);
        await baglam.SaveChangesAsync();

        return (muayene.Id, hekim.Id);
    }

    [Fact]
    public async Task AnaSayfa_HerRolIcinEnSikIslemleriErisilirKilar()
    {
        await using var fabrika = new YalitilmisArayuzFabrikasi();
        using var ziyaretciIstemci = YonetimliIstemciOlustur(fabrika);
        using var adminIstemci = YonetimliIstemciOlustur(fabrika);
        using var veterinerIstemci = YonetimliIstemciOlustur(fabrika);
        using var uyeIstemci = YonetimliIstemciOlustur(fabrika);

        await KlinikVeHekimKurAsync(fabrika.Services, "vet.home@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uyeIstemci, "Ayşe Kaya", "uye.home@maviiz.local");
        await GirisYapAsync(adminIstemci, TestAdminEposta, TestAdminParola);
        await GirisYapAsync(veterinerIstemci, "vet.home@maviiz.local", TestOrtakParola);

        var ziyaretciHtml = await ziyaretciIstemci.GetStringAsync("/");
        Assert.DoesNotContain("Hızlı İşlemleriniz", ziyaretciHtml, StringComparison.Ordinal);
        Assert.Contains("/Hesap/Giris", ziyaretciHtml, StringComparison.Ordinal);
        Assert.Contains("/Hesap/Kayit", ziyaretciHtml, StringComparison.Ordinal);

        var adminHtml = await adminIstemci.GetStringAsync("/");
        Assert.Contains("Hızlı İşlemleriniz", adminHtml, StringComparison.Ordinal);
        Assert.Contains("Etkin Rol: Admin", adminHtml, StringComparison.Ordinal);
        Assert.Contains("/Admin/Klinik", adminHtml, StringComparison.Ordinal);
        Assert.Contains("/Admin/Hizmetler", adminHtml, StringComparison.Ordinal);
        Assert.Contains("/Admin/Raporlar", adminHtml, StringComparison.Ordinal);

        var vetHtml = await veterinerIstemci.GetStringAsync("/");
        Assert.Contains("Hızlı İşlemleriniz", vetHtml, StringComparison.Ordinal);
        Assert.Contains("Etkin Rol: Veteriner", vetHtml, StringComparison.Ordinal);
        Assert.Contains("/Veteriner?durum=Bekliyor", vetHtml, StringComparison.Ordinal);
        Assert.Contains("/Asilar/Olustur", vetHtml, StringComparison.Ordinal);

        var uyeHtml = await uyeIstemci.GetStringAsync("/");
        Assert.Contains("Hızlı İşlemleriniz", uyeHtml, StringComparison.Ordinal);
        Assert.Contains("Etkin Rol: Üye", uyeHtml, StringComparison.Ordinal);
        Assert.Contains("/Randevularim/Olustur", uyeHtml, StringComparison.Ordinal);
        Assert.Contains("/Hayvanlarim/Olustur", uyeHtml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvcilHayvanFormu_4Virgul5KgKaydeder_NegatifVeSifirKiloJsKapaliykenSunucudaReddedilir()
    {
        await using var fabrika = new YalitilmisArayuzFabrikasi();
        using var uyeIstemci = YonetimliIstemciOlustur(fabrika);
        await UyeKaydetVeOturumAcAsync(uyeIstemci, "Ayşe Kaya", "ayse.kilo@maviiz.local");

        // 1) Formda Türkçe istemci doğrulama öznitelikleri yer alır ve boş hata kutusu gizlenmeye hazırdır.
        var formHtml = await uyeIstemci.GetStringAsync("/Hayvanlarim/Olustur");
        Assert.Contains("data-val-pozitifkilo=\"Kilo sıfırdan büyük olmalıdır (ör. 4,5).\"", formHtml, StringComparison.Ordinal);
        Assert.Contains("data-val-gelecekteolamaz=\"Doğum tarihi bugünden ileri bir tarih olamaz.\"", formHtml, StringComparison.Ordinal);

        // 2) JS kapalıymış gibi doğrudan sunucuya "-4,5" gönderildiğinde sunucu ModelState reddeder (HTTP 200 form).
        var token1 = await AntiforgeryTokenAlAsync(uyeIstemci, "/Hayvanlarim/Olustur");
        using (var negatifYanit = await uyeIstemci.PostAsync("/Hayvanlarim/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token1,
            ["Ad"] = "Çakıl",
            ["Tur"] = "Kedi",
            ["Irk"] = "Tekir",
            ["DogumTarihi"] = "2023-05-14",
            ["KiloKg"] = "-4,5"
        })))
        {
            Assert.Equal(HttpStatusCode.OK, negatifYanit.StatusCode);
            var hataHtml = await negatifYanit.Content.ReadAsStringAsync();
            Assert.Contains("Kilo sıfırdan büyük", hataHtml, StringComparison.Ordinal);
        }

        // 3) "0" ve gelecek tarih de sunucuda Türkçe hata mesajıyla reddedilir.
        var token2 = await AntiforgeryTokenAlAsync(uyeIstemci, "/Hayvanlarim/Olustur");
        using (var sifirYanit = await uyeIstemci.PostAsync("/Hayvanlarim/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token2,
            ["Ad"] = "Çakıl",
            ["Tur"] = "Kedi",
            ["Irk"] = "Tekir",
            ["DogumTarihi"] = "2026-12-20",
            ["KiloKg"] = "0"
        })))
        {
            Assert.Equal(HttpStatusCode.OK, sifirYanit.StatusCode);
            var hataHtml = await sifirYanit.Content.ReadAsStringAsync();
            Assert.Contains("Kilo sıfırdan büyük", hataHtml, StringComparison.Ordinal);
            Assert.Contains("Doğum tarihi bugünden ileri bir tarih olamaz.", hataHtml, StringComparison.Ordinal);
        }

        // 4) Geçerli "4,5" Türkçe ondalık girişi 4.5m olarak kaydedilir ve listede "4,5 kg" görünür.
        var token3 = await AntiforgeryTokenAlAsync(uyeIstemci, "/Hayvanlarim/Olustur");
        using (var basariYanit = await uyeIstemci.PostAsync("/Hayvanlarim/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token3,
            ["Ad"] = "Çakıl",
            ["Tur"] = "Kedi",
            ["Irk"] = "Tekir",
            ["DogumTarihi"] = "2023-05-14",
            ["KiloKg"] = "4,5"
        })))
        {
            Assert.Equal(HttpStatusCode.Redirect, basariYanit.StatusCode);
        }

        var listeHtml = await uyeIstemci.GetStringAsync("/Hayvanlarim");
        Assert.Contains("4,5 kg", listeHtml, StringComparison.Ordinal);

        await using var dbKapsam = fabrika.Services.CreateAsyncScope();
        var baglam = dbKapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var kayit = await baglam.EvcilHayvanlar.SingleAsync();
        Assert.Equal(4.5m, kayit.KiloKg);
    }

    [Fact]
    public async Task SunucuModelBinding_TurkceUcretVeGecersizSayiTarihGirdileriniDogruIsler()
    {
        await using var fabrika = new YalitilmisArayuzFabrikasi();
        await KlinikVeHekimKurAsync(fabrika.Services, "vet.bind@maviiz.local");
        using var adminIstemci = YonetimliIstemciOlustur(fabrika);
        await GirisYapAsync(adminIstemci, TestAdminEposta, TestAdminParola);

        // 1) JS kapalıymış gibi SureDakika="abc" ve UcretTl="-50" gönderildiğinde İngilizce değil Türkçe hata dönmelidir.
        var token1 = await AntiforgeryTokenAlAsync(adminIstemci, "/Admin/Hizmetler/Olustur");
        using (var gecersizYanit = await adminIstemci.PostAsync("/Admin/Hizmetler/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token1,
            ["Ad"] = "Hatalı Deneme",
            ["SureDakika"] = "abc",
            ["UcretTl"] = "-50",
            ["AktifMi"] = "true"
        })))
        {
            Assert.Equal(HttpStatusCode.OK, gecersizYanit.StatusCode);
            var html = await gecersizYanit.Content.ReadAsStringAsync();
            Assert.DoesNotContain("is not valid", html, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("değeri", html, StringComparison.Ordinal);
            Assert.Contains("Ücret sıfır veya daha büyük", html, StringComparison.Ordinal);
        }

        // 2) "350,50" Türkçe TL girişi tek noktada 35.050 kuruşa çevrilerek kaydedilir.
        var token2 = await AntiforgeryTokenAlAsync(adminIstemci, "/Admin/Hizmetler/Olustur");
        using (var gecerliYanit = await adminIstemci.PostAsync("/Admin/Hizmetler/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token2,
            ["Ad"] = "Aşı Uygulaması",
            ["SureDakika"] = "15",
            ["UcretTl"] = "350,50",
            ["AktifMi"] = "true"
        })))
        {
            Assert.Equal(HttpStatusCode.Redirect, gecerliYanit.StatusCode);
        }

        await using var dbKapsam = fabrika.Services.CreateAsyncScope();
        var baglam = dbKapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var asi = await baglam.Hizmetler.SingleAsync(h => h.Ad == "Aşı Uygulaması");
        Assert.Equal(35_050, asi.UcretKurus);
    }

    [Fact]
    public async Task UyeRandevuAlir_VeVeterinerPanelindenOnaylanir()
    {
        await using var fabrika = new YalitilmisArayuzFabrikasi();
        var (muayeneId, hekimId) = await KlinikVeHekimKurAsync(fabrika.Services, "vet.akisi@maviiz.local");

        using var uyeIstemci = YonetimliIstemciOlustur(fabrika);
        using var veterinerIstemci = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uyeIstemci, "Ayşe Kaya", "ayse.akisi@maviiz.local");
        await GirisYapAsync(veterinerIstemci, "vet.akisi@maviiz.local", TestOrtakParola);

        // 1) Üye 4,5 kg Çakıl ekler.
        var hayvanToken = await AntiforgeryTokenAlAsync(uyeIstemci, "/Hayvanlarim/Olustur");
        using (var hYanit = await uyeIstemci.PostAsync("/Hayvanlarim/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = hayvanToken,
            ["Ad"] = "Çakıl",
            ["Tur"] = "Kedi",
            ["Irk"] = "Tekir",
            ["DogumTarihi"] = "2023-05-14",
            ["KiloKg"] = "4,5"
        })))
        {
            Assert.Equal(HttpStatusCode.Redirect, hYanit.StatusCode);
        }

        var hayvanListeHtml = await uyeIstemci.GetStringAsync("/Hayvanlarim");
        var hayvanId = int.Parse(Regex.Match(hayvanListeHtml, @"/Hayvanlarim/Detay/(\d+)").Groups[1].Value);

        // 2) Üye 10:30 randevusu oluşturur.
        var tarihStr = PazartesiTarihi.ToString("yyyy-MM-dd");
        var randevuToken = await AntiforgeryTokenAlAsync(
            uyeIstemci,
            $"/Randevularim/Olustur?hizmetId={muayeneId}&tarih={tarihStr}");
        using (var rYanit = await uyeIstemci.PostAsync("/Randevularim/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = randevuToken,
            ["EvcilHayvanId"] = hayvanId.ToString(),
            ["HizmetId"] = muayeneId.ToString(),
            ["KlinikYerelTarihi"] = tarihStr,
            ["VeterinerId"] = hekimId.ToString(),
            ["BaslangicSaati"] = "10:30"
        })))
        {
            Assert.Equal(HttpStatusCode.Redirect, rYanit.StatusCode);
        }

        // 3) Veteriner kendi panelinden Bekliyor randevusunu görür ve onaylar.
        var vetPanelHtml = await veterinerIstemci.GetStringAsync("/Veteriner?durum=Bekliyor");
        Assert.Contains("Çakıl", vetPanelHtml, StringComparison.Ordinal);
        var onaylaMatch = Regex.Match(
            vetPanelHtml,
            @"action=""/Veteriner/Randevu/(\d+)/Onayla""[^>]*>.*?name=""__RequestVerificationToken""[^>]*value=""([^""]+)""",
            RegexOptions.Singleline | RegexOptions.IgnoreCase);
        Assert.True(onaylaMatch.Success, "Veteriner panelinde Onayla formu bulunamadı.");

        var randevuId = int.Parse(onaylaMatch.Groups[1].Value);
        var onaylaToken = WebUtility.HtmlDecode(onaylaMatch.Groups[2].Value);

        using (var onayYanit = await veterinerIstemci.PostAsync($"/Veteriner/Randevu/{randevuId}/Onayla",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = onaylaToken,
                ["donus"] = "liste"
            })))
        {
            Assert.Equal(HttpStatusCode.Redirect, onayYanit.StatusCode);
        }

        var guncelVetHtml = await veterinerIstemci.GetStringAsync("/Veteriner");
        Assert.Contains("Randevu onaylandı.", guncelVetHtml, StringComparison.Ordinal);
        Assert.Contains("Onaylandı", guncelVetHtml, StringComparison.Ordinal);
    }
}
