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
using MaviIz.Web.Services;

namespace MaviIz.Tests;

/// <summary>
/// Aşı kayıtlarında Admin ve tamamlanmış randevusu olan yetkili veteriner hekim için
/// CRUD işlemlerini, yetkisiz hekim ile üye kısıtlarını, gelecek uygulama / hatalı sonraki
/// doz tarih doğrulamalarını ve MCP'ye hazır geçmiş/yaklaşan doz ("bugün dahil" + tek doz)
/// ayrımını bütünleştirme testleriyle doğrular.
/// </summary>
public class AsiKaydiYonetimiTests
{
    private const string TestAdminEposta = "test.admin@maviiz.local";
    private const string TestAdminParola = "kisa";
    private const string TestOrtakParola = "HekimTest1";

    // Klinik saat diliminde sabitlenmiş gün: 2026-12-10 (İstanbul 09:00 = UTC 06:00)
    private static readonly DateOnly KlinikBugunu = new(2026, 12, 10);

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

    private sealed class YalitilmisAsiFabrikasi : WebApplicationFactory<Program>
    {
        public string SqliteDosyaYolu { get; } =
            Path.Combine(Path.GetTempPath(), $"maviiz_asi_test_{Guid.NewGuid():N}.db");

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

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(
                    new SabitZamanSaglayici(new DateTimeOffset(2026, 12, 10, 6, 0, 0, TimeSpan.Zero)));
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

    private sealed record AsiTestVerisi(
        string Uye1Id,
        string Uye2Id,
        int CakilId,
        int Uye2CakilId,
        int Hekim1Id,
        string Hekim1KullaniciId,
        int Hekim2Id,
        string Hekim2KullaniciId);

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

    private static async Task<AsiTestVerisi> OrtamKurAsync(
        IServiceProvider hizmetSaglayici,
        string uye1Eposta,
        string uye2Eposta,
        string hekim1Eposta,
        string hekim2Eposta)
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
        var muayene = new Hizmet { Klinik = klinik, Ad = "Genel Muayene", SureDakika = 30, UcretKurus = 60_000 };

        var hekim1 = new Veteriner { Klinik = klinik, KullaniciId = hekimHesap1.Id, AdSoyad = "Dr. Elif Demir" };
        var hekim2 = new Veteriner { Klinik = klinik, KullaniciId = hekimHesap2.Id, AdSoyad = "Dr. Mert Yılmaz" };

        var cakil = new EvcilHayvan
        {
            SahipId = uye1.Id,
            Ad = "Çakıl",
            Tur = "Kedi",
            Irk = "Tekir",
            DogumTarihi = new DateOnly(2023, 5, 14),
            KiloKg = 4.5m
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

        // 1. Hekim Çakıl için tamamlanmış randevuya sahip (yetkili).
        var baslangic1 = saatServisi.YereldenUtcYeCevir(KlinikBugunu.AddDays(-3), new TimeOnly(10, 0));
        var tamamlananRandevu = new Randevu
        {
            EvcilHayvan = cakil,
            Hizmet = muayene,
            Veteriner = hekim1,
            BaslangicUtc = baslangic1,
            BitisUtc = baslangic1.AddMinutes(30),
            Durum = RandevuDurumu.Tamamlandi,
            GecerliSureDakika = 30,
            GecerliUcretKurus = 60_000,
            OlusturmaTarihiUtc = saatServisi.SimdiUtc
        };

        // 2. Hekim Çakıl için yalnızca Bekliyor randevusuna sahip (aşı yetkisi YOK).
        var baslangic2 = saatServisi.YereldenUtcYeCevir(KlinikBugunu.AddDays(4), new TimeOnly(11, 0));
        var bekleyenRandevu = new Randevu
        {
            EvcilHayvan = cakil,
            Hizmet = muayene,
            Veteriner = hekim2,
            BaslangicUtc = baslangic2,
            BitisUtc = baslangic2.AddMinutes(30),
            Durum = RandevuDurumu.Bekliyor,
            GecerliSureDakika = 30,
            GecerliUcretKurus = 60_000,
            OlusturmaTarihiUtc = saatServisi.SimdiUtc
        };

        baglam.AddRange(klinik, muayene, hekim1, hekim2, cakil, uye2Cakil, tamamlananRandevu, bekleyenRandevu);
        await baglam.SaveChangesAsync();

        return new AsiTestVerisi(
            uye1.Id,
            uye2.Id,
            cakil.Id,
            uye2Cakil.Id,
            hekim1.Id,
            hekimHesap1.Id,
            hekim2.Id,
            hekimHesap2.Id);
    }

    [Fact]
    public async Task YaklasanDozlar_BugunDahilEnYakindanSiralanir_VeSonrakiDozuOlmayanGecmisteYerAlir()
    {
        // Düzenle: Klinik bugünü 2026-12-10 iken Çakıl için bugüne, ileri tarihe, geçmişe ve tek doza ait kayıtlar ekleyelim.
        using var fabrika = new YalitilmisAsiFabrikasi();
        using var uye1 = YonetimliIstemciOlustur(fabrika);
        using var uye2 = YonetimliIstemciOlustur(fabrika);
        using var vet1 = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1, "Ayşe Kaya", "ayse.asi1@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2, "Kerem Aydın", "kerem.asi1@maviiz.local");
        var veri = await OrtamKurAsync(
            fabrika.Services, "ayse.asi1@maviiz.local", "kerem.asi1@maviiz.local", "elif.asi1@maviiz.local", "mert.asi1@maviiz.local");
        await GirisYapAsync(vet1, "elif.asi1@maviiz.local", TestOrtakParola);

        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            baglam.AsiKayitlari.AddRange(
                new AsiKaydi
                {
                    EvcilHayvanId = veri.CakilId,
                    VeterinerId = veri.Hekim1Id,
                    AsiAdi = "Kuduz Aşısı",
                    UygulamaTarihi = new DateOnly(2026, 1, 15),
                    SonrakiDozTarihi = new DateOnly(2027, 1, 15), // İleri tarih
                    Notlar = "Yıllık rapel"
                },
                new AsiKaydi
                {
                    EvcilHayvanId = veri.CakilId,
                    VeterinerId = veri.Hekim1Id,
                    AsiAdi = "Karma Aşı",
                    UygulamaTarihi = new DateOnly(2026, 9, 10),
                    SonrakiDozTarihi = KlinikBugunu, // Bugün dahil!
                    Notlar = "2. doz bugün"
                },
                new AsiKaydi
                {
                    EvcilHayvanId = veri.CakilId,
                    VeterinerId = veri.Hekim1Id,
                    AsiAdi = "İç Parazit Tek Doz",
                    UygulamaTarihi = new DateOnly(2026, 11, 1),
                    SonrakiDozTarihi = null, // Sonraki doz yok -> yalnız geçmişte yer almalı
                    Notlar = "Tek dozluk uygulama"
                },
                new AsiKaydi
                {
                    EvcilHayvanId = veri.CakilId,
                    VeterinerId = veri.Hekim1Id,
                    AsiAdi = "Eski Karma",
                    UygulamaTarihi = new DateOnly(2025, 10, 1),
                    SonrakiDozTarihi = new DateOnly(2026, 10, 1), // Geçmiş sonraki doz -> takvime girmez
                    Notlar = "Tamamlandı"
                });
            await baglam.SaveChangesAsync();
        }

        // Çalıştır 1 (MVC Detay): Üye Çakıl'ın detay sayfasında yaklaşan dozları ve geçmişi görür.
        var detayHtml = await uye1.GetStringAsync($"/Hayvanlarim/Detay/{veri.CakilId}");
        var bugunKonum = detayHtml.IndexOf("Karma Aşı", StringComparison.Ordinal);
        var ileriKonum = detayHtml.IndexOf("Kuduz Aşısı", StringComparison.Ordinal);
        Assert.True(bugunKonum > 0 && ileriKonum > bugunKonum);
        Assert.Contains("Bugün", detayHtml);
        Assert.Contains("İç Parazit Tek Doz", detayHtml);
        Assert.Contains("Tek doz (yok)", detayHtml);

        // Çalıştır 2 (MCP'ye hazır ortak servis sonucu):
        await using var servisKapsam = fabrika.Services.CreateAsyncScope();
        var baglamOkuma = servisKapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var saatOkuma = servisKapsam.ServiceProvider.GetRequiredService<IKlinikSaatServisi>();
        var uyeServis = new AsiKaydiServisi(
            baglamOkuma,
            new SahteOturumServisi(true, veri.Uye1Id, Roller.Uye),
            saatOkuma);

        var mcpSonuc = await uyeServis.UyeninHayvanAsiTakviminiAdaGoreGetirAsync("çakıl");
        Assert.True(mcpSonuc.BasariliMi);
        var takvim = mcpSonuc.Veri!.Takvim!;

        Assert.Equal(KlinikBugunu, takvim.KlinikBugunu);
        Assert.Equal(4, takvim.GecmisAsilar.Count);
        Assert.Equal(2, takvim.YaklasanDozlar.Count);

        // Yaklaşan dozlar en yakın tarihten (bugün dahil) başlar: 2026-12-10, sonra 2027-01-15.
        Assert.Equal("Karma Aşı", takvim.YaklasanDozlar[0].AsiAdi);
        Assert.Equal(KlinikBugunu, takvim.YaklasanDozlar[0].SonrakiDozTarihi);
        Assert.Equal("Kuduz Aşısı", takvim.YaklasanDozlar[1].AsiAdi);
        Assert.Equal(new DateOnly(2027, 1, 15), takvim.YaklasanDozlar[1].SonrakiDozTarihi);

        // Tek dozlu aşı geçmişte bulunur, yaklaşan dozlarda yer almaz.
        Assert.Contains(takvim.GecmisAsilar, a => a.AsiAdi == "İç Parazit Tek Doz" && a.SonrakiDozTarihi is null);
        Assert.DoesNotContain(takvim.YaklasanDozlar, a => a.AsiAdi == "İç Parazit Tek Doz");
    }

    [Fact]
    public async Task YetkiliHekim_TamamlanmisRandevusuOlanHayvanda_DortCrudIsleminiTamamlar()
    {
        using var fabrika = new YalitilmisAsiFabrikasi();
        using var uye1 = YonetimliIstemciOlustur(fabrika);
        using var uye2 = YonetimliIstemciOlustur(fabrika);
        using var vet1 = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1, "Ayşe Kaya", "ayse.asi2@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2, "Kerem Aydın", "kerem.asi2@maviiz.local");
        var veri = await OrtamKurAsync(
            fabrika.Services, "ayse.asi2@maviiz.local", "kerem.asi2@maviiz.local", "elif.asi2@maviiz.local", "mert.asi2@maviiz.local");
        await GirisYapAsync(vet1, "elif.asi2@maviiz.local", TestOrtakParola);

        // 1. Ekle (Create)
        var ekleToken = await AntiforgeryTokenAlAsync(vet1, "/Asilar/Olustur");
        using var ekleYanit = await vet1.PostAsync("/Asilar/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = ekleToken,
            ["EvcilHayvanId"] = veri.CakilId.ToString(),
            ["AsiAdi"] = "Deneme Kuduz Aşısı",
            ["UygulamaTarihi"] = "2026-12-01",
            ["SonrakiDozTarihi"] = "2027-12-01",
            ["Notlar"] = "Sol arka bacak"
        }));
        Assert.Equal(HttpStatusCode.Redirect, ekleYanit.StatusCode);
        var detayYolu = ekleYanit.Headers.Location!.ToString();
        var asiId = int.Parse(Regex.Match(detayYolu, @"/Detay/(\d+)").Groups[1].Value);

        // 2. Liste ve Detay (Read)
        var listeHtml = await vet1.GetStringAsync("/Asilar");
        Assert.Contains("Deneme Kuduz Aşısı", listeHtml);

        var detayHtml = await vet1.GetStringAsync(detayYolu);
        Assert.Contains("Deneme Kuduz Aşısı", detayHtml);
        Assert.Contains("01.12.2026", detayHtml);
        Assert.Contains("01.12.2027", detayHtml);

        // 3. Düzenle (Update)
        var duzenleToken = await AntiforgeryTokenAlAsync(vet1, $"/Asilar/Duzenle/{asiId}");
        using var duzenleYanit = await vet1.PostAsync($"/Asilar/Duzenle/{asiId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = duzenleToken,
            ["EvcilHayvanId"] = veri.CakilId.ToString(),
            ["AsiAdi"] = "Deneme Kuduz Güncel",
            ["UygulamaTarihi"] = "2026-12-02",
            ["SonrakiDozTarihi"] = "",
            ["Notlar"] = "Tek doza çevrildi"
        }));
        Assert.Equal(HttpStatusCode.Redirect, duzenleYanit.StatusCode);

        var guncelDetayHtml = await vet1.GetStringAsync(detayYolu);
        Assert.Contains("Deneme Kuduz Güncel", guncelDetayHtml);
        Assert.Contains("Tek doz", guncelDetayHtml);

        // 4. Sil (Delete)
        var silToken = await AntiforgeryTokenAlAsync(vet1, $"/Asilar/Sil/{asiId}");
        using var silYanit = await vet1.PostAsync($"/Asilar/Sil/{asiId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = silToken
        }));
        Assert.Equal(HttpStatusCode.Redirect, silYanit.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await vet1.GetAsync(detayYolu)).StatusCode);
    }

    [Fact]
    public async Task TamamlanmisRandevusuOlmayanHekim_VeUye_AsiKaydiYonetemez_AdminYonetebilir()
    {
        using var fabrika = new YalitilmisAsiFabrikasi();
        using var uye1 = YonetimliIstemciOlustur(fabrika);
        using var uye2 = YonetimliIstemciOlustur(fabrika);
        using var vet2 = YonetimliIstemciOlustur(fabrika);
        using var admin = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1, "Ayşe Kaya", "ayse.asi3@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2, "Kerem Aydın", "kerem.asi3@maviiz.local");
        var veri = await OrtamKurAsync(
            fabrika.Services, "ayse.asi3@maviiz.local", "kerem.asi3@maviiz.local", "elif.asi3@maviiz.local", "mert.asi3@maviiz.local");
        await GirisYapAsync(vet2, "mert.asi3@maviiz.local", TestOrtakParola);
        await GirisYapAsync(admin, TestAdminEposta, TestAdminParola);

        // Üye /Asilar yönetim alanına giremez (ErisimEngellendi).
        using var uyeErisim = await uye1.GetAsync("/Asilar");
        Assert.Equal(HttpStatusCode.Redirect, uyeErisim.StatusCode);
        Assert.Contains("/Hesap/ErisimEngellendi", uyeErisim.Headers.Location!.ToString());

        // Vet 2 yalnız Bekliyor randevusuna sahip olduğu Çakıl için ekleme yapamaz (ErisimEngellendi).
        var vet2Token = await AntiforgeryTokenAlAsync(vet2, "/Asilar/Olustur");
        using var vet2Ekleme = await vet2.PostAsync("/Asilar/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = vet2Token,
            ["EvcilHayvanId"] = veri.CakilId.ToString(),
            ["AsiAdi"] = "Yetkisiz Aşı",
            ["UygulamaTarihi"] = "2026-12-10"
        }));
        Assert.Equal(HttpStatusCode.Redirect, vet2Ekleme.StatusCode);
        Assert.Contains("/Hesap/ErisimEngellendi", vet2Ekleme.Headers.Location!.ToString());

        // Admin ise herhangi bir hayvan (tamamlanmış randevusu olmasa da) için ekleyip silebilir.
        var adminToken = await AntiforgeryTokenAlAsync(admin, "/Asilar/Olustur");
        using var adminEkleme = await admin.PostAsync("/Asilar/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = adminToken,
            ["EvcilHayvanId"] = veri.Uye2CakilId.ToString(),
            ["AsiAdi"] = "Lösemi Aşısı",
            ["UygulamaTarihi"] = "2026-12-10",
            ["SonrakiDozTarihi"] = "2027-01-10"
        }));
        Assert.Equal(HttpStatusCode.Redirect, adminEkleme.StatusCode);
        var adminDetayYolu = adminEkleme.Headers.Location!.ToString();
        var adminAsiId = int.Parse(Regex.Match(adminDetayYolu, @"/Detay/(\d+)").Groups[1].Value);

        // Vet 2 Admin'in bu hayvan için eklediği kaydı da okuyup düzenleyemez.
        using var vet2Detay = await vet2.GetAsync(adminDetayYolu);
        Assert.Equal(HttpStatusCode.Redirect, vet2Detay.StatusCode);
        Assert.Contains("/Hesap/ErisimEngellendi", vet2Detay.Headers.Location!.ToString());

        // Admin kaydı silebilir.
        var adminSilToken = await AntiforgeryTokenAlAsync(admin, $"/Asilar/Sil/{adminAsiId}");
        using var adminSil = await admin.PostAsync($"/Asilar/Sil/{adminAsiId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = adminSilToken
        }));
        Assert.Equal(HttpStatusCode.Redirect, adminSil.StatusCode);
    }

    [Fact]
    public async Task TarihVeAlanDogrulamalari_GelecekUygulamaVeHataliSonrakiDozuReddeder()
    {
        using var fabrika = new YalitilmisAsiFabrikasi();
        using var uye1 = YonetimliIstemciOlustur(fabrika);
        using var uye2 = YonetimliIstemciOlustur(fabrika);
        using var vet1 = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1, "Ayşe Kaya", "ayse.asi4@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2, "Kerem Aydın", "kerem.asi4@maviiz.local");
        var veri = await OrtamKurAsync(
            fabrika.Services, "ayse.asi4@maviiz.local", "kerem.asi4@maviiz.local", "elif.asi4@maviiz.local", "mert.asi4@maviiz.local");
        await GirisYapAsync(vet1, "elif.asi4@maviiz.local", TestOrtakParola);

        var token = await AntiforgeryTokenAlAsync(vet1, "/Asilar/Olustur");

        // 1. Gelecek uygulama tarihi (2026-12-11) reddedilir.
        using var gelecekYanit = await vet1.PostAsync("/Asilar/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["EvcilHayvanId"] = veri.CakilId.ToString(),
            ["AsiAdi"] = "Karma Aşı",
            ["UygulamaTarihi"] = "2026-12-11",
            ["SonrakiDozTarihi"] = "2027-01-11"
        }));
        Assert.Equal(HttpStatusCode.OK, gelecekYanit.StatusCode);
        Assert.Contains("uygulama tarihi bugünden ileri bir tarih olamaz", await gelecekYanit.Content.ReadAsStringAsync());

        // 2. Sonraki doz uygulama tarihine eşit veya daha erken olursa reddedilir.
        using var erkenDozYanit = await vet1.PostAsync("/Asilar/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["EvcilHayvanId"] = veri.CakilId.ToString(),
            ["AsiAdi"] = "Karma Aşı",
            ["UygulamaTarihi"] = "2026-12-10",
            ["SonrakiDozTarihi"] = "2026-12-10"
        }));
        Assert.Equal(HttpStatusCode.OK, erkenDozYanit.StatusCode);
        Assert.Contains("uygulama tarihinden sonraki bir gün olmalıdır", await erkenDozYanit.Content.ReadAsStringAsync());

        // 3. Bugün uygulanan ve yarına/geleceğe doz konulan kayıt kabul edilir.
        using var gecerliYanit = await vet1.PostAsync("/Asilar/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["EvcilHayvanId"] = veri.CakilId.ToString(),
            ["AsiAdi"] = "Karma Aşı",
            ["UygulamaTarihi"] = "2026-12-10",
            ["SonrakiDozTarihi"] = "2027-01-10"
        }));
        Assert.Equal(HttpStatusCode.Redirect, gecerliYanit.StatusCode);
    }

    [Fact]
    public async Task AyniUyedeIkiAyniAdliHayvanVarsa_McpAdaGoreSorgu_YalnizOuyedenSecimIster()
    {
        using var fabrika = new YalitilmisAsiFabrikasi();
        using var uye1 = YonetimliIstemciOlustur(fabrika);
        using var uye2 = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye1, "Ayşe Kaya", "ayse.asi5@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2, "Kerem Aydın", "kerem.asi5@maviiz.local");
        var veri = await OrtamKurAsync(
            fabrika.Services, "ayse.asi5@maviiz.local", "kerem.asi5@maviiz.local", "elif.asi5@maviiz.local", "mert.asi5@maviiz.local");

        int ikinciCakilId;
        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var ikinciCakil = new EvcilHayvan
            {
                SahipId = veri.Uye1Id,
                Ad = "Çakıl",
                Tur = "Köpek",
                Irk = "Pug",
                DogumTarihi = new DateOnly(2022, 4, 5),
                KiloKg = 7.2m
            };
            baglam.EvcilHayvanlar.Add(ikinciCakil);
            await baglam.SaveChangesAsync();
            ikinciCakilId = ikinciCakil.Id;

            baglam.AsiKayitlari.Add(new AsiKaydi
            {
                EvcilHayvanId = ikinciCakilId,
                AsiAdi = "Bronşin Aşısı",
                UygulamaTarihi = new DateOnly(2026, 11, 15),
                SonrakiDozTarihi = KlinikBugunu.AddDays(5)
            });
            await baglam.SaveChangesAsync();

            var saatServisi = kapsam.ServiceProvider.GetRequiredService<IKlinikSaatServisi>();
            var servis = new AsiKaydiServisi(
                baglam,
                new SahteOturumServisi(true, veri.Uye1Id, Roller.Uye),
                saatServisi);

            // Ada göre sorguda 1. üyenin iki Çakıl'ı döner; 2. üyenin Çakıl'ı kesinlikle listeye girmez.
            var adaySonucu = await servis.UyeninHayvanAsiTakviminiAdaGoreGetirAsync("Çakıl");
            Assert.True(adaySonucu.BasariliMi);
            Assert.Null(adaySonucu.Veri!.Takvim);
            Assert.Equal(2, adaySonucu.Veri.EslesenAdaylar.Count);
            Assert.DoesNotContain(adaySonucu.Veri.EslesenAdaylar, a => a.Id == veri.Uye2CakilId);

            // Kimlik verilince doğru hayvanın takvimi döner:
            var kimlikSonucu = await servis.UyeninHayvanAsiTakviminiAdaGoreGetirAsync("Çakıl", ikinciCakilId);
            Assert.True(kimlikSonucu.BasariliMi);
            Assert.Single(kimlikSonucu.Veri!.Takvim!.YaklasanDozlar);
            Assert.Equal("Bronşin Aşısı", kimlikSonucu.Veri.Takvim.YaklasanDozlar[0].AsiAdi);
        }
    }
}
