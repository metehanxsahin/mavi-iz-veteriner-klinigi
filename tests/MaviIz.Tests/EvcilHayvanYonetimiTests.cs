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
/// Üye alanında Hayvanlarım liste, detay, ekleme, düzenleme ve silme (CRUD) işlemlerini;
/// iki farklı kurgusal üye ile oturum tabanlı sahiplik sınırlamasını, istemci/sunucu
/// alan doğrulamalarını ve klinik geçmişi olan hayvanlarda silme korumasını doğrular.
/// </summary>
public class EvcilHayvanYonetimiTests
{
    private const string TestAdminEposta = "test.admin@maviiz.local";
    private const string TestAdminParola = "kisa";
    private const string TestUyeParolasi = "UyeTest1";

    private sealed class YalitilmisHayvanFabrikasi : WebApplicationFactory<Program>
    {
        public string SqliteDosyaYolu { get; } =
            Path.Combine(Path.GetTempPath(), $"maviiz_hayvan_test_{Guid.NewGuid():N}.db");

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
        public string? Eposta => OturumAcikMi ? "sahte.uye@maviiz.local" : null;
        public string ZorunluKullaniciIdGetir() => KullaniciId ?? throw new UnauthorizedAccessException();
        public bool RolundeMi(string rolAdi) => OturumAcikMi && _rol == rolAdi;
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

    private static async Task UyeKaydetVeOturumAcAsync(HttpClient istemci, string adSoyad, string eposta)
    {
        var token = await AntiforgeryTokenAlAsync(istemci, "/Hesap/Kayit");
        using var yanit = await istemci.PostAsync("/Hesap/Kayit", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["AdSoyad"] = adSoyad,
            ["Eposta"] = eposta,
            ["Parola"] = TestUyeParolasi,
            ["ParolaTekrar"] = TestUyeParolasi
        }));

        Assert.Equal(HttpStatusCode.Redirect, yanit.StatusCode);
    }

    private static async Task HayvanOlusturPostAsync(
        HttpClient istemci,
        string ad,
        string tur,
        string irk,
        string dogumTarihi,
        string kiloKg)
    {
        var token = await AntiforgeryTokenAlAsync(istemci, "/Hayvanlarim/Olustur");
        using var yanit = await istemci.PostAsync("/Hayvanlarim/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Ad"] = ad,
            ["Tur"] = tur,
            ["Irk"] = irk,
            ["DogumTarihi"] = dogumTarihi,
            ["KiloKg"] = kiloKg
        }));

        Assert.Equal(HttpStatusCode.Redirect, yanit.StatusCode);
    }

    [Fact]
    public async Task IkiUye_KendiHayvanlariniEkler_VeListedeYalnizKendiKayitlariniGorur()
    {
        // Düzenle: İki ayrı kurgusal üye oluşturup aynı adlı (Çakıl) ve farklı hayvanlar kaydedelim.
        using var fabrika = new YalitilmisHayvanFabrikasi();
        using var uye1 = YonetimliIstemciOlustur(fabrika);
        using var uye2 = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1, "Ayşe Kaya", "ayse.kaya@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2, "Kerem Aydın", "kerem.aydin@maviiz.local");

        // Çalıştır: 1. üye Çakıl (Tekir) ve Zeytin (Golden Retriever), 2. üye kendi Çakıl (British Shorthair) kaydını ekler.
        await HayvanOlusturPostAsync(uye1, "Çakıl", "Kedi", "Tekir", "2023-05-14", "4,5");
        await HayvanOlusturPostAsync(uye1, "Zeytin", "Köpek", "Golden Retriever", "2021-09-20", "24");
        await HayvanOlusturPostAsync(uye2, "Çakıl", "Kedi", "British Shorthair", "2024-02-10", "3,8");

        var uye1ListeHtml = await uye1.GetStringAsync("/Hayvanlarim");
        var uye2ListeHtml = await uye2.GetStringAsync("/Hayvanlarim");

        // Doğrula: Her üye yalnızca kendi oturumuna bağlı hayvanları görür.
        Assert.Contains("Çakıl", uye1ListeHtml);
        Assert.Contains("Tekir", uye1ListeHtml);
        Assert.Contains("4,5 kg", uye1ListeHtml);
        Assert.Contains("Zeytin", uye1ListeHtml);
        Assert.Contains("Golden Retriever", uye1ListeHtml);
        Assert.DoesNotContain("British Shorthair", uye1ListeHtml);

        Assert.Contains("Çakıl", uye2ListeHtml);
        Assert.Contains("British Shorthair", uye2ListeHtml);
        Assert.Contains("3,8 kg", uye2ListeHtml);
        Assert.DoesNotContain("Zeytin", uye2ListeHtml);
        Assert.DoesNotContain("Tekir", uye2ListeHtml);
    }

    [Fact]
    public async Task IkinciUye_IlkUyeninHayvanina_DetayDuzenleVeSilIsteklerinde_MvcVeServisteBulunamadiAlir()
    {
        // Düzenle: 1. üye Çakıl ve Zeytin ekler; 2. üye kendi Çakıl'ını ekler.
        using var fabrika = new YalitilmisHayvanFabrikasi();
        using var uye1 = YonetimliIstemciOlustur(fabrika);
        using var uye2 = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1, "Ayşe Kaya", "uye1.koruma@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2, "Kerem Aydın", "uye2.koruma@maviiz.local");

        await HayvanOlusturPostAsync(uye1, "Çakıl", "Kedi", "Tekir", "2023-05-14", "4,5");
        await HayvanOlusturPostAsync(uye1, "Zeytin", "Köpek", "Golden Retriever", "2021-09-20", "24");
        await HayvanOlusturPostAsync(uye2, "Çakıl", "Kedi", "British Shorthair", "2024-02-10", "3,8");

        int uye1CakilId;
        int uye2CakilId;
        string uye1KullaniciId;
        string uye2KullaniciId;
        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var kullaniciYoneticisi = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();

            uye1KullaniciId = (await kullaniciYoneticisi.FindByEmailAsync("uye1.koruma@maviiz.local"))!.Id;
            uye2KullaniciId = (await kullaniciYoneticisi.FindByEmailAsync("uye2.koruma@maviiz.local"))!.Id;

            uye1CakilId = await baglam.EvcilHayvanlar
                .Where(h => h.SahipId == uye1KullaniciId && h.Ad == "Çakıl")
                .Select(h => h.Id)
                .SingleAsync();
            uye2CakilId = await baglam.EvcilHayvanlar
                .Where(h => h.SahipId == uye2KullaniciId && h.Ad == "Çakıl")
                .Select(h => h.Id)
                .SingleAsync();
        }

        // Çalıştır 1 (MVC düzeyi): 2. üye oturumuyla 1. üyenin Çakıl kaydına Detay, Düzenle (GET/POST) ve Sil (GET/POST) ister.
        using var detayYanit = await uye2.GetAsync($"/Hayvanlarim/Detay/{uye1CakilId}");
        using var duzenleGetYanit = await uye2.GetAsync($"/Hayvanlarim/Duzenle/{uye1CakilId}");
        using var silGetYanit = await uye2.GetAsync($"/Hayvanlarim/Sil/{uye1CakilId}");

        // 2. üye kendi geçerli Antiforgery belirteciyle başka kaydı değiştirmeye/silmeye çalışır.
        var uye2Token = await AntiforgeryTokenAlAsync(uye2, $"/Hayvanlarim/Duzenle/{uye2CakilId}");
        using var duzenlePostYanit = await uye2.PostAsync(
            $"/Hayvanlarim/Duzenle/{uye1CakilId}",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = uye2Token,
                ["Ad"] = "Ele Geçirilen Hayvan",
                ["Tur"] = "Kedi",
                ["Irk"] = "Tekir",
                ["DogumTarihi"] = "2023-05-14",
                ["KiloKg"] = "9,9"
            }));

        using var silPostYanit = await uye2.PostAsync(
            $"/Hayvanlarim/Sil/{uye1CakilId}",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = uye2Token
            }));

        // Doğrula 1 (MVC): Tüm izinsiz çapraz erişimler HTTP 404 (NotFound) döner ve kayıt değişmez.
        Assert.Equal(HttpStatusCode.NotFound, detayYanit.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, duzenleGetYanit.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, silGetYanit.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, duzenlePostYanit.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, silPostYanit.StatusCode);

        // Çalıştır 2 (Servis katmanı düzeyi): SahteOturumServisi ile doğrudan EvcilHayvanServisi çağrıları doğrulanır.
        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var saatServisi = kapsam.ServiceProvider.GetRequiredService<IKlinikSaatServisi>();

            var uye2Servis = new EvcilHayvanServisi(
                baglam,
                new SahteOturumServisi(true, uye2KullaniciId, Roller.Uye),
                saatServisi);

            var listeSonucu = await uye2Servis.UyeninHayvanlariniListeleAsync();
            var detaySonucu = await uye2Servis.UyeninHayvanDetayiniGetirAsync(uye1CakilId);
            var guncelleSonucu = await uye2Servis.HayvanGuncelleAsync(
                uye1CakilId, "Değişen", "Kedi", "Tekir", new DateOnly(2023, 5, 14), "6,1");
            var silSonucu = await uye2Servis.HayvanSilAsync(uye1CakilId);

            Assert.True(listeSonucu.BasariliMi);
            Assert.Single(listeSonucu.Veri!);
            Assert.Equal(uye2CakilId, listeSonucu.Veri![0].Id);

            Assert.Equal(IslemDurumu.Bulunamadi, detaySonucu.Durum);
            Assert.Equal(IslemDurumu.Bulunamadi, guncelleSonucu.Durum);
            Assert.Equal(IslemDurumu.Bulunamadi, silSonucu.Durum);

            // Anonim ve Admin rolündeki oturumların yetkisiz sayıldığını doğrular.
            var anonimServis = new EvcilHayvanServisi(
                baglam,
                new SahteOturumServisi(false, null, null),
                saatServisi);
            var adminServis = new EvcilHayvanServisi(
                baglam,
                new SahteOturumServisi(true, "admin-id", Roller.Admin),
                saatServisi);

            Assert.Equal(IslemDurumu.Yetkisiz, (await anonimServis.UyeninHayvanlariniListeleAsync()).Durum);
            Assert.Equal(IslemDurumu.Yetkisiz, (await adminServis.HayvanOlusturAsync("Test", "Kedi", "Van", new DateOnly(2024, 1, 1), "3,5")).Durum);

            // 1. üyenin Çakıl kaydının veritabanında dokunulmamış kaldığını doğrular.
            var korunanCakil = await baglam.EvcilHayvanlar.AsNoTracking().SingleAsync(h => h.Id == uye1CakilId);
            Assert.Equal("Çakıl", korunanCakil.Ad);
            Assert.Equal(4.5m, korunanCakil.KiloKg);
            Assert.Equal(uye1KullaniciId, korunanCakil.SahipId);
        }
    }

    [Fact]
    public async Task Uye_BagimsizHayvanda_EkleDetayDuzenleVeSilIslemleriniTamamlar_VeSahipIdDegistirilemez()
    {
        // Düzenle: Tek bir bağımsız hayvan kaydı için tam 4-CRUD yaşam döngüsünü çalıştıracağız.
        using var fabrika = new YalitilmisHayvanFabrikasi();
        using var uye = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye, "Deneme Üye", "deneme.crud@maviiz.local");

        // 1. Ekle (Create)
        await HayvanOlusturPostAsync(uye, "Pamuk", "Kedi", "Ankara Kedisi", "2022-03-11", "3,2");

        int hayvanId;
        string gercekSahipId;
        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var kullaniciYoneticisi = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();
            gercekSahipId = (await kullaniciYoneticisi.FindByEmailAsync("deneme.crud@maviiz.local"))!.Id;
            hayvanId = await baglam.EvcilHayvanlar.Where(h => h.Ad == "Pamuk").Select(h => h.Id).SingleAsync();
        }

        // 2. Detay (Read) ve Düzenle GET formundaki mevcut tarih değerinin doğru basıldığını kontrol eder.
        var detayHtml = await uye.GetStringAsync($"/Hayvanlarim/Detay/{hayvanId}");
        Assert.Contains("Pamuk", detayHtml);
        Assert.Contains("3,2 kg", detayHtml);

        var duzenleFormHtml = await uye.GetStringAsync($"/Hayvanlarim/Duzenle/{hayvanId}");
        Assert.Contains("value=\"2022-03-11\"", duzenleFormHtml);

        // 3. Düzenle POST (Update) — Sahte SahipId alanı gönderilse bile over-posting ile değiştirilemez.
        var duzenleToken = await AntiforgeryTokenAlAsync(uye, $"/Hayvanlarim/Duzenle/{hayvanId}");
        using var duzenleYanit = await uye.PostAsync($"/Hayvanlarim/Duzenle/{hayvanId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = duzenleToken,
            ["SahipId"] = "saldirgan-sahip-id",
            ["Ad"] = "Pamuk Güncel",
            ["Tur"] = "Kedi",
            ["Irk"] = "Van Kedisi",
            ["DogumTarihi"] = "2022-03-11",
            ["KiloKg"] = "3,75"
        }));
        Assert.Equal(HttpStatusCode.Redirect, duzenleYanit.StatusCode);

        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var guncel = await baglam.EvcilHayvanlar.AsNoTracking().SingleAsync(h => h.Id == hayvanId);
            Assert.Equal("Pamuk Güncel", guncel.Ad);
            Assert.Equal("Van Kedisi", guncel.Irk);
            Assert.Equal(3.75m, guncel.KiloKg);
            Assert.Equal(gercekSahipId, guncel.SahipId);
        }

        // 4. Sil (Delete) — Bağımsız hayvan sorunsuz silinir.
        var silToken = await AntiforgeryTokenAlAsync(uye, $"/Hayvanlarim/Sil/{hayvanId}");
        using var silYanit = await uye.PostAsync($"/Hayvanlarim/Sil/{hayvanId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = silToken
        }));
        Assert.Equal(HttpStatusCode.Redirect, silYanit.StatusCode);

        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.False(await baglam.EvcilHayvanlar.AnyAsync(h => h.Id == hayvanId));
        }
    }

    [Fact]
    public async Task GecersizKilo_GelecekDogumTarihi_VeBosAlanlar_SunucudaReddedilir()
    {
        // Düzenle: Hem MVC POST isteklerinde hem de servis sınır tarih denetiminde hatalı girdiler hazırlanır.
        using var fabrika = new YalitilmisHayvanFabrikasi();
        using var uye = YonetimliIstemciOlustur(fabrika);
        await UyeKaydetVeOturumAcAsync(uye, "Doğrulama Üye", "dogrulama@maviiz.local");

        DateOnly bugun;
        string uyeId;
        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            bugun = kapsam.ServiceProvider.GetRequiredService<IKlinikSaatServisi>().BugunKlinikTarihi;
            var kullaniciYoneticisi = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();
            uyeId = (await kullaniciYoneticisi.FindByEmailAsync("dogrulama@maviiz.local"))!.Id;
        }

        var yarinIso = bugun.AddDays(1).ToString("yyyy-MM-dd");
        var bugunIso = bugun.ToString("yyyy-MM-dd");

        // Çalıştır 1: Sıfır kilo reddi
        var token = await AntiforgeryTokenAlAsync(uye, "/Hayvanlarim/Olustur");
        using var sifirKiloYanit = await uye.PostAsync("/Hayvanlarim/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Ad"] = "Maviş",
            ["Tur"] = "Kuş",
            ["Irk"] = "Muhabbet Kuşu",
            ["DogumTarihi"] = bugunIso,
            ["KiloKg"] = "0"
        }));
        var sifirKiloHtml = await sifirKiloYanit.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, sifirKiloYanit.StatusCode);
        Assert.Contains("Kilo sıfırdan büyük olmalıdır", sifirKiloHtml);

        // Çalıştır 2: Gelecekte doğum tarihi reddi
        using var gelecekTarihYanit = await uye.PostAsync("/Hayvanlarim/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Ad"] = "Maviş",
            ["Tur"] = "Kuş",
            ["Irk"] = "Muhabbet Kuşu",
            ["DogumTarihi"] = yarinIso,
            ["KiloKg"] = "0,15"
        }));
        var gelecekTarihHtml = await gelecekTarihYanit.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, gelecekTarihYanit.StatusCode);
        Assert.Contains("Doğum tarihi bugünden ileri bir tarih olamaz", gelecekTarihHtml);

        // Çalıştır 3: Boş zorunlu alanların reddi
        using var bosAlanYanit = await uye.PostAsync("/Hayvanlarim/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Ad"] = "",
            ["Tur"] = "",
            ["Irk"] = "",
            ["DogumTarihi"] = "",
            ["KiloKg"] = ""
        }));
        Assert.Equal(HttpStatusCode.OK, bosAlanYanit.StatusCode);
        var bosAlanHtml = await bosAlanYanit.Content.ReadAsStringAsync();
        Assert.Contains("Hayvan adı zorunludur", bosAlanHtml);

        // Doğrula: Geçersiz denemelerden sonra veritabanında hiç hayvan kaydı oluşmaz;
        // bugün tarihi servis sınırında geçerli sayılır.
        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(0, await baglam.EvcilHayvanlar.CountAsync());

            var saatServisi = kapsam.ServiceProvider.GetRequiredService<IKlinikSaatServisi>();
            var servis = new EvcilHayvanServisi(
                baglam,
                new SahteOturumServisi(true, uyeId, Roller.Uye),
                saatServisi);

            var yarinSonuc = await servis.HayvanOlusturAsync("Test", "Kedi", "Tekir", bugun.AddDays(1), "4,5");
            Assert.Equal(IslemDurumu.GecersizGirdi, yarinSonuc.Durum);
            Assert.Equal(nameof(EvcilHayvan.DogumTarihi), yarinSonuc.AlanAdi);

            var bugunSonuc = await servis.HayvanOlusturAsync("Minik", "Kedi", "Tekir", bugun, "0,45");
            Assert.True(bugunSonuc.BasariliMi);
        }
    }

    [Fact]
    public async Task KlinikGecmisiOlanHayvan_SilinmekIstendiginde_KoruyucuMesajGosterilirVeKayitKorunur()
    {
        // Düzenle: Bir randevuya bağlı Zeytin ve bir aşı kaydına bağlı Çakıl oluşturalım.
        using var fabrika = new YalitilmisHayvanFabrikasi();
        using var uye = YonetimliIstemciOlustur(fabrika);
        await UyeKaydetVeOturumAcAsync(uye, "Geçmişli Üye", "gecmis.koruma@maviiz.local");

        await HayvanOlusturPostAsync(uye, "Çakıl", "Kedi", "Tekir", "2023-05-14", "4,5");
        await HayvanOlusturPostAsync(uye, "Zeytin", "Köpek", "Golden Retriever", "2021-09-20", "24");

        int cakilId;
        int zeytinId;
        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var saatServisi = kapsam.ServiceProvider.GetRequiredService<IKlinikSaatServisi>();
            var kullaniciYoneticisi = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();

            cakilId = await baglam.EvcilHayvanlar.Where(h => h.Ad == "Çakıl").Select(h => h.Id).SingleAsync();
            zeytinId = await baglam.EvcilHayvanlar.Where(h => h.Ad == "Zeytin").Select(h => h.Id).SingleAsync();

            var klinik = new Klinik { Ad = "Mavi İz Veteriner Kliniği", SaatDilimi = "Europe/Istanbul" };
            var hizmet = new Hizmet { Klinik = klinik, Ad = "Genel Muayene", SureDakika = 30, UcretKurus = 60_000 };
            var hekimHesabi = new UygulamaKullanicisi
            {
                UserName = "vet.koruma@maviiz.local",
                Email = "vet.koruma@maviiz.local",
                AdSoyad = "Dr. Elif Demir"
            };
            Assert.True((await kullaniciYoneticisi.CreateAsync(hekimHesabi, TestUyeParolasi)).Succeeded);
            var hekim = new Veteriner { Klinik = klinik, KullaniciId = hekimHesabi.Id, AdSoyad = "Dr. Elif Demir" };

            var randevuBaslangic = saatServisi.YereldenUtcYeCevir(saatServisi.BugunKlinikTarihi, new TimeOnly(10, 0));
            var randevu = new Randevu
            {
                EvcilHayvanId = zeytinId,
                Hizmet = hizmet,
                Veteriner = hekim,
                BaslangicUtc = randevuBaslangic,
                BitisUtc = randevuBaslangic.AddMinutes(30),
                Durum = RandevuDurumu.Tamamlandi,
                GecerliSureDakika = 30,
                GecerliUcretKurus = 60_000,
                OlusturmaTarihiUtc = saatServisi.SimdiUtc
            };

            var asi = new AsiKaydi
            {
                EvcilHayvanId = cakilId,
                Veteriner = hekim,
                AsiAdi = "Kuduz Aşısı",
                UygulamaTarihi = saatServisi.BugunKlinikTarihi.AddMonths(-2),
                SonrakiDozTarihi = saatServisi.BugunKlinikTarihi.AddMonths(10)
            };

            baglam.AddRange(klinik, hizmet, hekim, randevu, asi);
            await baglam.SaveChangesAsync();
        }

        // Çalıştır: İki hayvanı da Sil POST ile silmeye çalışır.
        var zeytinToken = await AntiforgeryTokenAlAsync(uye, $"/Hayvanlarim/Sil/{zeytinId}");
        using var zeytinSilYanit = await uye.PostAsync($"/Hayvanlarim/Sil/{zeytinId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = zeytinToken
        }));
        var zeytinSilHtml = await zeytinSilYanit.Content.ReadAsStringAsync();

        var cakilToken = await AntiforgeryTokenAlAsync(uye, $"/Hayvanlarim/Sil/{cakilId}");
        using var cakilSilYanit = await uye.PostAsync($"/Hayvanlarim/Sil/{cakilId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = cakilToken
        }));
        var cakilSilHtml = await cakilSilYanit.Content.ReadAsStringAsync();

        // Doğrula: Silme gerçekleşmez; klinik geçmişini koruyan açık Türkçe uyarı görüntülenir.
        Assert.Equal(HttpStatusCode.OK, zeytinSilYanit.StatusCode);
        Assert.Contains("geçmiş randevu veya aşı kayıtları bulunduğu için silinemez", zeytinSilHtml);
        Assert.Contains("Klinik geçmişi korunmaktadır", zeytinSilHtml);

        Assert.Equal(HttpStatusCode.OK, cakilSilYanit.StatusCode);
        Assert.Contains("geçmiş randevu veya aşı kayıtları bulunduğu için silinemez", cakilSilHtml);

        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.True(await baglam.EvcilHayvanlar.AnyAsync(h => h.Id == zeytinId));
            Assert.True(await baglam.EvcilHayvanlar.AnyAsync(h => h.Id == cakilId));
        }
    }
}
