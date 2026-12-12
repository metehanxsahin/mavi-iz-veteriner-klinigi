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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

namespace MaviIz.Tests;

/// <summary>
/// P14 kapsamında kısa ömürlü Identity bearer belirteci üretimini,
/// <c>POST /api/randevular</c> (<c>201</c>/<c>Location</c>/<c>409</c>/<c>400</c>/<c>401</c>/<c>403</c>/<c>404</c>)
/// ve <c>GET /api/randevular/{id}</c> yetkili detay uçlarını HTTP düzeyinde doğrular.
/// </summary>
public class RandevuApiVeBelirtecTests
{
    private const string TestAdminEposta = "test.admin@maviiz.local";
    private const string TestAdminParola = "kisa";
    private const string TestOrtakParola = "ApiBearer1";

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

    private sealed class YalitilmisBearerApiFabrikasi : WebApplicationFactory<Program>
    {
        public string SqliteDosyaYolu { get; } =
            Path.Combine(Path.GetTempPath(), $"maviiz_bearer_api_test_{Guid.NewGuid():N}.db");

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
                            // Windows üzerinde eşzamanlı test kapanışında dosya tutucusu kısa süre açık kalabilir.
                        }
                    }
                }
            }
        }
    }

    private sealed record P14TestVerisi(
        int CakilId,
        int BaskaUyeHayvanId,
        int MuayeneId,
        int Hekim1Id,
        int Hekim2Id);

    private static HttpClient YonetimliIstemciOlustur(WebApplicationFactory<Program> fabrika) =>
        fabrika.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

    private static HttpClient CerezsizApiIstemcisiOlustur(WebApplicationFactory<Program> fabrika) =>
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

    private static async Task<P14TestVerisi> OrtamKurAsync(
        IServiceProvider hizmetSaglayici,
        string uye1Eposta,
        string uye2Eposta,
        string hekim1Eposta,
        string hekim2Eposta)
    {
        await using var kapsam = hizmetSaglayici.CreateAsyncScope();
        var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var kullaniciYoneticisi = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();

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

        var cakil = new EvcilHayvan
        {
            SahipId = uye1.Id,
            Ad = "Çakıl",
            Tur = "Kedi",
            Irk = "Tekir",
            DogumTarihi = new DateOnly(2023, 5, 14),
            KiloKg = 4.5m
        };
        var baskaHayvan = new EvcilHayvan
        {
            SahipId = uye2.Id,
            Ad = "Zeytin",
            Tur = "Köpek",
            Irk = "Golden Retriever",
            DogumTarihi = new DateOnly(2022, 3, 20),
            KiloKg = 24.0m
        };

        baglam.AddRange(
            klinik,
            sabah,
            ogledenSonra,
            muayene,
            hekim1,
            hekim2,
            yetki1,
            musaitlik1,
            musaitlik2,
            cakil,
            baskaHayvan);
        await baglam.SaveChangesAsync();

        return new P14TestVerisi(cakil.Id, baskaHayvan.Id, muayene.Id, hekim1.Id, hekim2.Id);
    }

    [Fact]
    public async Task GirisYapanKullanici_CsrfKorumaliPostIle_KisaOmurluBearerBelirteciAlir_YetkisizVeCsrfSizIsteklerReddedilir()
    {
        await using var fabrika = new YalitilmisBearerApiFabrikasi();
        using var anonimIstemci = YonetimliIstemciOlustur(fabrika);
        using var uyeIstemcisi = YonetimliIstemciOlustur(fabrika);

        // Anonim istemci giriş sayfasına yönlendirilir.
        using (var anonimYanit = await anonimIstemci.PostAsync(
                   "/Hesap/ErisimBelirteciOlustur",
                   new FormUrlEncodedContent([])))
        {
            Assert.Equal(HttpStatusCode.Redirect, anonimYanit.StatusCode);
            Assert.Contains("/Hesap/Giris", anonimYanit.Headers.Location?.ToString() ?? "");
        }

        await UyeKaydetVeOturumAcAsync(uyeIstemcisi, "Ayşe Kaya", "ayse@maviiz.local");

        // CSRF belirteci olmadan POST 400 BadRequest ile reddedilir.
        using (var csrfSizYanit = await uyeIstemcisi.PostAsync(
                   "/Hesap/ErisimBelirteciOlustur",
                   new FormUrlEncodedContent([])))
        {
            Assert.Equal(HttpStatusCode.BadRequest, csrfSizYanit.StatusCode);
        }

        // Geçerli çerez oturumu + CSRF belirteci ile 30 dakikalık (1800 sn) bearer belirteci üretilir.
        var csrf = await AntiforgeryTokenAlAsync(uyeIstemcisi, "/Hesap/ErisimBelirteci");
        using var basariliYanit = await uyeIstemcisi.PostAsync(
            "/Hesap/ErisimBelirteciOlustur",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = csrf
            }));

        Assert.Equal(HttpStatusCode.OK, basariliYanit.StatusCode);
        Assert.Contains("no-store", basariliYanit.Headers.CacheControl?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);

        using var json = JsonDocument.Parse(await basariliYanit.Content.ReadAsStringAsync());
        Assert.Equal("Bearer", json.RootElement.GetProperty("tokenType").GetString());
        Assert.Equal(1800, json.RootElement.GetProperty("expiresIn").GetInt64());
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("accessToken").GetString()));
    }

    [Fact]
    public async Task UyeBearerBelirteciyle_PostRandevu201VeLocationDoner_LocationGet200Verir_AyniSaateIkinciPost409Doner()
    {
        await using var fabrika = new YalitilmisBearerApiFabrikasi();
        using var uye1OturumIstemcisi = YonetimliIstemciOlustur(fabrika);
        using var uye2OturumIstemcisi = YonetimliIstemciOlustur(fabrika);
        using var bearerApiIstemcisi = CerezsizApiIstemcisiOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1OturumIstemcisi, "Ayşe Kaya", "ayse@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2OturumIstemcisi, "Can Yılmaz", "can@maviiz.local");

        var veri = await OrtamKurAsync(
            fabrika.Services,
            "ayse@maviiz.local",
            "can@maviiz.local",
            "elif@maviiz.local",
            "mert@maviiz.local");

        // Üye 1 oturumu üzerinden kısa ömürlü bearer belirteci al ve çerezsiz istemciye bağla.
        var uye1Belirteci = await KisaOmurluBearerBelirteciAlAsync(uye1OturumIstemcisi);
        bearerApiIstemcisi.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", uye1Belirteci);

        // Uygun saatler API'sinden 10:30 ISO 8601 başlangıç zamanını al.
        var uygunJson = await uye1OturumIstemcisi.GetStringAsync($"/api/uygun-saatler?hizmetId={veri.MuayeneId}&tarih=2026-12-07");
        using var uygunBelge = JsonDocument.Parse(uygunJson);
        var saat1030 = uygunBelge.RootElement
            .GetProperty("hekimler")[0]
            .GetProperty("uygunSaatler")
            .EnumerateArray()
            .First(s => s.GetProperty("baslangic").GetString() == "10:30")
            .GetProperty("baslangicIso")
            .GetString()!;

        // 1) İlk geçerli POST -> 201 Created + Location + Bekliyor kaydı (ücret/durum sunucuda hesaplanır)
        var istekGovdesi = new
        {
            hayvanId = veri.CakilId,
            hizmetId = veri.MuayeneId,
            hekimId = veri.Hekim1Id,
            baslangic = saat1030
        };

        using var olusturmaYaniti = await bearerApiIstemcisi.PostAsJsonAsync("/api/randevular", istekGovdesi);
        Assert.Equal(HttpStatusCode.Created, olusturmaYaniti.StatusCode);

        var location = olusturmaYaniti.Headers.Location?.ToString();
        Assert.False(string.IsNullOrWhiteSpace(location));
        Assert.Contains("/api/randevular/", location!, StringComparison.OrdinalIgnoreCase);

        var olusturmaGovdeMetni = await olusturmaYaniti.Content.ReadAsStringAsync();
        Assert.DoesNotContain("sahipId", olusturmaGovdeMetni, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("passwordHash", olusturmaGovdeMetni, StringComparison.OrdinalIgnoreCase);

        using var olusturulanBelge = JsonDocument.Parse(olusturmaGovdeMetni);
        var kayitId = olusturulanBelge.RootElement.GetProperty("id").GetInt32();
        Assert.True(kayitId > 0);
        Assert.Equal("Bekliyor", olusturulanBelge.RootElement.GetProperty("durum").GetString());
        Assert.Equal(60_000L, olusturulanBelge.RootElement.GetProperty("ucretKurus").GetInt64());
        Assert.Equal(30, olusturulanBelge.RootElement.GetProperty("sureDakika").GetInt32());
        Assert.Equal("Çakıl", olusturulanBelge.RootElement.GetProperty("hayvanAdi").GetString());

        // 2) Location adresindeki GET (hem bearer hem tarayıcı çerez oturumuyla) aynı kaydı 200 döndürmeli
        var konumYolu = new Uri(location!, UriKind.RelativeOrAbsolute).IsAbsoluteUri
            ? new Uri(location!).PathAndQuery
            : location!;

        using (var bearerDetayYaniti = await bearerApiIstemcisi.GetAsync(konumYolu))
        {
            Assert.Equal(HttpStatusCode.OK, bearerDetayYaniti.StatusCode);
            using var detayBelge = JsonDocument.Parse(await bearerDetayYaniti.Content.ReadAsStringAsync());
            Assert.Equal(kayitId, detayBelge.RootElement.GetProperty("id").GetInt32());
            Assert.Equal("Bekliyor", detayBelge.RootElement.GetProperty("durum").GetString());
            Assert.Equal("10:30–11:00", detayBelge.RootElement.GetProperty("saatAraligi").GetString());
        }

        using (var cerezDetayYaniti = await uye1OturumIstemcisi.GetAsync(konumYolu))
        {
            Assert.Equal(HttpStatusCode.OK, cerezDetayYaniti.StatusCode);
        }

        // 3) Aynı saate (ve örtüşen 10:45 saatine) ikinci POST -> 409 Conflict
        using (var ikinciAyniSaat = await bearerApiIstemcisi.PostAsJsonAsync("/api/randevular", istekGovdesi))
        {
            Assert.Equal(HttpStatusCode.Conflict, ikinciAyniSaat.StatusCode);
            var hataMetni = await ikinciAyniSaat.Content.ReadAsStringAsync();
            Assert.Contains("hata", hataMetni, StringComparison.Ordinal);
        }

        using (var ortusenSaat = await bearerApiIstemcisi.PostAsJsonAsync("/api/randevular", new
        {
            hayvanId = veri.CakilId,
            hizmetId = veri.MuayeneId,
            hekimId = veri.Hekim1Id,
            baslangic = "2026-12-07T10:45:00+03:00"
        }))
        {
            Assert.Equal(HttpStatusCode.Conflict, ortusenSaat.StatusCode);
        }
    }

    [Fact]
    public async Task RandevuDetayApi_SahipAtanmisVeterinerVeAdmin200Alir_BaskaUye404_BaskaVeteriner403_Anonim401Alir()
    {
        await using var fabrika = new YalitilmisBearerApiFabrikasi();
        using var anonimIstemci = CerezsizApiIstemcisiOlustur(fabrika);
        using var uye1Istemcisi = YonetimliIstemciOlustur(fabrika);
        using var uye2Istemcisi = YonetimliIstemciOlustur(fabrika);
        using var hekim1Istemcisi = YonetimliIstemciOlustur(fabrika);
        using var hekim2Istemcisi = YonetimliIstemciOlustur(fabrika);
        using var adminIstemcisi = YonetimliIstemciOlustur(fabrika);
        using var bearerIstemcisi = CerezsizApiIstemcisiOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1Istemcisi, "Ayşe Kaya", "ayse@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2Istemcisi, "Can Yılmaz", "can@maviiz.local");

        var veri = await OrtamKurAsync(
            fabrika.Services,
            "ayse@maviiz.local",
            "can@maviiz.local",
            "elif@maviiz.local",
            "mert@maviiz.local");

        await GirisYapAsync(hekim1Istemcisi, "elif@maviiz.local", TestOrtakParola);
        await GirisYapAsync(hekim2Istemcisi, "mert@maviiz.local", TestOrtakParola);
        await GirisYapAsync(adminIstemcisi, TestAdminEposta, TestAdminParola);

        var uye1Token = await KisaOmurluBearerBelirteciAlAsync(uye1Istemcisi);
        bearerIstemcisi.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", uye1Token);

        using var olusturma = await bearerIstemcisi.PostAsJsonAsync("/api/randevular", new
        {
            hayvanId = veri.CakilId,
            hizmetId = veri.MuayeneId,
            hekimId = veri.Hekim1Id,
            baslangic = "2026-12-07T09:00:00+03:00"
        });
        Assert.Equal(HttpStatusCode.Created, olusturma.StatusCode);

        using var kayitBelgesi = JsonDocument.Parse(await olusturma.Content.ReadAsStringAsync());
        var randevuId = kayitBelgesi.RootElement.GetProperty("id").GetInt32();
        var detayYolu = $"/api/randevular/{randevuId}";

        // Anonim -> 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimIstemci.GetAsync(detayYolu)).StatusCode);

        // Hayvan sahibi (çerez ve bearer) -> 200
        Assert.Equal(HttpStatusCode.OK, (await uye1Istemcisi.GetAsync(detayYolu)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await bearerIstemcisi.GetAsync(detayYolu)).StatusCode);

        // Atanmış veteriner (çerez ve bearer) -> 200
        Assert.Equal(HttpStatusCode.OK, (await hekim1Istemcisi.GetAsync(detayYolu)).StatusCode);
        var hekim1Token = await KisaOmurluBearerBelirteciAlAsync(hekim1Istemcisi);
        bearerIstemcisi.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", hekim1Token);
        Assert.Equal(HttpStatusCode.OK, (await bearerIstemcisi.GetAsync(detayYolu)).StatusCode);

        // Admin (çerez ve bearer) -> 200
        Assert.Equal(HttpStatusCode.OK, (await adminIstemcisi.GetAsync(detayYolu)).StatusCode);
        var adminToken = await KisaOmurluBearerBelirteciAlAsync(adminIstemcisi);
        bearerIstemcisi.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        Assert.Equal(HttpStatusCode.OK, (await bearerIstemcisi.GetAsync(detayYolu)).StatusCode);

        // Başka üye -> 404 (kayıt varlığı sızdırılmaz)
        Assert.Equal(HttpStatusCode.NotFound, (await uye2Istemcisi.GetAsync(detayYolu)).StatusCode);

        // Olmayan kayıt -> 404
        Assert.Equal(HttpStatusCode.NotFound, (await adminIstemcisi.GetAsync("/api/randevular/99999")).StatusCode);

        // Başka veteriner -> 403
        Assert.Equal(HttpStatusCode.Forbidden, (await hekim2Istemcisi.GetAsync(detayYolu)).StatusCode);
    }

    [Fact]
    public async Task RandevuOlusturmaApi_KimlikSemaRolVeGirdiHatalarini_401_403_400_404OlarakEslestirir()
    {
        await using var fabrika = new YalitilmisBearerApiFabrikasi();
        using var anonimIstemci = CerezsizApiIstemcisiOlustur(fabrika);
        using var uye1CerezIstemcisi = YonetimliIstemciOlustur(fabrika);
        using var uye2CerezIstemcisi = YonetimliIstemciOlustur(fabrika);
        using var hekim1CerezIstemcisi = YonetimliIstemciOlustur(fabrika);
        using var adminCerezIstemcisi = YonetimliIstemciOlustur(fabrika);
        using var bearerIstemcisi = CerezsizApiIstemcisiOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1CerezIstemcisi, "Ayşe Kaya", "ayse@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2CerezIstemcisi, "Can Yılmaz", "can@maviiz.local");

        var veri = await OrtamKurAsync(
            fabrika.Services,
            "ayse@maviiz.local",
            "can@maviiz.local",
            "elif@maviiz.local",
            "mert@maviiz.local");

        await GirisYapAsync(hekim1CerezIstemcisi, "elif@maviiz.local", TestOrtakParola);
        await GirisYapAsync(adminCerezIstemcisi, TestAdminEposta, TestAdminParola);

        var gecerliGovde = new
        {
            hayvanId = veri.CakilId,
            hizmetId = veri.MuayeneId,
            hekimId = veri.Hekim1Id,
            baslangic = "2026-12-07T09:30:00+03:00"
        };

        // Anonim POST -> 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimIstemci.PostAsJsonAsync("/api/randevular", gecerliGovde)).StatusCode);

        // Yalnız tarayıcı çereziyle (bearer olmadan) POST -> 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await uye1CerezIstemcisi.PostAsJsonAsync("/api/randevular", gecerliGovde)).StatusCode);

        // Bozuk bearer -> 401
        bearerIstemcisi.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "gecersiz-belirtec");
        Assert.Equal(HttpStatusCode.Unauthorized, (await bearerIstemcisi.PostAsJsonAsync("/api/randevular", gecerliGovde)).StatusCode);

        // Admin bearer belirteciyle POST -> 403 (yalnız Üye randevu oluşturabilir)
        var adminToken = await KisaOmurluBearerBelirteciAlAsync(adminCerezIstemcisi);
        bearerIstemcisi.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await bearerIstemcisi.PostAsJsonAsync("/api/randevular", gecerliGovde)).StatusCode);

        // Veteriner bearer belirteciyle POST -> 403
        var vetToken = await KisaOmurluBearerBelirteciAlAsync(hekim1CerezIstemcisi);
        bearerIstemcisi.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", vetToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await bearerIstemcisi.PostAsJsonAsync("/api/randevular", gecerliGovde)).StatusCode);

        // Üye 1 bearer ile geçersiz girdiler -> 400 ve 404
        var uye1Token = await KisaOmurluBearerBelirteciAlAsync(uye1CerezIstemcisi);
        bearerIstemcisi.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", uye1Token);

        // Saat dilimi içermeyen başlangıç -> 400
        Assert.Equal(HttpStatusCode.BadRequest, (await bearerIstemcisi.PostAsJsonAsync("/api/randevular", new
        {
            hayvanId = veri.CakilId,
            hizmetId = veri.MuayeneId,
            hekimId = veri.Hekim1Id,
            baslangic = "2026-12-07T09:30:00"
        })).StatusCode);

        // Öğle arası saati -> 400
        Assert.Equal(HttpStatusCode.BadRequest, (await bearerIstemcisi.PostAsJsonAsync("/api/randevular", new
        {
            hayvanId = veri.CakilId,
            hizmetId = veri.MuayeneId,
            hekimId = veri.Hekim1Id,
            baslangic = "2026-12-07T12:15:00+03:00"
        })).StatusCode);

        // Başka üyenin hayvan kimliği -> 404
        Assert.Equal(HttpStatusCode.NotFound, (await bearerIstemcisi.PostAsJsonAsync("/api/randevular", new
        {
            hayvanId = veri.BaskaUyeHayvanId,
            hizmetId = veri.MuayeneId,
            hekimId = veri.Hekim1Id,
            baslangic = "2026-12-07T09:30:00+03:00"
        })).StatusCode);

        // Olmayan hizmet -> 404
        Assert.Equal(HttpStatusCode.NotFound, (await bearerIstemcisi.PostAsJsonAsync("/api/randevular", new
        {
            hayvanId = veri.CakilId,
            hizmetId = 99999,
            hekimId = veri.Hekim1Id,
            baslangic = "2026-12-07T09:30:00+03:00"
        })).StatusCode);
    }
}
