using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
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
/// P15 kapsamında Streamable HTTP <c>/mcp</c> uç noktasının bearer + Üye rolü korumasını,
/// <c>uygun_saatler</c> ve <c>asi_takvimi</c> okuma araçlarının resmi <see cref="McpClient"/>
/// üzerinden çağrılmasını, çoklu üyede aynı adlı hayvan izolasyonunu ve aynı üyede birden
/// fazla aynı adlı hayvan olduğunda kimlik seçimi istemesini doğrular.
/// </summary>
public class McpOkumaAraclariTests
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

    private sealed class YalitilmisMcpFabrikasi : WebApplicationFactory<Program>
    {
        public string SqliteDosyaYolu { get; } =
            Path.Combine(Path.GetTempPath(), $"maviiz_mcp_test_{Guid.NewGuid():N}.db");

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

    private sealed record McpTestVerisi(
        int MuayeneId,
        int Hekim1Id,
        int Hekim2Id,
        int Uye1Cakil1Id,
        int Uye1Cakil2Id,
        int Uye2CakilId);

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

    private static async Task<McpTestVerisi> OrtamKurAsync(
        IServiceProvider hizmetSaglayici,
        string uye1Eposta,
        string uye2Eposta,
        string hekim1Eposta,
        string hekim2Eposta,
        bool uye1IkinciCakilEkle = false)
    {
        await using var kapsam = hizmetSaglayici.CreateAsyncScope();
        var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var kullaniciYoneticisi = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();
        var saatServisi = kapsam.ServiceProvider.GetRequiredService<IKlinikSaatServisi>();

        var uye1 = (await kullaniciYoneticisi.FindByEmailAsync(uye1Eposta))!;
        var uye2 = (await kullaniciYoneticisi.FindByEmailAsync(uye2Eposta))!;

        var hekimHesap1 = new UygulamaKullanicisi { UserName = hekim1Eposta, Email = hekim1Eposta, AdSoyad = "Dr. Elif Demir" };
        var hekimHesap2 = new UygulamaKullanicisi { UserName = hekim2Eposta, Email = hekim2Eposta, AdSoyad = "Dr. Mert Yılmaz" };
        Assert.True((await kullaniciYoneticisi.CreateAsync(hekimHesap1, TestOrtakParola)).Succeeded);
        Assert.True((await kullaniciYoneticisi.CreateAsync(hekimHesap2, TestOrtakParola)).Succeeded);
        await kullaniciYoneticisi.AddToRoleAsync(hekimHesap1, Roller.Veteriner);
        await kullaniciYoneticisi.AddToRoleAsync(hekimHesap2, Roller.Veteriner);

        var klinik = new Klinik { Ad = "Mavi İz Veteriner Kliniği", SaatDilimi = "Europe/Istanbul" };
        var sabah = new KlinikCalismaAraligi
        {
            Klinik = klinik,
            Gun = PazartesiTarihi.DayOfWeek,
            BaslangicSaati = new TimeOnly(9, 0),
            BitisSaati = new TimeOnly(12, 0)
        };
        var ogledenSonra = new KlinikCalismaAraligi
        {
            Klinik = klinik,
            Gun = PazartesiTarihi.DayOfWeek,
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

        // Hekim 1 Genel Muayene verir (müsaitlik var); Hekim 2 yalnız Aşı Uygulaması verir.
        var hekim1 = new Veteriner
        {
            Klinik = klinik,
            KullaniciId = hekimHesap1.Id,
            AdSoyad = "Dr. Elif Demir",
            Unvan = "Uzman Veteriner Hekim"
        };
        var hekim2 = new Veteriner
        {
            Klinik = klinik,
            KullaniciId = hekimHesap2.Id,
            AdSoyad = "Dr. Mert Yılmaz"
        };

        var yetki1 = new VeterinerHizmet { Veteriner = hekim1, Hizmet = muayene };
        var yetki2 = new VeterinerHizmet { Veteriner = hekim2, Hizmet = asi };
        var musaitlik1 = new VeterinerMusaitlik
        {
            Veteriner = hekim1,
            Gun = PazartesiTarihi.DayOfWeek,
            BaslangicSaati = new TimeOnly(9, 0),
            BitisSaati = new TimeOnly(17, 0)
        };
        var musaitlik2 = new VeterinerMusaitlik
        {
            Veteriner = hekim2,
            Gun = PazartesiTarihi.DayOfWeek,
            BaslangicSaati = new TimeOnly(9, 0),
            BitisSaati = new TimeOnly(17, 0)
        };

        var uye1Cakil1 = new EvcilHayvan
        {
            SahipId = uye1.Id,
            Ad = "Çakıl",
            Tur = "Kedi",
            Irk = "Tekir",
            DogumTarihi = new DateOnly(2023, 5, 14),
            KiloKg = 4.5m
        };
        var uye1Zeytin = new EvcilHayvan
        {
            SahipId = uye1.Id,
            Ad = "Zeytin",
            Tur = "Köpek",
            Irk = "Golden Retriever",
            DogumTarihi = new DateOnly(2022, 3, 20),
            KiloKg = 24.0m
        };
        var uye2Cakil = new EvcilHayvan
        {
            SahipId = uye2.Id,
            Ad = "Çakıl",
            Tur = "Kedi",
            Irk = "British Shorthair",
            DogumTarihi = new DateOnly(2024, 1, 12),
            KiloKg = 3.9m
        };

        // 10:00–10:30 arası Onaylandi randevu -> uygun_saatler çıktısında 10:15 dolu, 10:30 açık olur.
        var baslangic10 = saatServisi.YereldenUtcYeCevir(PazartesiTarihi, new TimeOnly(10, 0));
        var doluRandevu = new Randevu
        {
            EvcilHayvan = uye2Cakil,
            Hizmet = muayene,
            Veteriner = hekim1,
            BaslangicUtc = baslangic10,
            BitisUtc = baslangic10.AddMinutes(30),
            Durum = RandevuDurumu.Onaylandi,
            GecerliSureDakika = 30,
            GecerliUcretKurus = 60_000,
            OlusturmaTarihiUtc = saatServisi.SimdiUtc
        };

        var uye1Asi = new AsiKaydi
        {
            EvcilHayvan = uye1Cakil1,
            Veteriner = hekim1,
            AsiAdi = "Kuduz Aşısı",
            UygulamaTarihi = PazartesiTarihi.AddMonths(-1),
            SonrakiDozTarihi = PazartesiTarihi.AddDays(5),
            Notlar = "Üye 1 Çakıl aşısı"
        };
        var uye2Asi = new AsiKaydi
        {
            EvcilHayvan = uye2Cakil,
            Veteriner = hekim1,
            AsiAdi = "Karma Aşı",
            UygulamaTarihi = PazartesiTarihi.AddMonths(-2),
            SonrakiDozTarihi = PazartesiTarihi.AddDays(12),
            Notlar = "Üye 2 Çakıl aşısı"
        };

        baglam.AddRange(
            klinik,
            sabah,
            ogledenSonra,
            muayene,
            asi,
            hekim1,
            hekim2,
            yetki1,
            yetki2,
            musaitlik1,
            musaitlik2,
            uye1Cakil1,
            uye1Zeytin,
            uye2Cakil,
            doluRandevu,
            uye1Asi,
            uye2Asi);

        EvcilHayvan? uye1Cakil2 = null;
        if (uye1IkinciCakilEkle)
        {
            uye1Cakil2 = new EvcilHayvan
            {
                SahipId = uye1.Id,
                Ad = "Çakıl",
                Tur = "Kedi",
                Irk = "Sarman",
                DogumTarihi = new DateOnly(2025, 2, 10),
                KiloKg = 2.8m
            };
            var ikinciCakilAsi = new AsiKaydi
            {
                EvcilHayvan = uye1Cakil2,
                Veteriner = hekim1,
                AsiAdi = "Lösemi Aşısı",
                UygulamaTarihi = PazartesiTarihi.AddDays(-20),
                SonrakiDozTarihi = PazartesiTarihi.AddDays(1),
                Notlar = "İkinci Çakıl aşısı"
            };
            baglam.AddRange(uye1Cakil2, ikinciCakilAsi);
        }

        await baglam.SaveChangesAsync();

        return new McpTestVerisi(
            muayene.Id,
            hekim1.Id,
            hekim2.Id,
            uye1Cakil1.Id,
            uye1Cakil2?.Id ?? 0,
            uye2Cakil.Id);
    }

    [Fact]
    public async Task BelirtecsizCerezliVeYetkisizRolMcpBaglantilari_401Ve403IleReddedilir()
    {
        await using var fabrika = new YalitilmisMcpFabrikasi();
        using var anonimIstemci = CerezsizIstemciOlustur(fabrika);
        using var uyeCerezIstemcisi = YonetimliIstemciOlustur(fabrika);
        using var adminCerezIstemcisi = YonetimliIstemciOlustur(fabrika);
        using var hekimCerezIstemcisi = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uyeCerezIstemcisi, "Ayşe Kaya", "ayse@maviiz.local");
        await UyeKaydetVeOturumAcAsync(hekimCerezIstemcisi, "Can Yılmaz", "can@maviiz.local");
        await OrtamKurAsync(
            fabrika.Services,
            "ayse@maviiz.local",
            "can@maviiz.local",
            "elif@maviiz.local",
            "mert@maviiz.local");

        await GirisYapAsync(adminCerezIstemcisi, TestAdminEposta, TestAdminParola);
        using var hekimBearerKaynakIstemci = YonetimliIstemciOlustur(fabrika);
        await GirisYapAsync(hekimBearerKaynakIstemci, "elif@maviiz.local", TestOrtakParola);

        const string mcpGovde = """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""";
        using var anonimIcerik = new StringContent(mcpGovde, Encoding.UTF8, "application/json");
        using (var anonimYanit = await anonimIstemci.PostAsync("/mcp", anonimIcerik))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonimYanit.StatusCode);
        }

        // Yalnız tarayıcı çereziyle (bearer olmadan) /mcp 401 döndürmelidir.
        using var cerezIcerik = new StringContent(mcpGovde, Encoding.UTF8, "application/json");
        using (var cerezYanit = await uyeCerezIstemcisi.PostAsync("/mcp", cerezIcerik))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, cerezYanit.StatusCode);
        }

        // Admin bearer belirteciyle /mcp -> 403 Forbidden (yalnız Üye rolü erişebilir)
        var adminToken = await KisaOmurluBearerBelirteciAlAsync(adminCerezIstemcisi);
        using (var adminBearerIstemcisi = CerezsizIstemciOlustur(fabrika))
        {
            adminBearerIstemcisi.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            using var adminIcerik = new StringContent(mcpGovde, Encoding.UTF8, "application/json");
            using var adminYanit = await adminBearerIstemcisi.PostAsync("/mcp", adminIcerik);
            Assert.Equal(HttpStatusCode.Forbidden, adminYanit.StatusCode);
        }

        // Veteriner bearer belirteciyle /mcp -> 403 Forbidden
        var hekimToken = await KisaOmurluBearerBelirteciAlAsync(hekimBearerKaynakIstemci);
        using (var hekimBearerIstemcisi = CerezsizIstemciOlustur(fabrika))
        {
            hekimBearerIstemcisi.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", hekimToken);
            using var hekimIcerik = new StringContent(mcpGovde, Encoding.UTF8, "application/json");
            using var hekimYanit = await hekimBearerIstemcisi.PostAsync("/mcp", hekimIcerik);
            Assert.Equal(HttpStatusCode.Forbidden, hekimYanit.StatusCode);
        }
    }

    [Fact]
    public async Task YetkiliUye_McpIstemcisiIleIkiOkumaAraciniListeler_VeUygunSaatlerHastaVerisiSizdirmaz()
    {
        await using var fabrika = new YalitilmisMcpFabrikasi();
        using var uye1OturumIstemcisi = YonetimliIstemciOlustur(fabrika);
        using var uye2OturumIstemcisi = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1OturumIstemcisi, "Ayşe Kaya", "ayse@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2OturumIstemcisi, "Can Yılmaz", "can@maviiz.local");

        var veri = await OrtamKurAsync(
            fabrika.Services,
            "ayse@maviiz.local",
            "can@maviiz.local",
            "elif@maviiz.local",
            "mert@maviiz.local");

        var uye1Token = await KisaOmurluBearerBelirteciAlAsync(uye1OturumIstemcisi);
        await using var mcpIstemci = await YetkiliMcpIstemcisiOlusturAsync(fabrika, uye1Token);

        var araclar = await mcpIstemci.ListToolsAsync();
        Assert.Equal(3, araclar.Count);
        Assert.Contains(araclar, a => a.Name == "uygun_saatler" && !string.IsNullOrWhiteSpace(a.Description));
        Assert.Contains(araclar, a => a.Name == "asi_takvimi" && !string.IsNullOrWhiteSpace(a.Description));
        Assert.Contains(araclar, a => a.Name == "randevu_olustur" && !string.IsNullOrWhiteSpace(a.Description));

        var saatSonucu = await mcpIstemci.CallToolAsync(
            "uygun_saatler",
            new Dictionary<string, object?>
            {
                ["hizmetId"] = veri.MuayeneId,
                ["tarih"] = "2026-12-07"
            });

        Assert.NotEqual(true, saatSonucu.IsError);
        var metin = IlkMetinIceriginiAl(saatSonucu);

        // Kişisel hasta/sahip veya diğer üye randevusu bilgisi kesinlikle sızmamalı.
        Assert.DoesNotContain("Çakıl", metin, StringComparison.Ordinal);
        Assert.DoesNotContain("Zeytin", metin, StringComparison.Ordinal);
        Assert.DoesNotContain("Ayşe", metin, StringComparison.Ordinal);
        Assert.DoesNotContain("Can", metin, StringComparison.Ordinal);

        using var json = JsonDocument.Parse(metin);
        var kok = json.RootElement;
        Assert.True(kok.GetProperty("bosSaatVarMi").GetBoolean());

        var hekimler = kok.GetProperty("uygunHekimler").EnumerateArray().ToList();
        var tekHekim = Assert.Single(hekimler); // Mert Genel Muayene vermiyor -> hariç.
        Assert.Equal(veri.Hekim1Id, tekHekim.GetProperty("hekimId").GetInt32());

        var saatler = tekHekim.GetProperty("uygunSaatler")
            .EnumerateArray()
            .Select(s => s.GetProperty("baslangic").GetString())
            .ToHashSet();

        // 10:00-10:30 dolu randevu yüzünden 10:15 yok, 10:30 açık; öğle arası 12:00 ve taşan 16:45 yok.
        Assert.DoesNotContain("10:15", saatler);
        Assert.Contains("10:30", saatler);
        Assert.DoesNotContain("12:00", saatler);
        Assert.DoesNotContain("16:45", saatler);
    }

    [Fact]
    public async Task IkiAyriUyedeCakilVarken_McpAsiTakvimiHerUyeyeYalnizKendiCakiliniGetirir()
    {
        await using var fabrika = new YalitilmisMcpFabrikasi();
        using var uye1OturumIstemcisi = YonetimliIstemciOlustur(fabrika);
        using var uye2OturumIstemcisi = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1OturumIstemcisi, "Ayşe Kaya", "ayse@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2OturumIstemcisi, "Can Yılmaz", "can@maviiz.local");

        var veri = await OrtamKurAsync(
            fabrika.Services,
            "ayse@maviiz.local",
            "can@maviiz.local",
            "elif@maviiz.local",
            "mert@maviiz.local");

        var uye1Token = await KisaOmurluBearerBelirteciAlAsync(uye1OturumIstemcisi);
        var uye2Token = await KisaOmurluBearerBelirteciAlAsync(uye2OturumIstemcisi);

        await using var mcpUye1 = await YetkiliMcpIstemcisiOlusturAsync(fabrika, uye1Token);
        await using var mcpUye2 = await YetkiliMcpIstemcisiOlusturAsync(fabrika, uye2Token);

        var sonuc1 = await mcpUye1.CallToolAsync(
            "asi_takvimi",
            new Dictionary<string, object?> { ["hayvanAdi"] = "Çakıl" });
        Assert.NotEqual(true, sonuc1.IsError);
        var metin1 = IlkMetinIceriginiAl(sonuc1);

        using (var j1 = JsonDocument.Parse(metin1))
        {
            Assert.False(j1.RootElement.GetProperty("secimGerekli").GetBoolean());
            Assert.Equal(veri.Uye1Cakil1Id, j1.RootElement.GetProperty("hayvanId").GetInt32());
        }
        Assert.Contains("Kuduz Aşısı", metin1, StringComparison.Ordinal);
        Assert.DoesNotContain("Karma Aşı", metin1, StringComparison.Ordinal);

        var sonuc2 = await mcpUye2.CallToolAsync(
            "asi_takvimi",
            new Dictionary<string, object?> { ["hayvanAdi"] = "Çakıl" });
        Assert.NotEqual(true, sonuc2.IsError);
        var metin2 = IlkMetinIceriginiAl(sonuc2);

        using (var j2 = JsonDocument.Parse(metin2))
        {
            Assert.False(j2.RootElement.GetProperty("secimGerekli").GetBoolean());
            Assert.Equal(veri.Uye2CakilId, j2.RootElement.GetProperty("hayvanId").GetInt32());
        }
        Assert.Contains("Karma Aşı", metin2, StringComparison.Ordinal);
        Assert.DoesNotContain("Kuduz Aşısı", metin2, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AyniUyedeIkiCakilVarsa_YalnizOuyedenSecimIster_VeHayvanIdIleDogruTakvimiDoner()
    {
        await using var fabrika = new YalitilmisMcpFabrikasi();
        using var uye1OturumIstemcisi = YonetimliIstemciOlustur(fabrika);
        using var uye2OturumIstemcisi = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1OturumIstemcisi, "Ayşe Kaya", "ayse@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2OturumIstemcisi, "Can Yılmaz", "can@maviiz.local");

        var veri = await OrtamKurAsync(
            fabrika.Services,
            "ayse@maviiz.local",
            "can@maviiz.local",
            "elif@maviiz.local",
            "mert@maviiz.local",
            uye1IkinciCakilEkle: true);

        var uye1Token = await KisaOmurluBearerBelirteciAlAsync(uye1OturumIstemcisi);
        await using var mcpUye1 = await YetkiliMcpIstemcisiOlusturAsync(fabrika, uye1Token);

        // 1) Ad belirsizliğinde yalnız Üye 1'in iki Çakıl'ı aday gösterilir; Üye 2'nin British Shorthair'i görünmez.
        var adaySonucu = await mcpUye1.CallToolAsync(
            "asi_takvimi",
            new Dictionary<string, object?> { ["hayvanAdi"] = "Çakıl" });
        Assert.NotEqual(true, adaySonucu.IsError);
        var adayMetni = IlkMetinIceriginiAl(adaySonucu);
        Assert.DoesNotContain("British Shorthair", adayMetni, StringComparison.Ordinal);

        using (var jAday = JsonDocument.Parse(adayMetni))
        {
            Assert.True(jAday.RootElement.GetProperty("secimGerekli").GetBoolean());
            var adaylar = jAday.RootElement.GetProperty("adaylar").EnumerateArray().ToList();
            Assert.Equal(2, adaylar.Count);
            var adayIdleri = adaylar.Select(a => a.GetProperty("hayvanId").GetInt32()).ToHashSet();
            Assert.Contains(veri.Uye1Cakil1Id, adayIdleri);
            Assert.Contains(veri.Uye1Cakil2Id, adayIdleri);
            Assert.DoesNotContain(veri.Uye2CakilId, adayIdleri);
        }

        // 2) Seçilen hayvanId ile çağrıda ikinci Çakıl'ın takvimi döner.
        var seciliSonuc = await mcpUye1.CallToolAsync(
            "asi_takvimi",
            new Dictionary<string, object?>
            {
                ["hayvanAdi"] = "Çakıl",
                ["hayvanId"] = veri.Uye1Cakil2Id
            });
        Assert.NotEqual(true, seciliSonuc.IsError);
        var seciliMetin = IlkMetinIceriginiAl(seciliSonuc);
        Assert.Contains("Lösemi Aşısı", seciliMetin, StringComparison.Ordinal);
        Assert.DoesNotContain("Kuduz Aşısı", seciliMetin, StringComparison.Ordinal);

        // 3) Başka üyenin hayvanId'si verilirse araç hata (IsError = true) döndürür.
        var yabanciSonuc = await mcpUye1.CallToolAsync(
            "asi_takvimi",
            new Dictionary<string, object?> { ["hayvanId"] = veri.Uye2CakilId });
        Assert.True(yabanciSonuc.IsError);
    }
}
