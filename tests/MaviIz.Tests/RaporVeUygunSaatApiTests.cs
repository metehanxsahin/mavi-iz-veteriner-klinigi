using System.Net;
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
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

namespace MaviIz.Tests;

/// <summary>
/// <c>GET /api/uygun-saatler</c>, <c>GET /api/raporlar/hizmetler</c> ve Admin rapor ekranını
/// gerçek geçici SQLite sağlayıcısı, üretilen SQL kanıtı (<c>ToQueryString</c>) ve
/// İstanbul yerel gün sınırlarıyla doğrular.
/// </summary>
public class RaporVeUygunSaatApiTests
{
    private const string TestAdminEposta = "test.admin@maviiz.local";
    private const string TestAdminParola = "kisa";
    private const string TestOrtakParola = "ApiTest1";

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

        public SahteOturumServisi(bool oturumAcikMi, string? kullaniciId, string? rol)
        {
            OturumAcikMi = oturumAcikMi;
            KullaniciId = kullaniciId;
            _rol = rol;
        }

        public bool OturumAcikMi { get; }
        public string? KullaniciId { get; }
        public string? Eposta => OturumAcikMi ? "oturum@maviiz.local" : null;
        public string ZorunluKullaniciIdGetir() => KullaniciId ?? throw new UnauthorizedAccessException();
        public bool RolundeMi(string rolAdi) => OturumAcikMi && _rol == rolAdi;
    }

    private sealed class YalitilmisApiFabrikasi : WebApplicationFactory<Program>
    {
        public string SqliteDosyaYolu { get; } =
            Path.Combine(Path.GetTempPath(), $"maviiz_api_test_{Guid.NewGuid():N}.db");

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
                        File.Delete(yol);
                    }
                }
            }
        }
    }

    private sealed record ApiTestVerisi(
        string UyeId,
        int MuayeneId,
        int AsiId,
        int Hekim1Id,
        int Hekim2Id,
        int CakilId);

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

    private static async Task<ApiTestVerisi> OrtamKurAsync(
        IServiceProvider hizmetSaglayici,
        string uyeEposta,
        string hekim1Eposta,
        string hekim2Eposta)
    {
        await using var kapsam = hizmetSaglayici.CreateAsyncScope();
        var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var kullaniciYoneticisi = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();
        var saatServisi = kapsam.ServiceProvider.GetRequiredService<IKlinikSaatServisi>();

        var uye = (await kullaniciYoneticisi.FindByEmailAsync(uyeEposta))!;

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

        // Güncel hizmet tarifesi sonradan 750 TL'ye yükselmiş olsun;
        // geçmişteki ilk tamamlanan randevuda 600 TL (60_000 kuruş), ikincisinde 750 TL (75_000 kuruş) saklanır.
        var muayene = new Hizmet { Klinik = klinik, Ad = "Genel Muayene", SureDakika = 30, UcretKurus = 75_000, AktifMi = true };
        var asi = new Hizmet { Klinik = klinik, Ad = "Aşı Uygulaması", SureDakika = 15, UcretKurus = 35_000, AktifMi = true };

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

        // Yalnızca 1. hekim Genel Muayene verebilir; 2. hekim yalnız Aşı Uygulaması verir.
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

        var cakil = new EvcilHayvan
        {
            SahipId = uye.Id,
            Ad = "Çakıl",
            Tur = "Kedi",
            Irk = "Tekir",
            DogumTarihi = new DateOnly(2023, 5, 14),
            KiloKg = 4.5m
        };

        // 1) Tamamlandı — 60.000 kuruş (önceki fiyat)
        var t1 = saatServisi.YereldenUtcYeCevir(PazartesiTarihi, new TimeOnly(9, 0));
        var r1 = new Randevu
        {
            EvcilHayvan = cakil,
            Hizmet = muayene,
            Veteriner = hekim1,
            BaslangicUtc = t1,
            BitisUtc = t1.AddMinutes(30),
            Durum = RandevuDurumu.Tamamlandi,
            GecerliSureDakika = 30,
            GecerliUcretKurus = 60_000,
            OlusturmaTarihiUtc = saatServisi.SimdiUtc
        };

        // 2) Tamamlandı — 75.000 kuruş (güncel fiyat)
        var t2 = saatServisi.YereldenUtcYeCevir(PazartesiTarihi, new TimeOnly(14, 0));
        var r2 = new Randevu
        {
            EvcilHayvan = cakil,
            Hizmet = muayene,
            Veteriner = hekim1,
            BaslangicUtc = t2,
            BitisUtc = t2.AddMinutes(30),
            Durum = RandevuDurumu.Tamamlandi,
            GecerliSureDakika = 30,
            GecerliUcretKurus = 75_000,
            OlusturmaTarihiUtc = saatServisi.SimdiUtc
        };

        // 3) Bekliyor — 10:00–10:30, 75.000 kuruş (ciroya katılmamalı, saat uygunluk testinde 10:15'i kapatmalı)
        var t3 = saatServisi.YereldenUtcYeCevir(PazartesiTarihi, new TimeOnly(10, 0));
        var r3 = new Randevu
        {
            EvcilHayvan = cakil,
            Hizmet = muayene,
            Veteriner = hekim1,
            BaslangicUtc = t3,
            BitisUtc = t3.AddMinutes(30),
            Durum = RandevuDurumu.Bekliyor,
            GecerliSureDakika = 30,
            GecerliUcretKurus = 75_000,
            OlusturmaTarihiUtc = saatServisi.SimdiUtc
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
            cakil,
            r1,
            r2,
            r3);
        await baglam.SaveChangesAsync();

        return new ApiTestVerisi(uye.Id, muayene.Id, asi.Id, hekim1.Id, hekim2.Id, cakil.Id);
    }

    [Fact]
    public async Task HizmetCiroRaporu_GercekSqliteVeUretilenSqlIle_TamamlananIkiKaydiToplarBekleyeniDislar()
    {
        await using var fabrika = new YalitilmisApiFabrikasi();
        using var uyeIstemcisi = YonetimliIstemciOlustur(fabrika);
        await UyeKaydetVeOturumAcAsync(uyeIstemcisi, "Ayşe Kaya", "ayse@maviiz.local");

        var veri = await OrtamKurAsync(
            fabrika.Services,
            "ayse@maviiz.local",
            "elif@maviiz.local",
            "mert@maviiz.local");

        await using var kapsam = fabrika.Services.CreateAsyncScope();
        var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var saatServisi = kapsam.ServiceProvider.GetRequiredService<IKlinikSaatServisi>();

        var adminServis = new HizmetRaporServisi(
            baglam,
            new SahteOturumServisi(true, "admin-id", Roller.Admin),
            saatServisi);

        // 1. Üretilen SQL kanıtı: WHERE, GROUP BY, COUNT ve SUM SQLite veritabanı sorgusu olarak üretilmeli.
        var sorgu = adminServis.HizmetCiroRaporSorgusuOlustur(PazartesiTarihi, PazartesiTarihi);
        var uretilenSql = sorgu.ToQueryString();

        Assert.Contains("WHERE", uretilenSql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("GROUP BY", uretilenSql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("COUNT", uretilenSql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SUM", uretilenSql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("GecerliUcretKurus", uretilenSql, StringComparison.Ordinal);

        // 2. Gerçek SQLite sonucu: 60.000 + 75.000 = 135.000 kuruş (2 tamamlanan); Bekliyor 75.000 kuruş hariç.
        var raporSonucu = await adminServis.HizmetCiroRaporuGetirAsync(PazartesiTarihi, PazartesiTarihi);
        Assert.True(raporSonucu.BasariliMi);
        var satir = Assert.Single(raporSonucu.Veri!);
        Assert.Equal(veri.MuayeneId, satir.HizmetId);
        Assert.Equal("Genel Muayene", satir.HizmetAdi);
        Assert.Equal(2, satir.TamamlananAdet);
        Assert.Equal(135_000L, satir.CiroKurus);

        // 3. Servis katmanı rol denetimi: Üye rolü doğrudan servisi çağırsa bile reddedilir.
        var uyeServis = new HizmetRaporServisi(
            baglam,
            new SahteOturumServisi(true, veri.UyeId, Roller.Uye),
            saatServisi);
        var yetkiReddi = await uyeServis.HizmetCiroRaporuGetirAsync(PazartesiTarihi, PazartesiTarihi);
        Assert.False(yetkiReddi.BasariliMi);
        Assert.Equal(IslemDurumu.Yetkisiz, yetkiReddi.Durum);
    }

    [Fact]
    public async Task HizmetRaporApi_AdminIcinDogruCiro_BosAralikta200BosDizi_TersVeHataliAralikta400_Yetkisizde401Ve403Doner()
    {
        await using var fabrika = new YalitilmisApiFabrikasi();
        using var anonimIstemci = YonetimliIstemciOlustur(fabrika);
        using var uyeIstemcisi = YonetimliIstemciOlustur(fabrika);
        using var adminIstemcisi = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uyeIstemcisi, "Ayşe Kaya", "ayse@maviiz.local");
        await OrtamKurAsync(
            fabrika.Services,
            "ayse@maviiz.local",
            "elif@maviiz.local",
            "mert@maviiz.local");

        // Anonim istemci /api/raporlar/hizmetler ucundan 302 değil HTTP 401 almalı.
        using (var anonimYanit = await anonimIstemci.GetAsync("/api/raporlar/hizmetler?baslangic=2026-12-07&bitis=2026-12-07"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonimYanit.StatusCode);
        }

        // Üye oturumu /api/raporlar/hizmetler ucundan 302 değil HTTP 403 almalı.
        using (var uyeYanit = await uyeIstemcisi.GetAsync("/api/raporlar/hizmetler?baslangic=2026-12-07&bitis=2026-12-07"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, uyeYanit.StatusCode);
        }

        // Admin oturumuyla 2 tamamlanmış (60.000 + 75.000) + 1 bekleyen (75.000) doğrulaması
        await GirisYapAsync(adminIstemcisi, TestAdminEposta, TestAdminParola);

        using (var raporYaniti = await adminIstemcisi.GetAsync("/api/raporlar/hizmetler?baslangic=2026-12-07&bitis=2026-12-07"))
        {
            Assert.Equal(HttpStatusCode.OK, raporYaniti.StatusCode);
            var json = await raporYaniti.Content.ReadAsStringAsync();

            // Kişisel hasta/sahip verisi kesinlikle sızmamalı.
            Assert.DoesNotContain("Çakıl", json, StringComparison.Ordinal);
            Assert.DoesNotContain("Ayşe", json, StringComparison.Ordinal);
            Assert.DoesNotContain("ayse@maviiz.local", json, StringComparison.Ordinal);

            using var belge = JsonDocument.Parse(json);
            var dizi = belge.RootElement;
            Assert.Equal(JsonValueKind.Array, dizi.ValueKind);
            Assert.Equal(1, dizi.GetArrayLength());

            var ilk = dizi[0];
            Assert.Equal("Genel Muayene", ilk.GetProperty("hizmetAdi").GetString());
            Assert.Equal(2, ilk.GetProperty("tamamlananAdet").GetInt32());
            Assert.Equal(135_000L, ilk.GetProperty("ciroKurus").GetInt64());
            Assert.Equal("1.350,00 TL", ilk.GetProperty("ciroTlMetni").GetString());
        }

        // Kayıtsız tarih aralığı -> HTTP 200 ve tam olarak []
        using (var bosYanit = await adminIstemcisi.GetAsync("/api/raporlar/hizmetler?baslangic=2026-11-01&bitis=2026-11-30"))
        {
            Assert.Equal(HttpStatusCode.OK, bosYanit.StatusCode);
            var json = (await bosYanit.Content.ReadAsStringAsync()).Trim();
            Assert.Equal("[]", json);
        }

        // Ters tarih aralığı -> HTTP 400
        using (var tersYanit = await adminIstemcisi.GetAsync("/api/raporlar/hizmetler?baslangic=2026-12-10&bitis=2026-12-07"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, tersYanit.StatusCode);
            var hataJson = await tersYanit.Content.ReadAsStringAsync();
            Assert.Contains("hata", hataJson, StringComparison.Ordinal);
        }

        // Eksik veya bozuk tarih -> HTTP 400
        using (var bozukYanit = await adminIstemcisi.GetAsync("/api/raporlar/hizmetler?baslangic=gecersiz&bitis=2026-12-07"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, bozukYanit.StatusCode);
        }
    }

    [Fact]
    public async Task HizmetRaporApi_IkiDahilYerelGunVeErtesiGunUtcUstSiniriniDogruUygular()
    {
        await using var fabrika = new YalitilmisApiFabrikasi();
        using var uyeIstemcisi = YonetimliIstemciOlustur(fabrika);
        using var adminIstemcisi = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uyeIstemcisi, "Ayşe Kaya", "ayse@maviiz.local");
        var veri = await OrtamKurAsync(
            fabrika.Services,
            "ayse@maviiz.local",
            "elif@maviiz.local",
            "mert@maviiz.local");

        // İstanbul yerel saat sınırları için ek iki tamamlanmış Aşı Uygulaması randevusu ekleyelim:
        // - 2026-12-08 23:30 İstanbul (2026-12-08 20:30 UTC): bitiş günü DAHİL -> ciroya eklenmeli (35.000 kuruş).
        // - 2026-12-09 00:00 İstanbul (2026-12-08 21:00 UTC): ertesi gün başlangıcı HARİÇ -> dışlanmalı!
        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var saatServisi = kapsam.ServiceProvider.GetRequiredService<IKlinikSaatServisi>();

            var dahilBitisSonuUtc = saatServisi.YereldenUtcYeCevir(new DateOnly(2026, 12, 8), new TimeOnly(23, 30));
            var haricErtesiGunBaslangiciUtc = saatServisi.YereldenUtcYeCevir(new DateOnly(2026, 12, 9), TimeOnly.MinValue);

            baglam.Randevular.AddRange(
                new Randevu
                {
                    EvcilHayvanId = veri.CakilId,
                    HizmetId = veri.AsiId,
                    VeterinerId = veri.Hekim2Id,
                    BaslangicUtc = dahilBitisSonuUtc,
                    BitisUtc = dahilBitisSonuUtc.AddMinutes(15),
                    Durum = RandevuDurumu.Tamamlandi,
                    GecerliSureDakika = 15,
                    GecerliUcretKurus = 35_000,
                    OlusturmaTarihiUtc = saatServisi.SimdiUtc
                },
                new Randevu
                {
                    EvcilHayvanId = veri.CakilId,
                    HizmetId = veri.AsiId,
                    VeterinerId = veri.Hekim2Id,
                    BaslangicUtc = haricErtesiGunBaslangiciUtc,
                    BitisUtc = haricErtesiGunBaslangiciUtc.AddMinutes(15),
                    Durum = RandevuDurumu.Tamamlandi,
                    GecerliSureDakika = 15,
                    GecerliUcretKurus = 40_000,
                    OlusturmaTarihiUtc = saatServisi.SimdiUtc
                });
            await baglam.SaveChangesAsync();
        }

        await GirisYapAsync(adminIstemcisi, TestAdminEposta, TestAdminParola);
        using var yanit = await adminIstemcisi.GetAsync("/api/raporlar/hizmetler?baslangic=2026-12-07&bitis=2026-12-08");
        Assert.Equal(HttpStatusCode.OK, yanit.StatusCode);

        using var belge = JsonDocument.Parse(await yanit.Content.ReadAsStringAsync());
        var satirlar = belge.RootElement.EnumerateArray().ToList();
        Assert.Equal(2, satirlar.Count);

        var asiSatiri = Assert.Single(satirlar, x => x.GetProperty("hizmetAdi").GetString() == "Aşı Uygulaması");
        Assert.Equal(1, asiSatiri.GetProperty("tamamlananAdet").GetInt32());
        Assert.Equal(35_000L, asiSatiri.GetProperty("ciroKurus").GetInt64());
    }

    [Fact]
    public async Task UygunSaatlerApi_P08KurallariylaTemizDtoDonerVeHataliIstekleriReddeder()
    {
        await using var fabrika = new YalitilmisApiFabrikasi();
        using var istemci = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(istemci, "Ayşe Kaya", "ayse@maviiz.local");
        var veri = await OrtamKurAsync(
            fabrika.Services,
            "ayse@maviiz.local",
            "elif@maviiz.local",
            "mert@maviiz.local");

        using (var yanit = await istemci.GetAsync($"/api/uygun-saatler?hizmetId={veri.MuayeneId}&tarih=2026-12-07"))
        {
            Assert.Equal(HttpStatusCode.OK, yanit.StatusCode);
            var json = await yanit.Content.ReadAsStringAsync();

            Assert.DoesNotContain("Çakıl", json, StringComparison.Ordinal);
            Assert.DoesNotContain("Ayşe", json, StringComparison.Ordinal);

            using var belge = JsonDocument.Parse(json);
            var kok = belge.RootElement;
            Assert.Equal(veri.MuayeneId, kok.GetProperty("hizmetId").GetInt32());
            Assert.Equal("Genel Muayene", kok.GetProperty("hizmetAdi").GetString());
            Assert.Equal("Europe/Istanbul", kok.GetProperty("saatDilimi").GetString());

            var hekimler = kok.GetProperty("hekimler").EnumerateArray().ToList();
            var tekHekim = Assert.Single(hekimler); // Mert yalnız Aşı verebilir -> dışlanır.
            Assert.Equal(veri.Hekim1Id, tekHekim.GetProperty("veterinerId").GetInt32());

            var saatler = tekHekim.GetProperty("uygunSaatler").EnumerateArray().ToList();
            var baslangiclar = saatler.Select(s => s.GetProperty("baslangic").GetString()).ToHashSet();

            // 10:00–10:30 Bekliyor kaydı yüzünden 10:15 dolu; 10:30 uygun; 12:00 öğle arası ve 16:45 sığmıyor -> hariç.
            Assert.DoesNotContain("10:15", baslangiclar);
            Assert.Contains("10:30", baslangiclar);
            Assert.DoesNotContain("12:00", baslangiclar);
            Assert.DoesNotContain("16:45", baslangiclar);

            // ISO 8601 ofseti +03:00 taşımalıdır.
            var ornekSaat = saatler.First(s => s.GetProperty("baslangic").GetString() == "10:30");
            Assert.Contains("+03:00", ornekSaat.GetProperty("baslangicIso").GetString(), StringComparison.Ordinal);
        }

        using (var gecersizTarih = await istemci.GetAsync($"/api/uygun-saatler?hizmetId={veri.MuayeneId}&tarih=hatali"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, gecersizTarih.StatusCode);
        }

        using (var olmayanHizmet = await istemci.GetAsync("/api/uygun-saatler?hizmetId=99999&tarih=2026-12-07"))
        {
            Assert.Equal(HttpStatusCode.NotFound, olmayanHizmet.StatusCode);
        }
    }

    [Fact]
    public async Task AdminRaporlarSayfasiVeRandevuFormu_DogruApiAdresleriyleAcilir()
    {
        await using var fabrika = new YalitilmisApiFabrikasi();
        using var uyeIstemcisi = YonetimliIstemciOlustur(fabrika);
        using var adminIstemcisi = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uyeIstemcisi, "Ayşe Kaya", "ayse@maviiz.local");
        await OrtamKurAsync(
            fabrika.Services,
            "ayse@maviiz.local",
            "elif@maviiz.local",
            "mert@maviiz.local");

        // Üye randevu formu artık gerçek /api/uygun-saatler ucunu kullanmalı.
        using (var randevuFormu = await uyeIstemcisi.GetAsync("/Randevularim/Olustur"))
        {
            Assert.Equal(HttpStatusCode.OK, randevuFormu.StatusCode);
            var html = await randevuFormu.Content.ReadAsStringAsync();
            Assert.Contains("data-uygunluk-url=\"/api/uygun-saatler\"", html, StringComparison.Ordinal);
        }

        // Üye /Admin/Raporlar ekranına erişememeli (MVC yönlendirmesi korunur).
        using (var uyeRaporSayfasi = await uyeIstemcisi.GetAsync("/Admin/Raporlar"))
        {
            Assert.Equal(HttpStatusCode.Redirect, uyeRaporSayfasi.StatusCode);
            Assert.Contains("/Hesap/ErisimEngellendi", uyeRaporSayfasi.Headers.Location?.ToString() ?? "");
        }

        // Admin /Admin/Raporlar ekranını açıp API bağlama niteliğini görmeli.
        await GirisYapAsync(adminIstemcisi, TestAdminEposta, TestAdminParola);
        using (var adminRaporSayfasi = await adminIstemcisi.GetAsync("/Admin/Raporlar"))
        {
            Assert.Equal(HttpStatusCode.OK, adminRaporSayfasi.StatusCode);
            var html = await adminRaporSayfasi.Content.ReadAsStringAsync();
            Assert.Contains("data-rapor-api-url=\"/api/raporlar/hizmetler\"", html, StringComparison.Ordinal);
            Assert.Contains("id=\"raporTabloGovdesi\"", html, StringComparison.Ordinal);
        }
    }
}
