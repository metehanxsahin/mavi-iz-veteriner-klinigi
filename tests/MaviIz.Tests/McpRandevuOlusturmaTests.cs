using System.Net;
using System.Net.Http.Headers;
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

namespace MaviIz.Tests;

/// <summary>
/// P16 kapsamında <c>randevu_olustur</c> üçüncü MCP aracının resmi <see cref="McpClient"/> ile
/// çağrılmasını, başarılı cevapta dönen <c>randevuId</c> ile <c>Bekliyor</c> durumunun REST
/// (<c>GET /api/randevular/{id}</c>) ve MVC (<c>GET /Randevularim/Detay/{id}</c>) kayıtlarıyla
/// bire bir eşleşmesini, aynı veya örtüşen saatteki ikinci çağrının araç hatası döndürüp kayıt
/// sayısını artırmamasını ve sahiplik/girdi doğrulamalarını sınar.
/// </summary>
public class McpRandevuOlusturmaTests
{
    private const string TestAdminEposta = "test.admin@maviiz.local";
    private const string TestAdminParola = "kisa";
    private const string TestOrtakParola = "McpTest1";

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

    private sealed class YalitilmisMcpYazmaFabrikasi : WebApplicationFactory<Program>
    {
        public string SqliteDosyaYolu { get; } =
            Path.Combine(Path.GetTempPath(), $"maviiz_mcp_p16_{Guid.NewGuid():N}.db");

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

    private sealed record P16TestVerisi(
        int MuayeneId,
        int Hekim1Id,
        int Uye1CakilId,
        int Uye2KopukId);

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

    private static async Task<P16TestVerisi> OrtamKurAsync(
        IServiceProvider kokServisler,
        string uye1Eposta,
        string uye2Eposta,
        string hekim1Eposta)
    {
        await using var kapsam = kokServisler.CreateAsyncScope();
        var db = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var userManager = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();

        var uye1 = await userManager.FindByEmailAsync(uye1Eposta);
        var uye2 = await userManager.FindByEmailAsync(uye2Eposta);
        Assert.NotNull(uye1);
        Assert.NotNull(uye2);

        var hekimKullanici = new UygulamaKullanicisi
        {
            UserName = hekim1Eposta,
            Email = hekim1Eposta,
            AdSoyad = "Dr. Elif Demir",
            EmailConfirmed = true
        };
        var hekimSonucu = await userManager.CreateAsync(hekimKullanici, TestOrtakParola);
        Assert.True(hekimSonucu.Succeeded);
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

        var cakil = new EvcilHayvan
        {
            SahipId = uye1!.Id,
            Ad = "Çakıl",
            Tur = "Kedi",
            Irk = "Tekir",
            DogumTarihi = new DateOnly(2023, 5, 14),
            KiloKg = 4.5m
        };
        var pamuk = new EvcilHayvan
        {
            SahipId = uye2!.Id,
            Ad = "Pamuk",
            Tur = "Köpek",
            Irk = "Golden",
            DogumTarihi = new DateOnly(2022, 8, 20),
            KiloKg = 14.2m
        };

        db.AddRange(
            klinik,
            sabah,
            ogledenSonra,
            muayene,
            hekim,
            yetki,
            musaitlik,
            cakil,
            pamuk,
            new AsiKaydi
            {
                EvcilHayvan = cakil,
                Veteriner = hekim,
                AsiAdi = "Kuduz Aşısı",
                UygulamaTarihi = new DateOnly(2026, 12, 1),
                SonrakiDozTarihi = new DateOnly(2026, 12, 20),
                Notlar = "Çakıl yıllık rapel"
            });
        await db.SaveChangesAsync();

        return new P16TestVerisi(muayene.Id, hekim.Id, cakil.Id, pamuk.Id);
    }

    [Fact]
    public async Task McpIstemcisi_UcAraciListeler_UygunSaattenRandevuOlusturur_MvcVeRestIleEslesir_VeOrtusenIkinciIstekHataVerir()
    {
        await using var fabrika = new YalitilmisMcpYazmaFabrikasi();
        using var uye1OturumIstemcisi = YonetimliIstemciOlustur(fabrika);
        using var uye2OturumIstemcisi = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1OturumIstemcisi, "Ayşe Kaya", "ayse.p16@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2OturumIstemcisi, "Can Yılmaz", "can.p16@maviiz.local");

        var veri = await OrtamKurAsync(
            fabrika.Services,
            "ayse.p16@maviiz.local",
            "can.p16@maviiz.local",
            "elif.p16@maviiz.local");

        var uye1Token = await KisaOmurluBearerBelirteciAlAsync(uye1OturumIstemcisi);
        await using var mcpIstemci = await YetkiliMcpIstemcisiOlusturAsync(fabrika, uye1Token);

        // 1) Üç MCP aracı da Türkçe açıklamalarıyla listelenmelidir.
        var araclar = await mcpIstemci.ListToolsAsync();
        Assert.Equal(3, araclar.Count);
        Assert.Contains(araclar, a => a.Name == "uygun_saatler" && !string.IsNullOrWhiteSpace(a.Description));
        Assert.Contains(araclar, a => a.Name == "asi_takvimi" && !string.IsNullOrWhiteSpace(a.Description));
        Assert.Contains(araclar, a => a.Name == "randevu_olustur" && !string.IsNullOrWhiteSpace(a.Description));

        // 2) uygun_saatler çağrısından gerçek açık bir saat (ör. 10:30) seçilir.
        var saatSonucu = await mcpIstemci.CallToolAsync(
            "uygun_saatler",
            new Dictionary<string, object?>
            {
                ["hizmetId"] = veri.MuayeneId,
                ["tarih"] = PazartesiTarihi.ToString("yyyy-MM-dd")
            });
        Assert.NotEqual(true, saatSonucu.IsError);

        string secilenBaslangicIso;
        int secilenHekimId;
        using (var saatJson = JsonDocument.Parse(IlkMetinIceriginiAl(saatSonucu)))
        {
            var hekimJson = saatJson.RootElement.GetProperty("uygunHekimler")[0];
            secilenHekimId = hekimJson.GetProperty("hekimId").GetInt32();
            var slotJson = hekimJson.GetProperty("uygunSaatler")
                .EnumerateArray()
                .First(s => s.GetProperty("baslangic").GetString() == "10:30");
            secilenBaslangicIso = slotJson.GetProperty("baslangicIso").GetString()!;
        }

        // 3) asi_takvimi çağrısı Çakıl için çalışır ve hayvanId doğrulanır.
        var asiSonucu = await mcpIstemci.CallToolAsync(
            "asi_takvimi",
            new Dictionary<string, object?> { ["hayvanAdi"] = "Çakıl" });
        Assert.NotEqual(true, asiSonucu.IsError);
        using (var asiJson = JsonDocument.Parse(IlkMetinIceriginiAl(asiSonucu)))
        {
            Assert.Equal(veri.Uye1CakilId, asiJson.RootElement.GetProperty("hayvanId").GetInt32());
        }

        // 4) randevu_olustur üçüncü aracı Çakıl için yeni Bekliyor randevusu oluşturur.
        var yazmaSonucu = await mcpIstemci.CallToolAsync(
            "randevu_olustur",
            new Dictionary<string, object?>
            {
                ["hayvanId"] = veri.Uye1CakilId,
                ["hizmetId"] = veri.MuayeneId,
                ["hekimId"] = secilenHekimId,
                ["baslangic"] = secilenBaslangicIso
            });
        Assert.NotEqual(true, yazmaSonucu.IsError);

        int olusanRandevuId;
        using (var yazmaJson = JsonDocument.Parse(IlkMetinIceriginiAl(yazmaSonucu)))
        {
            var kok = yazmaJson.RootElement;
            olusanRandevuId = kok.GetProperty("randevuId").GetInt32();
            Assert.True(olusanRandevuId > 0);
            Assert.Equal("Bekliyor", kok.GetProperty("durum").GetString());
            Assert.Equal("Çakıl", kok.GetProperty("hayvanAdi").GetString());
            Assert.Equal("10:30–11:00", kok.GetProperty("saatAraligi").GetString());
            Assert.Equal(30, kok.GetProperty("sureDakika").GetInt32());
            Assert.Equal(60_000, kok.GetProperty("ucretKurus").GetInt64());
        }

        // 5) Oluşan randevuId REST API detayı (GET /api/randevular/{id}) ile bire bir eşleşir.
        using (var restIstemci = CerezsizIstemciOlustur(fabrika))
        {
            restIstemci.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", uye1Token);
            using var restYanit = await restIstemci.GetAsync($"/api/randevular/{olusanRandevuId}");
            Assert.Equal(HttpStatusCode.OK, restYanit.StatusCode);

            using var restJson = JsonDocument.Parse(await restYanit.Content.ReadAsStringAsync());
            Assert.Equal(olusanRandevuId, restJson.RootElement.GetProperty("id").GetInt32());
            Assert.Equal("Çakıl", restJson.RootElement.GetProperty("hayvanAdi").GetString());
            Assert.Equal("Bekliyor", restJson.RootElement.GetProperty("durum").GetString());
            Assert.Equal("10:30–11:00", restJson.RootElement.GetProperty("saatAraligi").GetString());
        }

        // 6) Aynı randevuId MVC detay ekranında (GET /Randevularim/Detay/{id}) görünür.
        using (var mvcYanit = await uye1OturumIstemcisi.GetAsync($"/Randevularim/Detay/{olusanRandevuId}"))
        {
            Assert.Equal(HttpStatusCode.OK, mvcYanit.StatusCode);
            var mvcHtml = await mvcYanit.Content.ReadAsStringAsync();
            Assert.Contains("Çakıl", mvcHtml, StringComparison.Ordinal);
            Assert.Contains("Genel Muayene", mvcHtml, StringComparison.Ordinal);
            Assert.Contains("Bekliyor", mvcHtml, StringComparison.Ordinal);
            Assert.Contains("10:30", mvcHtml, StringComparison.Ordinal);
        }

        // 7) Aynı saate ve örtüşen saate (10:45) yapılan ikinci yazmalar araç hatası verir; kayıt sayısı 1 kalır.
        var ayniSaatTekrar = await mcpIstemci.CallToolAsync(
            "randevu_olustur",
            new Dictionary<string, object?>
            {
                ["hayvanId"] = veri.Uye1CakilId,
                ["hizmetId"] = veri.MuayeneId,
                ["hekimId"] = secilenHekimId,
                ["baslangic"] = secilenBaslangicIso
            });
        Assert.True(ayniSaatTekrar.IsError);
        var ayniTekrarMetni = IlkMetinIceriginiAl(ayniSaatTekrar);
        using (var errJson1 = JsonDocument.Parse(ayniTekrarMetni))
        {
            Assert.Equal("Cakisma", errJson1.RootElement.GetProperty("neden").GetString());
            Assert.False(string.IsNullOrWhiteSpace(errJson1.RootElement.GetProperty("hata").GetString()));
        }

        var ortusenTekrar = await mcpIstemci.CallToolAsync(
            "randevu_olustur",
            new Dictionary<string, object?>
            {
                ["hayvanId"] = veri.Uye1CakilId,
                ["hizmetId"] = veri.MuayeneId,
                ["hekimId"] = secilenHekimId,
                ["baslangic"] = "2026-12-07T10:45:00+03:00"
            });
        Assert.True(ortusenTekrar.IsError);
        using (var errJson2 = JsonDocument.Parse(IlkMetinIceriginiAl(ortusenTekrar)))
        {
            Assert.Equal("Cakisma", errJson2.RootElement.GetProperty("neden").GetString());
        }

        await using var dbKapsam = fabrika.Services.CreateAsyncScope();
        var db = dbKapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var toplamRandevu = await db.Randevular.CountAsync();
        Assert.Equal(1, toplamRandevu);
    }

    [Fact]
    public async Task McpRandevuOlustur_BaskaUyeninHayvaniVeGecersizBaslangicta_AracHatasiDonerVeKayitOlusmaz()
    {
        await using var fabrika = new YalitilmisMcpYazmaFabrikasi();
        using var uye1OturumIstemcisi = YonetimliIstemciOlustur(fabrika);
        using var uye2OturumIstemcisi = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1OturumIstemcisi, "Ayşe Kaya", "ayse2.p16@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2OturumIstemcisi, "Can Yılmaz", "can2.p16@maviiz.local");

        var veri = await OrtamKurAsync(
            fabrika.Services,
            "ayse2.p16@maviiz.local",
            "can2.p16@maviiz.local",
            "elif2.p16@maviiz.local");

        var uye1Token = await KisaOmurluBearerBelirteciAlAsync(uye1OturumIstemcisi);
        await using var mcpIstemci = await YetkiliMcpIstemcisiOlusturAsync(fabrika, uye1Token);

        // Başka üyenin hayvan kimliği ile randevu oluşturulamaz.
        var yabanciHayvanSonucu = await mcpIstemci.CallToolAsync(
            "randevu_olustur",
            new Dictionary<string, object?>
            {
                ["hayvanId"] = veri.Uye2KopukId,
                ["hizmetId"] = veri.MuayeneId,
                ["hekimId"] = veri.Hekim1Id,
                ["baslangic"] = "2026-12-07T10:30:00+03:00"
            });
        Assert.True(yabanciHayvanSonucu.IsError);
        using (var jYabanci = JsonDocument.Parse(IlkMetinIceriginiAl(yabanciHayvanSonucu)))
        {
            Assert.Equal("Bulunamadi", jYabanci.RootElement.GetProperty("neden").GetString());
        }

        // Saat dilimi içermeyen başlangıç zamanı reddedilir.
        var dilimsizSonuc = await mcpIstemci.CallToolAsync(
            "randevu_olustur",
            new Dictionary<string, object?>
            {
                ["hayvanId"] = veri.Uye1CakilId,
                ["hizmetId"] = veri.MuayeneId,
                ["hekimId"] = veri.Hekim1Id,
                ["baslangic"] = "2026-12-07T10:30:00"
            });
        Assert.True(dilimsizSonuc.IsError);
        using (var jDilimsiz = JsonDocument.Parse(IlkMetinIceriginiAl(dilimsizSonuc)))
        {
            Assert.Equal("GecersizGirdi", jDilimsiz.RootElement.GetProperty("neden").GetString());
        }

        await using var dbKapsam = fabrika.Services.CreateAsyncScope();
        var db = dbKapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(0, await db.Randevular.CountAsync());
    }
}
