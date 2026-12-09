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

namespace MaviIz.Tests;

/// <summary>
/// Üye alanındaki Randevularım liste, detay, oluşturma, bekleyen randevuyu düzenleme,
/// silme onayı, MVC JSON uygunluk ucu ve form açıkken ikinci oturumun saati doldurması
/// durumunda seçimin korunarak kalan uygun saatlerin gösterilmesini bütünleştirme testleriyle doğrular.
/// </summary>
public class RandevuEkranlariTests
{
    private const string TestAdminEposta = "test.admin@maviiz.local";
    private const string TestAdminParola = "kisa";
    private const string TestUyeParolasi = "UyeTest1";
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

    private sealed class YalitilmisRandevuFabrikasi : WebApplicationFactory<Program>
    {
        public string SqliteDosyaYolu { get; } =
            Path.Combine(Path.GetTempPath(), $"maviiz_randevu_mvc_test_{Guid.NewGuid():N}.db");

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

            // Saat Pazartesi 08:00 İstanbul (UTC 05:00) olarak sabitlenir ki 09.00–17.00 aralığı tamamen uygun olsun.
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

    private sealed record TestVeriKimlikleri(
        int MuayeneId,
        int AsiId,
        int Hekim1Id,
        int Hekim2Id,
        int CakilId,
        int ZeytinId,
        int Uye2CakilId);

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

    private static async Task<TestVeriKimlikleri> KlinikHizmetHekimVeHayvanlariHazirlaAsync(
        IServiceProvider hizmetSaglayici,
        string uye1Eposta,
        string uye2Eposta)
    {
        await using var kapsam = hizmetSaglayici.CreateAsyncScope();
        var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var kullaniciYoneticisi = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();

        var uye1 = (await kullaniciYoneticisi.FindByEmailAsync(uye1Eposta))!;
        var uye2 = (await kullaniciYoneticisi.FindByEmailAsync(uye2Eposta))!;

        var klinik = new Klinik { Ad = "Mavi İz Veteriner Kliniği", SaatDilimi = "Europe/Istanbul" };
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

        var hekimHesap1 = new UygulamaKullanicisi
        {
            UserName = "elif@maviiz.local",
            Email = "elif@maviiz.local",
            AdSoyad = "Dr. Elif Demir"
        };
        var hekimHesap2 = new UygulamaKullanicisi
        {
            UserName = "mert@maviiz.local",
            Email = "mert@maviiz.local",
            AdSoyad = "Dr. Mert Yılmaz"
        };
        Assert.True((await kullaniciYoneticisi.CreateAsync(hekimHesap1, TestUyeParolasi)).Succeeded);
        Assert.True((await kullaniciYoneticisi.CreateAsync(hekimHesap2, TestUyeParolasi)).Succeeded);

        var hekim1 = new Veteriner
        {
            Klinik = klinik,
            KullaniciId = hekimHesap1.Id,
            AdSoyad = "Dr. Elif Demir",
            Unvan = "Uzman Vet. Hek."
        };
        var hekim2 = new Veteriner
        {
            Klinik = klinik,
            KullaniciId = hekimHesap2.Id,
            AdSoyad = "Dr. Mert Yılmaz",
            Unvan = "Vet. Hek."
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
        var zeytin = new EvcilHayvan
        {
            SahipId = uye1.Id,
            Ad = "Zeytin",
            Tur = "Köpek",
            Irk = "Golden Retriever",
            DogumTarihi = new DateOnly(2021, 9, 20),
            KiloKg = 24m
        };
        var uye2Cakil = new EvcilHayvan
        {
            SahipId = uye2.Id,
            Ad = "Çakıl",
            Tur = "Kedi",
            Irk = "British Shorthair",
            DogumTarihi = new DateOnly(2024, 2, 10),
            KiloKg = 3.8m
        };

        baglam.AddRange(
            klinik,
            sabah,
            ogledenSonra,
            muayene,
            asi,
            hekim1,
            hekim2,
            new VeterinerHizmet { Veteriner = hekim1, Hizmet = muayene },
            new VeterinerHizmet { Veteriner = hekim1, Hizmet = asi },
            new VeterinerHizmet { Veteriner = hekim2, Hizmet = muayene },
            new VeterinerMusaitlik
            {
                Veteriner = hekim1,
                Gun = DayOfWeek.Monday,
                BaslangicSaati = new TimeOnly(9, 0),
                BitisSaati = new TimeOnly(17, 0)
            },
            new VeterinerMusaitlik
            {
                Veteriner = hekim2,
                Gun = DayOfWeek.Monday,
                BaslangicSaati = new TimeOnly(10, 0),
                BitisSaati = new TimeOnly(15, 0)
            },
            cakil,
            zeytin,
            uye2Cakil);

        await baglam.SaveChangesAsync();

        return new TestVeriKimlikleri(
            muayene.Id,
            asi.Id,
            hekim1.Id,
            hekim2.Id,
            cakil.Id,
            zeytin.Id,
            uye2Cakil.Id);
    }

    [Fact]
    public async Task Uye_CakilIcinGenelMuayeneOlusturur_DetaydaVeListedeBekliyorGorur_TasiyipSilebilir()
    {
        // Düzenle: 1. ve 2. üyeyi kaydet ve örnek klinik/hekim/hayvan verisini oluştur.
        using var fabrika = new YalitilmisRandevuFabrikasi();
        using var uye1 = YonetimliIstemciOlustur(fabrika);
        using var uye2 = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1, "Ayşe Kaya", "ayse.mvc@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2, "Kerem Aydın", "kerem.mvc@maviiz.local");
        var veri = await KlinikHizmetHekimVeHayvanlariHazirlaAsync(
            fabrika.Services, "ayse.mvc@maviiz.local", "kerem.mvc@maviiz.local");

        // Oluşturma formu açıldığında Genel Muayene (30 dk · 600,00 TL) ve kalan saatler görünmeli.
        var formHtml = await uye1.GetStringAsync(
            $"/Randevularim/Olustur?evcilHayvanId={veri.CakilId}&hizmetId={veri.MuayeneId}&klinikYerelTarihi=2026-12-07");
        Assert.Contains("Genel Muayene · 30 dakika · 600,00 TL", formHtml);
        Assert.Contains("10:00–10:30", formHtml);

        // 1. Oluştur (POST /Randevularim/Olustur)
        var olusturToken = await AntiforgeryTokenAlAsync(uye1, "/Randevularim/Olustur");
        using var olusturYanit = await uye1.PostAsync("/Randevularim/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = olusturToken,
            ["EvcilHayvanId"] = veri.CakilId.ToString(),
            ["HizmetId"] = veri.MuayeneId.ToString(),
            ["KlinikYerelTarihi"] = "2026-12-07",
            ["VeterinerId"] = veri.Hekim1Id.ToString(),
            ["BaslangicSaati"] = "10:00"
        }));

        Assert.Equal(HttpStatusCode.Redirect, olusturYanit.StatusCode);
        var detayYolu = olusturYanit.Headers.Location!.ToString();

        // 2. Detay ve Liste kontrolü: ikisinde de "Bekliyor" görünmeli.
        var detayHtml = await uye1.GetStringAsync(detayYolu);
        Assert.Contains("Çakıl", detayHtml);
        Assert.Contains("Dr. Elif Demir", detayHtml);
        Assert.Contains("Genel Muayene", detayHtml);
        Assert.Contains("07.12.2026", detayHtml);
        Assert.Contains("10:00–10:30", detayHtml);
        Assert.Contains("30 dakika", detayHtml);
        Assert.Contains("600,00 TL", detayHtml);
        Assert.Contains("Bekliyor", detayHtml);

        var listeHtml = await uye1.GetStringAsync("/Randevularim");
        Assert.Contains("Çakıl", listeHtml);
        Assert.Contains("10:00–10:30", listeHtml);
        Assert.Contains("Bekliyor", listeHtml);

        var idEslesme = Regex.Match(detayYolu, @"/Detay/(\d+)");
        Assert.True(idEslesme.Success);
        var randevuId = int.Parse(idEslesme.Groups[1].Value);

        // 3. Bekleyen randevuyu başka uygun saate (11:00) taşı.
        var duzenleToken = await AntiforgeryTokenAlAsync(uye1, $"/Randevularim/Duzenle/{randevuId}");
        using var duzenleYanit = await uye1.PostAsync($"/Randevularim/Duzenle/{randevuId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = duzenleToken,
            ["EvcilHayvanId"] = veri.CakilId.ToString(),
            ["HizmetId"] = veri.MuayeneId.ToString(),
            ["KlinikYerelTarihi"] = "2026-12-07",
            ["VeterinerId"] = veri.Hekim1Id.ToString(),
            ["BaslangicSaati"] = "11:00"
        }));
        Assert.Equal(HttpStatusCode.Redirect, duzenleYanit.StatusCode);

        var tasinmisDetayHtml = await uye1.GetStringAsync(detayYolu);
        Assert.Contains("11:00–11:30", tasinmisDetayHtml);
        Assert.Contains("Bekliyor", tasinmisDetayHtml);

        // 4. Silme onayı ekranından sil ve kaydın veritabanından kalktığını doğrula.
        var silSayfaHtml = await uye1.GetStringAsync($"/Randevularim/Sil/{randevuId}");
        Assert.Contains("11:00–11:30", silSayfaHtml);

        var silToken = await AntiforgeryTokenAlAsync(uye1, $"/Randevularim/Sil/{randevuId}");
        using var silYanit = await uye1.PostAsync($"/Randevularim/Sil/{randevuId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = silToken
        }));
        Assert.Equal(HttpStatusCode.Redirect, silYanit.StatusCode);

        await using var kapsam = fabrika.Services.CreateAsyncScope();
        var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await baglam.Randevular.AnyAsync(r => r.Id == randevuId));
    }

    [Fact]
    public async Task FormAcikkenIkinciOturumSaatiDoldurursa_SecimKorunur_DolulukAciklamasiVeKalanSaatlerGosterilir()
    {
        // Düzenle: 1. üye formu açar; 2. üye aynı 10:00 saatini daha önce doldurur.
        using var fabrika = new YalitilmisRandevuFabrikasi();
        using var uye1 = YonetimliIstemciOlustur(fabrika);
        using var uye2 = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1, "Ayşe Kaya", "ayse.yaris@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2, "Kerem Aydın", "kerem.yaris@maviiz.local");
        var veri = await KlinikHizmetHekimVeHayvanlariHazirlaAsync(
            fabrika.Services, "ayse.yaris@maviiz.local", "kerem.yaris@maviiz.local");

        var uye1FormToken = await AntiforgeryTokenAlAsync(uye1, "/Randevularim/Olustur");
        var uye2FormToken = await AntiforgeryTokenAlAsync(uye2, "/Randevularim/Olustur");

        // 2. üye 10:00–10:30 saatini Dr. Elif Demir için doldurur.
        using var uye2KayitYanit = await uye2.PostAsync("/Randevularim/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = uye2FormToken,
            ["EvcilHayvanId"] = veri.Uye2CakilId.ToString(),
            ["HizmetId"] = veri.MuayeneId.ToString(),
            ["KlinikYerelTarihi"] = "2026-12-07",
            ["VeterinerId"] = veri.Hekim1Id.ToString(),
            ["BaslangicSaati"] = "10:00"
        }));
        Assert.Equal(HttpStatusCode.Redirect, uye2KayitYanit.StatusCode);

        // Çalıştır: Formu açık kalan 1. üye elindeki formdan 10:00 için Çakıl + Genel Muayene gönderir.
        using var uye1CakismaYanit = await uye1.PostAsync("/Randevularim/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = uye1FormToken,
            ["EvcilHayvanId"] = veri.CakilId.ToString(),
            ["HizmetId"] = veri.MuayeneId.ToString(),
            ["KlinikYerelTarihi"] = "2026-12-07",
            ["VeterinerId"] = veri.Hekim1Id.ToString(),
            ["BaslangicSaati"] = "10:00"
        }));
        var cakismaHtml = await uye1CakismaYanit.Content.ReadAsStringAsync();

        // Doğrula: Seçim korunur, doluluk nedeni bildirilir ve kalan uygun saatler yenilenir.
        Assert.Equal(HttpStatusCode.OK, uye1CakismaYanit.StatusCode);
        Assert.Contains("Seçili Saat Doldu:", cakismaHtml);
        Assert.Contains("çakışmaktadır", cakismaHtml);
        Assert.Contains("Genel Muayene · 30 dakika · 600,00 TL", cakismaHtml);

        // Çakıl seçili kalmış olmalı:
        Assert.Matches(
            $"<option value=\"{veri.CakilId}\" selected=\"selected\"",
            cakismaHtml);

        // Dr. Elif Demir için 10:00–10:30 ve 10:15–10:45 kalkmış olmalı, 10:30–11:00 butonlarda görünmeli:
        Assert.DoesNotMatch(
            $"data-vet-id=\"{veri.Hekim1Id}\"\\s+data-saat=\"10:00\"",
            cakismaHtml);
        Assert.DoesNotMatch(
            $"data-vet-id=\"{veri.Hekim1Id}\"\\s+data-saat=\"10:15\"",
            cakismaHtml);
        Assert.Matches(
            $"data-vet-id=\"{veri.Hekim1Id}\"\\s+data-saat=\"10:30\"",
            cakismaHtml);
    }

    [Fact]
    public async Task MvcUygunSaatlerUcu_YalnizYetkinHekimleriVeUygunSaatleriJsonDoner()
    {
        using var fabrika = new YalitilmisRandevuFabrikasi();
        using var uye = YonetimliIstemciOlustur(fabrika);
        using var uye2 = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye, "Ayşe Kaya", "ayse.json@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2, "Kerem Aydın", "kerem.json@maviiz.local");
        var veri = await KlinikHizmetHekimVeHayvanlariHazirlaAsync(
            fabrika.Services, "ayse.json@maviiz.local", "kerem.json@maviiz.local");

        var jsonMetni = await uye.GetStringAsync(
            $"/Randevularim/UygunSaatler?hizmetId={veri.AsiId}&tarih=2026-12-07");

        using var belge = JsonDocument.Parse(jsonMetni);
        var kok = belge.RootElement;

        Assert.True(kok.GetProperty("basarili").GetBoolean());
        Assert.Equal("Aşı Uygulaması", kok.GetProperty("hizmetAdi").GetString());
        Assert.Equal(15, kok.GetProperty("sureDakika").GetInt32());

        var hekimler = kok.GetProperty("hekimler");
        Assert.Equal(1, hekimler.GetArrayLength());
        Assert.Equal(veri.Hekim1Id, hekimler[0].GetProperty("veterinerId").GetInt32());

        var saatEtiketleri = hekimler[0].GetProperty("uygunSaatler")
            .EnumerateArray()
            .Select(s => s.GetProperty("baslangic").GetString())
            .ToHashSet();

        Assert.Contains("09:00", saatEtiketleri);
        Assert.Contains("16:45", saatEtiketleri);
        Assert.DoesNotContain("12:00", saatEtiketleri);
    }

    [Fact]
    public async Task IkinciUye_IlkUyeninRandevusuna_DetayDuzenleVeSilIsteklerinde404Alir_VeYetkiSinirlariCalisir()
    {
        using var fabrika = new YalitilmisRandevuFabrikasi();
        using var uye1 = YonetimliIstemciOlustur(fabrika);
        using var uye2 = YonetimliIstemciOlustur(fabrika);
        using var admin = YonetimliIstemciOlustur(fabrika);
        using var anonim = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1, "Ayşe Kaya", "ayse.yetki@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2, "Kerem Aydın", "kerem.yetki@maviiz.local");
        await AdminOlarakGirisYapAsync(admin);
        var veri = await KlinikHizmetHekimVeHayvanlariHazirlaAsync(
            fabrika.Services, "ayse.yetki@maviiz.local", "kerem.yetki@maviiz.local");

        var token1 = await AntiforgeryTokenAlAsync(uye1, "/Randevularim/Olustur");
        using var olusturYanit = await uye1.PostAsync("/Randevularim/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token1,
            ["EvcilHayvanId"] = veri.CakilId.ToString(),
            ["HizmetId"] = veri.MuayeneId.ToString(),
            ["KlinikYerelTarihi"] = "2026-12-07",
            ["VeterinerId"] = veri.Hekim1Id.ToString(),
            ["BaslangicSaati"] = "10:00"
        }));
        var detayYolu = olusturYanit.Headers.Location!.ToString();
        var randevuId = int.Parse(Regex.Match(detayYolu, @"/Detay/(\d+)").Groups[1].Value);

        // Anonim -> Giriş yönlendirmesi; Admin-only -> 403 Forbidden
        using var anonimYanit = await anonim.GetAsync("/Randevularim");
        Assert.Equal(HttpStatusCode.Redirect, anonimYanit.StatusCode);
        Assert.Contains("/Hesap/Giris", anonimYanit.Headers.Location!.ToString());

        using var adminYanit = await admin.GetAsync("/Randevularim");
        Assert.Equal(HttpStatusCode.Redirect, adminYanit.StatusCode);
        Assert.Contains("/Hesap/ErisimEngellendi", adminYanit.Headers.Location!.ToString());

        // 2. üye -> 1. üyenin randevusunda Detay, Düzenle (GET/POST) ve Sil (GET/POST) -> hepsi 404
        var token2 = await AntiforgeryTokenAlAsync(uye2, "/Randevularim/Olustur");
        Assert.Equal(HttpStatusCode.NotFound, (await uye2.GetAsync($"/Randevularim/Detay/{randevuId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await uye2.GetAsync($"/Randevularim/Duzenle/{randevuId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await uye2.GetAsync($"/Randevularim/Sil/{randevuId}")).StatusCode);

        using var caprazDuzenlePost = await uye2.PostAsync($"/Randevularim/Duzenle/{randevuId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token2,
            ["EvcilHayvanId"] = veri.Uye2CakilId.ToString(),
            ["HizmetId"] = veri.MuayeneId.ToString(),
            ["KlinikYerelTarihi"] = "2026-12-07",
            ["VeterinerId"] = veri.Hekim1Id.ToString(),
            ["BaslangicSaati"] = "11:00"
        }));
        Assert.Equal(HttpStatusCode.NotFound, caprazDuzenlePost.StatusCode);

        using var caprazSilPost = await uye2.PostAsync($"/Randevularim/Sil/{randevuId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token2
        }));
        Assert.Equal(HttpStatusCode.NotFound, caprazSilPost.StatusCode);
    }

    [Fact]
    public async Task SahtecilikOnleyiciBelirtecOlmadan_PostIstekleriReddedilir_VeOnayliRandevuDuzenlenipSilinemez()
    {
        using var fabrika = new YalitilmisRandevuFabrikasi();
        using var uye1 = YonetimliIstemciOlustur(fabrika);
        using var uye2 = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1, "Ayşe Kaya", "ayse.csrf@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2, "Kerem Aydın", "kerem.csrf@maviiz.local");
        var veri = await KlinikHizmetHekimVeHayvanlariHazirlaAsync(
            fabrika.Services, "ayse.csrf@maviiz.local", "kerem.csrf@maviiz.local");

        // CSRF belirteci olmadan POST /Randevularim/Olustur -> HTTP 400 BadRequest
        using var csrfEksikYanit = await uye1.PostAsync("/Randevularim/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["EvcilHayvanId"] = veri.CakilId.ToString(),
            ["HizmetId"] = veri.MuayeneId.ToString(),
            ["KlinikYerelTarihi"] = "2026-12-07",
            ["VeterinerId"] = veri.Hekim1Id.ToString(),
            ["BaslangicSaati"] = "10:00"
        }));
        Assert.Equal(HttpStatusCode.BadRequest, csrfEksikYanit.StatusCode);

        // Geçerli belirteçle oluştur, ardından Onaylandi yap; artık düzenleme/silme yapılamamalı.
        var token = await AntiforgeryTokenAlAsync(uye1, "/Randevularim/Olustur");
        using var olusturYanit = await uye1.PostAsync("/Randevularim/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["EvcilHayvanId"] = veri.CakilId.ToString(),
            ["HizmetId"] = veri.MuayeneId.ToString(),
            ["KlinikYerelTarihi"] = "2026-12-07",
            ["VeterinerId"] = veri.Hekim1Id.ToString(),
            ["BaslangicSaati"] = "10:00"
        }));
        var randevuId = int.Parse(Regex.Match(olusturYanit.Headers.Location!.ToString(), @"/Detay/(\d+)").Groups[1].Value);

        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var r = await baglam.Randevular.SingleAsync(x => x.Id == randevuId);
            r.Durum = RandevuDurumu.Onaylandi;
            await baglam.SaveChangesAsync();
        }

        using var onayliDuzenleGet = await uye1.GetAsync($"/Randevularim/Duzenle/{randevuId}");
        Assert.Equal(HttpStatusCode.Redirect, onayliDuzenleGet.StatusCode);

        var silToken = await AntiforgeryTokenAlAsync(uye1, $"/Randevularim/Sil/{randevuId}");
        using var onayliSilPost = await uye1.PostAsync($"/Randevularim/Sil/{randevuId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = silToken
        }));
        Assert.Equal(HttpStatusCode.OK, onayliSilPost.StatusCode);
        var onayliSilHtml = await onayliSilPost.Content.ReadAsStringAsync();
        Assert.Contains("Yalnızca Bekliyor durumundaki randevular silinebilir", onayliSilHtml);
    }
}
