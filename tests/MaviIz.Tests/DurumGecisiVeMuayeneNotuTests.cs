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
/// P11 kapsamında Admin ve atanan veteriner hekimin bekleyen randevuları onaylama/reddetme
/// işlemlerini, reddedilen saatin yeniden serbest kalmasını, ikinci hekimin birinci hekimin
/// randevusunu göremeyip işlem yapamamasını, eşzamanlı onay/ret yarışında yalnız ilk geçerli
/// geçişin işlenmesini, hatalı durum geçişlerinde kullanıcıya sebep gösterilmesini ve tamamlanan
/// randevu muayene notunun hayvan sahibinin geçmişinde okunmasını doğrular.
/// </summary>
public class DurumGecisiVeMuayeneNotuTests
{
    private const string TestAdminEposta = "test.admin@maviiz.local";
    private const string TestAdminParola = "kisa";
    private const string TestOrtakParola = "HekimTest1";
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

    private sealed class YalitilmisMuayeneFabrikasi : WebApplicationFactory<Program>
    {
        public string SqliteDosyaYolu { get; } =
            Path.Combine(Path.GetTempPath(), $"maviiz_muayene_test_{Guid.NewGuid():N}.db");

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

    private sealed record TestOrtamVerisi(
        int MuayeneId,
        int Hekim1Id,
        string Hekim1KullaniciId,
        int Hekim2Id,
        string Hekim2KullaniciId,
        int CakilId,
        int ZeytinId,
        string AdminKullaniciId);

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

    private static async Task<TestOrtamVerisi> OrtamVerisiniHazirlaAsync(
        IServiceProvider hizmetSaglayici,
        string uye1Eposta,
        string hekim1Eposta,
        string hekim2Eposta)
    {
        await using var kapsam = hizmetSaglayici.CreateAsyncScope();
        var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var kullaniciYoneticisi = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();

        var uye1 = (await kullaniciYoneticisi.FindByEmailAsync(uye1Eposta))!;
        var admin = (await kullaniciYoneticisi.FindByEmailAsync(TestAdminEposta))!;

        var hekimHesap1 = new UygulamaKullanicisi
        {
            UserName = hekim1Eposta,
            Email = hekim1Eposta,
            AdSoyad = "Dr. Elif Demir"
        };
        var hekimHesap2 = new UygulamaKullanicisi
        {
            UserName = hekim2Eposta,
            Email = hekim2Eposta,
            AdSoyad = "Dr. Mert Yılmaz"
        };
        Assert.True((await kullaniciYoneticisi.CreateAsync(hekimHesap1, TestOrtakParola)).Succeeded);
        Assert.True((await kullaniciYoneticisi.CreateAsync(hekimHesap2, TestOrtakParola)).Succeeded);
        await kullaniciYoneticisi.AddToRoleAsync(hekimHesap1, Roller.Veteriner);
        await kullaniciYoneticisi.AddToRoleAsync(hekimHesap2, Roller.Veteriner);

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

        baglam.AddRange(
            klinik,
            sabah,
            ogledenSonra,
            muayene,
            hekim1,
            hekim2,
            new VeterinerHizmet { Veteriner = hekim1, Hizmet = muayene },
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
                BaslangicSaati = new TimeOnly(9, 0),
                BitisSaati = new TimeOnly(17, 0)
            },
            cakil,
            zeytin);

        await baglam.SaveChangesAsync();

        return new TestOrtamVerisi(
            muayene.Id,
            hekim1.Id,
            hekimHesap1.Id,
            hekim2.Id,
            hekimHesap2.Id,
            cakil.Id,
            zeytin.Id,
            admin.Id);
    }

    private static async Task<int> RandevuOlusturAsync(
        HttpClient uyeIstemci,
        int hayvanId,
        int hizmetId,
        int hekimId,
        string baslangicSaati)
    {
        var token = await AntiforgeryTokenAlAsync(uyeIstemci, "/Randevularim/Olustur");
        using var yanit = await uyeIstemci.PostAsync("/Randevularim/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["EvcilHayvanId"] = hayvanId.ToString(),
            ["HizmetId"] = hizmetId.ToString(),
            ["KlinikYerelTarihi"] = "2026-12-07",
            ["VeterinerId"] = hekimId.ToString(),
            ["BaslangicSaati"] = baslangicSaati
        }));
        Assert.Equal(HttpStatusCode.Redirect, yanit.StatusCode);
        return int.Parse(Regex.Match(yanit.Headers.Location!.ToString(), @"/Detay/(\d+)").Groups[1].Value);
    }

    [Fact]
    public async Task AdminVeAtanmisHekim_AyriBekleyenRandevulariOnaylarVeReddeder_RetSaatiSerbestBirakir()
    {
        using var fabrika = new YalitilmisMuayeneFabrikasi();
        using var uye = YonetimliIstemciOlustur(fabrika);
        using var admin = YonetimliIstemciOlustur(fabrika);
        using var vet1 = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye, "Ayşe Kaya", "ayse.p11a@maviiz.local");
        var veri = await OrtamVerisiniHazirlaAsync(
            fabrika.Services, "ayse.p11a@maviiz.local", "elif.p11a@maviiz.local", "mert.p11a@maviiz.local");

        await GirisYapAsync(admin, TestAdminEposta, TestAdminParola);
        await GirisYapAsync(vet1, "elif.p11a@maviiz.local", TestOrtakParola);

        var randevu1Id = await RandevuOlusturAsync(uye, veri.CakilId, veri.MuayeneId, veri.Hekim1Id, "10:00");
        var randevu2Id = await RandevuOlusturAsync(uye, veri.ZeytinId, veri.MuayeneId, veri.Hekim1Id, "11:00");

        // 1. Admin bekleyen 1. randevuyu (10:00) onaylar.
        var adminToken = await AntiforgeryTokenAlAsync(admin, "/Admin/Randevular");
        using var adminOnayYanit = await admin.PostAsync($"/Admin/Randevular/{randevu1Id}/Onayla", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = adminToken
        }));
        Assert.Equal(HttpStatusCode.Redirect, adminOnayYanit.StatusCode);

        // 2. Atanmış hekim (Vet 1) bekleyen 2. randevuyu (11:00) reddeder.
        var vetToken = await AntiforgeryTokenAlAsync(vet1, $"/Veteriner/Randevu/{randevu2Id}");
        using var vetRetYanit = await vet1.PostAsync($"/Veteriner/Randevu/{randevu2Id}/Reddet", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = vetToken
        }));
        Assert.Equal(HttpStatusCode.Redirect, vetRetYanit.StatusCode);

        // 3. Veritabanı durumlarını doğrula ve reddedilen 11:00 saatinin yeniden alınabildiğini kanıtla.
        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(RandevuDurumu.Onaylandi, (await baglam.Randevular.AsNoTracking().SingleAsync(r => r.Id == randevu1Id)).Durum);
            Assert.Equal(RandevuDurumu.Reddedildi, (await baglam.Randevular.AsNoTracking().SingleAsync(r => r.Id == randevu2Id)).Durum);
        }

        var yenidenAlinanId = await RandevuOlusturAsync(uye, veri.ZeytinId, veri.MuayeneId, veri.Hekim1Id, "11:00");
        Assert.NotEqual(randevu2Id, yenidenAlinanId);
    }

    [Fact]
    public async Task IkinciHekim_IlkHekiminRandevusunuGoremez_VeOnaylayipTamamlayamaz()
    {
        using var fabrika = new YalitilmisMuayeneFabrikasi();
        using var uye = YonetimliIstemciOlustur(fabrika);
        using var vet2 = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye, "Ayşe Kaya", "ayse.p11b@maviiz.local");
        var veri = await OrtamVerisiniHazirlaAsync(
            fabrika.Services, "ayse.p11b@maviiz.local", "elif.p11b@maviiz.local", "mert.p11b@maviiz.local");

        await GirisYapAsync(vet2, "mert.p11b@maviiz.local", TestOrtakParola);

        // 1. hekime (Elif Demir) Çakıl için randevu oluştur; 2. hekime (Mert Yılmaz) da ayrı bir randevu aç.
        var vet1RandevuId = await RandevuOlusturAsync(uye, veri.CakilId, veri.MuayeneId, veri.Hekim1Id, "10:00");
        var vet2RandevuId = await RandevuOlusturAsync(uye, veri.ZeytinId, veri.MuayeneId, veri.Hekim2Id, "14:00");

        // 2. hekimin paneli yalnız kendi randevusunu gösterir; Çakıl'ın randevusu görünmez.
        var vet2PanelHtml = await vet2.GetStringAsync("/Veteriner");
        Assert.Contains("Zeytin", vet2PanelHtml);
        Assert.DoesNotContain("Çakıl", vet2PanelHtml);

        // 2. hekim 1. hekimin randevu detayını açamaz ve onay/ret/tamamlama/not gönderemez.
        using var detayYanit = await vet2.GetAsync($"/Veteriner/Randevu/{vet1RandevuId}");
        Assert.Equal(HttpStatusCode.Redirect, detayYanit.StatusCode);
        Assert.Contains("/Hesap/ErisimEngellendi", detayYanit.Headers.Location!.ToString());

        var vet2Token = await AntiforgeryTokenAlAsync(vet2, $"/Veteriner/Randevu/{vet2RandevuId}");
        using var onayDenemesi = await vet2.PostAsync($"/Veteriner/Randevu/{vet1RandevuId}/Onayla", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = vet2Token
        }));
        Assert.Equal(HttpStatusCode.Redirect, onayDenemesi.StatusCode);
        Assert.Contains("/Hesap/ErisimEngellendi", onayDenemesi.Headers.Location!.ToString());

        // Servis katmanında doğrudan Vet 2 oturumuyla da Yetkisiz dönmeli ve durum Bekliyor kalmalı.
        await using var kapsam = fabrika.Services.CreateAsyncScope();
        var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var saatServisi = kapsam.ServiceProvider.GetRequiredService<IKlinikSaatServisi>();
        var uygunlukServisi = new RandevuUygunlukServisi(baglam, saatServisi);
        var vet2Servis = new RandevuServisi(
            baglam,
            new SahteOturumServisi(true, veri.Hekim2KullaniciId, Roller.Veteriner),
            saatServisi,
            uygunlukServisi);

        Assert.Equal(IslemDurumu.Yetkisiz, (await vet2Servis.RandevuOnaylaAsync(vet1RandevuId)).Durum);
        Assert.Equal(IslemDurumu.Yetkisiz, (await vet2Servis.RandevuReddetAsync(vet1RandevuId)).Durum);
        Assert.Equal(IslemDurumu.Yetkisiz, (await vet2Servis.RandevuTamamlaAsync(vet1RandevuId)).Durum);
        Assert.Equal(IslemDurumu.Yetkisiz, (await vet2Servis.MuayeneNotuKaydetAsync(
            new MuayeneNotuKaydetIstegi(vet1RandevuId, "Yetkisiz not denemesi", null))).Durum);

        Assert.Equal(RandevuDurumu.Bekliyor, (await baglam.Randevular.AsNoTracking().SingleAsync(r => r.Id == vet1RandevuId)).Durum);
    }

    [Fact]
    public async Task AtanmisHekim_OnayliRandevuyuTamamlar_MuayeneNotuEklerVeDuzenler_UyeHayvanGecmisindeGorur()
    {
        using var fabrika = new YalitilmisMuayeneFabrikasi();
        using var uye = YonetimliIstemciOlustur(fabrika);
        using var uye2 = YonetimliIstemciOlustur(fabrika);
        using var vet1 = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye, "Ayşe Kaya", "ayse.p11c@maviiz.local");
        await UyeKaydetVeOturumAcAsync(uye2, "Kerem Aydın", "kerem.p11c@maviiz.local");
        var veri = await OrtamVerisiniHazirlaAsync(
            fabrika.Services, "ayse.p11c@maviiz.local", "elif.p11c@maviiz.local", "mert.p11c@maviiz.local");

        await GirisYapAsync(vet1, "elif.p11c@maviiz.local", TestOrtakParola);

        var randevuId = await RandevuOlusturAsync(uye, veri.CakilId, veri.MuayeneId, veri.Hekim1Id, "10:00");

        // Onayla -> Tamamla -> Muayene Notu Ekle -> Muayene Notu Düzenle
        var token = await AntiforgeryTokenAlAsync(vet1, $"/Veteriner/Randevu/{randevuId}");
        using (var onay = await vet1.PostAsync($"/Veteriner/Randevu/{randevuId}/Onayla", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token
        })))
        {
            Assert.Equal(HttpStatusCode.Redirect, onay.StatusCode);
        }

        using (var tamamla = await vet1.PostAsync($"/Veteriner/Randevu/{randevuId}/Tamamla", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token
        })))
        {
            Assert.Equal(HttpStatusCode.Redirect, tamamla.StatusCode);
        }

        using (var ilkNot = await vet1.PostAsync($"/Veteriner/Randevu/{randevuId}/MuayeneNotu", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Icerik"] = "İlk muayene bulgusu: hafif kulak hassasiyeti.",
            ["TedaviOnerisi"] = "3 gün damla"
        })))
        {
            Assert.Equal(HttpStatusCode.Redirect, ilkNot.StatusCode);
        }

        using (var guncelNot = await vet1.PostAsync($"/Veteriner/Randevu/{randevuId}/MuayeneNotu", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Icerik"] = "Güncellenen bulgu: genel sağlık durumu çok iyi, kulak temizliği yapıldı.",
            ["TedaviOnerisi"] = "6 ay sonra kontrol önerilir."
        })))
        {
            Assert.Equal(HttpStatusCode.Redirect, guncelNot.StatusCode);
        }

        // Aynı randevuda tek MuayeneNotu kaydı güncellenmiş olmalı:
        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(1, await baglam.MuayeneNotlari.CountAsync(n => n.RandevuId == randevuId));
        }

        // Hayvan sahibi güncellenen notu hem Hayvanlarım Detay geçmişinde hem Randevularım Detay ekranında görür:
        var hayvanGecmisHtml = await uye.GetStringAsync($"/Hayvanlarim/Detay/{veri.CakilId}");
        Assert.Contains("Randevu ve Muayene Geçmişi", hayvanGecmisHtml);
        Assert.Contains("Tamamlandı", hayvanGecmisHtml);
        Assert.Contains("Güncellenen bulgu: genel sağlık durumu çok iyi, kulak temizliği yapıldı.", hayvanGecmisHtml);
        Assert.Contains("6 ay sonra kontrol önerilir.", hayvanGecmisHtml);

        var randevuDetayHtml = await uye.GetStringAsync($"/Randevularim/Detay/{randevuId}");
        Assert.Contains("Tamamlandı", randevuDetayHtml);
        Assert.Contains("Güncellenen bulgu: genel sağlık durumu çok iyi, kulak temizliği yapıldı.", randevuDetayHtml);

        // İkinci üye Çakıl'ın geçmişini görüntüleyemez (HTTP 404).
        Assert.Equal(HttpStatusCode.NotFound, (await uye2.GetAsync($"/Hayvanlarim/Detay/{veri.CakilId}")).StatusCode);
    }

    [Fact]
    public async Task OnayVeRetAyniAndaGonderilirse_YalnizIlkGecerliGecisIslenir_DigeriSebepleReddedilir()
    {
        using var fabrika = new YalitilmisMuayeneFabrikasi();
        using var uye = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye, "Ayşe Kaya", "ayse.p11d@maviiz.local");
        var veri = await OrtamVerisiniHazirlaAsync(
            fabrika.Services, "ayse.p11d@maviiz.local", "elif.p11d@maviiz.local", "mert.p11d@maviiz.local");

        var randevuId = await RandevuOlusturAsync(uye, veri.CakilId, veri.MuayeneId, veri.Hekim1Id, "10:00");

        var secenekler = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite($"Data Source={fabrika.SqliteDosyaYolu}")
            .Options;
        var saatServisi = fabrika.Services.GetRequiredService<IKlinikSaatServisi>();

        await using var adminBaglam = new ApplicationDbContext(secenekler);
        await using var vetBaglam = new ApplicationDbContext(secenekler);

        var adminServis = new RandevuServisi(
            adminBaglam,
            new SahteOturumServisi(true, veri.AdminKullaniciId, Roller.Admin),
            saatServisi,
            new RandevuUygunlukServisi(adminBaglam, saatServisi));

        var vetServis = new RandevuServisi(
            vetBaglam,
            new SahteOturumServisi(true, veri.Hekim1KullaniciId, Roller.Veteriner),
            saatServisi,
            new RandevuUygunlukServisi(vetBaglam, saatServisi));

        using var bariyer = new Barrier(2);

        // Çalıştır: Admin onay ve atanan veteriner ret aynı anda gönderilir.
        var onayGorevi = Task.Run(() =>
        {
            bariyer.SignalAndWait();
            return adminServis.RandevuOnaylaAsync(randevuId);
        });

        var retGorevi = Task.Run(() =>
        {
            bariyer.SignalAndWait();
            return vetServis.RandevuReddetAsync(randevuId);
        });

        var sonuclar = await Task.WhenAll(onayGorevi, retGorevi);

        // Doğrula: Yalnız ilk geçerli geçiş başarılı olur; diğeri açık Türkçe sebeple reddedilir.
        var basarili = Assert.Single(sonuclar, s => s.BasariliMi);
        var reddedilen = Assert.Single(sonuclar, s => !s.BasariliMi);

        Assert.True(basarili.Veri!.Durum is RandevuDurumu.Onaylandi or RandevuDurumu.Reddedildi);
        Assert.Equal(IslemDurumu.Cakisma, reddedilen.Durum);
        Assert.Contains("yalnızca Bekliyor durumundaki randevular", reddedilen.HataMesaji);

        await using var kontrolBaglam = new ApplicationDbContext(secenekler);
        var sonDurum = (await kontrolBaglam.Randevular.AsNoTracking().SingleAsync(r => r.Id == randevuId)).Durum;
        Assert.Equal(basarili.Veri.Durum, sonDurum);
    }

    [Fact]
    public async Task HataliDurumGecisleri_VeYetkisizTamamlama_AcikTurkceSebepleReddedilir()
    {
        using var fabrika = new YalitilmisMuayeneFabrikasi();
        using var uye = YonetimliIstemciOlustur(fabrika);
        using var vet1 = YonetimliIstemciOlustur(fabrika);

        await UyeKaydetVeOturumAcAsync(uye, "Ayşe Kaya", "ayse.p11e@maviiz.local");
        var veri = await OrtamVerisiniHazirlaAsync(
            fabrika.Services, "ayse.p11e@maviiz.local", "elif.p11e@maviiz.local", "mert.p11e@maviiz.local");

        await GirisYapAsync(vet1, "elif.p11e@maviiz.local", TestOrtakParola);

        var randevuId = await RandevuOlusturAsync(uye, veri.CakilId, veri.MuayeneId, veri.Hekim1Id, "10:00");

        // Bekliyor randevuyu MVC üzerinden doğrudan tamamlamaya çalışınca yönlendirme + açıklayıcı hata mesajı gösterilir.
        var token = await AntiforgeryTokenAlAsync(vet1, $"/Veteriner/Randevu/{randevuId}");
        using var erkenTamamlamaYanit = await vet1.PostAsync($"/Veteriner/Randevu/{randevuId}/Tamamla", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token
        }));
        Assert.Equal(HttpStatusCode.Redirect, erkenTamamlamaYanit.StatusCode);

        var detayHtml = await vet1.GetStringAsync($"/Veteriner/Randevu/{randevuId}");
        Assert.Contains("önce onaylanması gerekir", detayHtml);

        // Servis katmanında diğer hatalı geçişler:
        await using var kapsam = fabrika.Services.CreateAsyncScope();
        var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var saatServisi = kapsam.ServiceProvider.GetRequiredService<IKlinikSaatServisi>();

        var vet1Servis = new RandevuServisi(
            baglam,
            new SahteOturumServisi(true, veri.Hekim1KullaniciId, Roller.Veteriner),
            saatServisi,
            new RandevuUygunlukServisi(baglam, saatServisi));

        var adminServis = new RandevuServisi(
            baglam,
            new SahteOturumServisi(true, veri.AdminKullaniciId, Roller.Admin),
            saatServisi,
            new RandevuUygunlukServisi(baglam, saatServisi));

        // Tamamlanmamış randevuya muayene notu yazılamaz.
        var erkenNotSonucu = await vet1Servis.MuayeneNotuKaydetAsync(
            new MuayeneNotuKaydetIstegi(randevuId, "Erken muayene notu", null));
        Assert.Equal(IslemDurumu.GecersizGirdi, erkenNotSonucu.Durum);
        Assert.Contains("Tamamlandı durumundaki", erkenNotSonucu.HataMesaji);

        // Admin tamamlama ve muayene notu yazma yetkisine sahip değildir.
        Assert.Equal(IslemDurumu.Yetkisiz, (await adminServis.RandevuTamamlaAsync(randevuId)).Durum);
        Assert.Equal(IslemDurumu.Yetkisiz, (await adminServis.MuayeneNotuKaydetAsync(
            new MuayeneNotuKaydetIstegi(randevuId, "Admin notu", null))).Durum);

        // Reddedilen randevu sonradan onaylanamaz.
        Assert.True((await adminServis.RandevuReddetAsync(randevuId)).BasariliMi);
        var redSonrasiOnay = await adminServis.RandevuOnaylaAsync(randevuId);
        Assert.Equal(IslemDurumu.Cakisma, redSonrasiOnay.Durum);
        Assert.Contains("Reddedildi", redSonrasiOnay.HataMesaji);
    }
}
