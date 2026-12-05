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
/// Admin panelinde veteriner CRUD işlemlerini, Identity hesabı ile bire-bir (1:0..1) bağlantıyı,
/// farklı uzmanlık/hizmet/müsaitlik atamalarını, hizmet filtresinde yalnız yetkin hekimlerin dönmesini,
/// örtüşen aralıklarda alana özgü hatayı, silme sonrası rol tutarlılığını ve geçmiş korumasını doğrular.
/// </summary>
public class VeterinerYonetimiTests
{
    private const string TestAdminEposta = "test.admin@maviiz.local";
    private const string TestAdminParola = "kisa";

    private sealed class YalitilmisVeterinerFabrikasi : WebApplicationFactory<Program>
    {
        public string SqliteDosyaYolu { get; } =
            Path.Combine(Path.GetTempPath(), $"maviiz_vet_test_{Guid.NewGuid():N}.db");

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
        public string? Eposta => OturumAcikMi ? "sahte@maviiz.local" : null;
        public string ZorunluKullaniciIdGetir() => KullaniciId ?? throw new UnauthorizedAccessException();
        public bool RolundeMi(string rolAdi) => OturumAcikMi && _rol == rolAdi;
    }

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

    private static async Task<(int MuayeneId, int AsiId)> KlinikVeIkiHizmetHazirlaAsync(IServiceProvider hizmetSaglayici)
    {
        await using var kapsam = hizmetSaglayici.CreateAsyncScope();
        var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var klinik = new Klinik { Ad = "Mavi İz Veteriner Kliniği", SaatDilimi = "Europe/Istanbul" };
        var muayene = new Hizmet { Klinik = klinik, Ad = "Genel Muayene", SureDakika = 30, UcretKurus = 60_000 };
        var asi = new Hizmet { Klinik = klinik, Ad = "Aşı Uygulaması", SureDakika = 15, UcretKurus = 35_000 };

        baglam.AddRange(klinik, muayene, asi);
        await baglam.SaveChangesAsync();

        return (muayene.Id, asi.Id);
    }

    /// <summary>
    /// İki kurgusal hekime farklı uzmanlıklar, hizmetler (Vet 1: Muayene + Aşı, Vet 2: yalnız Muayene)
    /// ve kısmen farklı çalışma aralıkları atanabildiğini; detay ekranında bunların doğru görüntülendiğini
    /// ve seçilen hizmete göre filtrede yalnız o hizmeti verebilen hekimin döndüğünü doğrular.
    /// </summary>
    [Fact]
    public async Task Admin_IkiHekimeFarkliUzmanlikHizmetVeSaatAtar_VeHizmetFiltresiYalnizYetkinHekimiGetirir()
    {
        // Düzenle (Arrange):
        using var fabrika = new YalitilmisVeterinerFabrikasi();
        using var istemci = fabrika.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        await AdminOlarakGirisYapAsync(istemci);
        var (muayeneId, asiId) = await KlinikVeIkiHizmetHazirlaAsync(fabrika.Services);

        // Çalıştır 1: Birinci hekime hem Muayene hem Aşı ata (Küçük Hayvan, Cerrahi)
        var token1 = await AntiforgeryTokenAlAsync(istemci, "/Admin/Veterinerler/Olustur");
        using var yanit1 = await istemci.PostAsync("/Admin/Veterinerler/Olustur", new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", token1),
            new("AdSoyad", "Vet. Hek. Elif Demir"),
            new("Unvan", "Uzman Veteriner Hekim"),
            new("YeniHesapEposta", "elif.demir@maviiz.local"),
            new("YeniHesapParola", "Hekim123"),
            new("YeniUzmanliklar", "Küçük Hayvan, Cerrahi"),
            new("SeciliHizmetIdleri", muayeneId.ToString()),
            new("SeciliHizmetIdleri", asiId.ToString())
        }));
        Assert.Equal(HttpStatusCode.Redirect, yanit1.StatusCode);
        var detayYolu1 = yanit1.Headers.Location!.ToString();

        // Çalıştır 2: İkinci hekime yalnız Muayene ata (Dermatoloji)
        var token2 = await AntiforgeryTokenAlAsync(istemci, "/Admin/Veterinerler/Olustur");
        using var yanit2 = await istemci.PostAsync("/Admin/Veterinerler/Olustur", new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", token2),
            new("AdSoyad", "Vet. Hek. Mert Yılmaz"),
            new("Unvan", "Veteriner Hekim"),
            new("YeniHesapEposta", "mert.yilmaz@maviiz.local"),
            new("YeniHesapParola", "Hekim123"),
            new("YeniUzmanliklar", "Dermatoloji"),
            new("SeciliHizmetIdleri", muayeneId.ToString())
        }));
        Assert.Equal(HttpStatusCode.Redirect, yanit2.StatusCode);
        var detayYolu2 = yanit2.Headers.Location!.ToString();

        var vet1Id = int.Parse(detayYolu1.Split('/').Last());
        var vet2Id = int.Parse(detayYolu2.Split('/').Last());

        // Çalıştır 3: Vet 1 için birden fazla çalışma aralığı (Pzt 09-12, 13-17, Sal 09-12),
        // Vet 2 için kısmen farklı aralıklar (Pzt 13-17, Çar 09-12) ekle
        foreach (var (vetId, gun, bas, bit) in new[]
                 {
                     (vet1Id, DayOfWeek.Monday, "09:00", "12:00"),
                     (vet1Id, DayOfWeek.Monday, "13:00", "17:00"),
                     (vet1Id, DayOfWeek.Tuesday, "09:00", "12:00"),
                     (vet2Id, DayOfWeek.Monday, "13:00", "17:00"),
                     (vet2Id, DayOfWeek.Wednesday, "09:00", "12:00")
                 })
        {
            var mToken = await AntiforgeryTokenAlAsync(istemci, $"/Admin/Veterinerler/Detay/{vetId}");
            using var mYanit = await istemci.PostAsync("/Admin/Veterinerler/MusaitlikEkle", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = mToken,
                ["VeterinerId"] = vetId.ToString(),
                ["Gun"] = ((int)gun).ToString(),
                ["BaslangicSaati"] = bas,
                ["BitisSaati"] = bit
            }));
            Assert.Equal(HttpStatusCode.Redirect, mYanit.StatusCode);
        }

        // Doğrula (Assert):
        var detayHtml1 = await istemci.GetStringAsync(detayYolu1);
        Assert.Contains("Küçük Hayvan", detayHtml1);
        Assert.Contains("Cerrahi", detayHtml1);
        Assert.Contains("Genel Muayene", detayHtml1);
        Assert.Contains("Aşı Uygulaması", detayHtml1);
        Assert.Contains("09:00–12:00", detayHtml1);
        Assert.Contains("13:00–17:00", detayHtml1);

        var detayHtml2 = await istemci.GetStringAsync(detayYolu2);
        Assert.Contains("Dermatoloji", detayHtml2);
        Assert.Contains("Genel Muayene", detayHtml2);
        Assert.Contains("13:00–17:00", detayHtml2);

        // Hizmet filtresi: Aşı Uygulaması için yalnız Elif Demir görünmeli; Genel Muayene için ikisi de.
        var asiFiltreHtml = await istemci.GetStringAsync($"/Admin/Veterinerler?hizmetId={asiId}");
        Assert.Contains("Vet. Hek. Elif Demir", asiFiltreHtml);
        Assert.DoesNotContain("Vet. Hek. Mert Yılmaz", asiFiltreHtml);

        var muayeneFiltreHtml = await istemci.GetStringAsync($"/Admin/Veterinerler?hizmetId={muayeneId}");
        Assert.Contains("Vet. Hek. Elif Demir", muayeneFiltreHtml);
        Assert.Contains("Vet. Hek. Mert Yılmaz", muayeneFiltreHtml);

        await using var kapsam = fabrika.Services.CreateAsyncScope();
        var kullaniciYoneticisi = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();
        var servis = kapsam.ServiceProvider.GetRequiredService<IVeterinerYonetimServisi>();

        var elifHesap = await kullaniciYoneticisi.FindByEmailAsync("elif.demir@maviiz.local");
        var mertHesap = await kullaniciYoneticisi.FindByEmailAsync("mert.yilmaz@maviiz.local");
        Assert.NotNull(elifHesap);
        Assert.NotNull(mertHesap);
        Assert.True(await kullaniciYoneticisi.IsInRoleAsync(elifHesap, Roller.Veteriner));
        Assert.True(await kullaniciYoneticisi.IsInRoleAsync(mertHesap, Roller.Veteriner));

        var asiHekimleri = await servis.HizmeteGoreVeterinerleriGetirAsync(asiId);
        var tekHekim = Assert.Single(asiHekimleri);
        Assert.Equal("Vet. Hek. Elif Demir", tekHekim.AdSoyad);
    }

    /// <summary>
    /// Bir Identity hesabı ile veteriner profilinin bire-bir (1:0..1) ilişkili olduğunu ve
    /// zaten profili bulunan aynı hesaba ikinci bir veteriner profili bağlanamadığını doğrular.
    /// </summary>
    [Fact]
    public async Task HesapIleVeterinerProfili_BireBirBaglidir_VeAyniHesabaIkinciProfilReddedilir()
    {
        // Düzenle (Arrange):
        using var fabrika = new YalitilmisVeterinerFabrikasi();
        using var istemci = fabrika.CreateClient();
        var (muayeneId, _) = await KlinikVeIkiHizmetHazirlaAsync(fabrika.Services);

        await using var kapsam = fabrika.Services.CreateAsyncScope();
        var kullaniciYoneticisi = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();
        var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var hesap = new UygulamaKullanicisi { UserName = "tekil@maviiz.local", Email = "tekil@maviiz.local", AdSoyad = "Tekil Hesap" };
        Assert.True((await kullaniciYoneticisi.CreateAsync(hesap, "Guclu123")).Succeeded);

        var adminOturum = new SahteOturumServisi(true, "admin-id", Roller.Admin);
        var servis = new VeterinerYonetimServisi(baglam, kullaniciYoneticisi, adminOturum);

        // Çalıştır (Act):
        var ilkSonuc = await servis.VeterinerOlusturAsync(new VeterinerOlusturmaIstegi(
            "Birinci Profil", "Vet. Hek.", null, hesap.Id, null, null, [], null, [muayeneId]));
        var ikinciSonuc = await servis.VeterinerOlusturAsync(new VeterinerOlusturmaIstegi(
            "İkinci Profil Denemesi", "Vet. Hek.", null, hesap.Id, null, null, [], null, [muayeneId]));

        // Doğrula (Assert):
        Assert.True(ilkSonuc.BasariliMi);
        Assert.Equal(IslemDurumu.Cakisma, ikinciSonuc.Durum);
        Assert.Equal("MevcutKullaniciId", ikinciSonuc.AlanAdi);
        Assert.Single(await baglam.Veterinerler.Where(v => v.KullaniciId == hesap.Id).ToListAsync());
    }

    /// <summary>
    /// Aynı hekimin mevcut 09.00–12.00 aralığıyla örtüşen 11.30–14.00 aralığında doğrudan
    /// <c>BaslangicSaati</c> alanına özgü hata, bitişi başlangıçtan erken 15.00–13.00 aralığında ise
    /// <c>BitisSaati</c> alanına özgü hata gösterildiğini; bitişik 12.00–13.00 aralığının ise
    /// kabul edildiğini doğrular.
    /// </summary>
    [Fact]
    public async Task AyniHekiminOrtusenVeTersMusaitlikAraliklari_AlanaOzguHataIleReddedilir()
    {
        // Düzenle (Arrange):
        using var fabrika = new YalitilmisVeterinerFabrikasi();
        using var istemci = fabrika.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        await AdminOlarakGirisYapAsync(istemci);
        var (muayeneId, _) = await KlinikVeIkiHizmetHazirlaAsync(fabrika.Services);

        var olusturToken = await AntiforgeryTokenAlAsync(istemci, "/Admin/Veterinerler/Olustur");
        using var olusturYanit = await istemci.PostAsync("/Admin/Veterinerler/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = olusturToken,
            ["AdSoyad"] = "Vet. Hek. Selin Ak",
            ["YeniHesapEposta"] = "selin.ak@maviiz.local",
            ["YeniHesapParola"] = "Hekim123",
            ["SeciliHizmetIdleri"] = muayeneId.ToString()
        }));
        var vetId = int.Parse(olusturYanit.Headers.Location!.ToString().Split('/').Last());

        var mToken1 = await AntiforgeryTokenAlAsync(istemci, $"/Admin/Veterinerler/Detay/{vetId}");
        using var mYanit1 = await istemci.PostAsync("/Admin/Veterinerler/MusaitlikEkle", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = mToken1,
            ["VeterinerId"] = vetId.ToString(),
            ["Gun"] = ((int)DayOfWeek.Monday).ToString(),
            ["BaslangicSaati"] = "09:00",
            ["BitisSaati"] = "12:00"
        }));
        Assert.Equal(HttpStatusCode.Redirect, mYanit1.StatusCode);

        // Çalıştır 1 (Örtüşen aralık: 11:30–14:00 -> BaslangicSaati alanında hata):
        var mToken2 = await AntiforgeryTokenAlAsync(istemci, $"/Admin/Veterinerler/Detay/{vetId}");
        using var ortusenYanit = await istemci.PostAsync("/Admin/Veterinerler/MusaitlikEkle", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = mToken2,
            ["VeterinerId"] = vetId.ToString(),
            ["Gun"] = ((int)DayOfWeek.Monday).ToString(),
            ["BaslangicSaati"] = "11:30",
            ["BitisSaati"] = "14:00"
        }));
        var ortusenGovde = await ortusenYanit.Content.ReadAsStringAsync();

        // Çalıştır 2 (Ters aralık: 15:00–13:00 -> BitisSaati alanında hata):
        var mToken3 = await AntiforgeryTokenAlAsync(istemci, $"/Admin/Veterinerler/Detay/{vetId}");
        using var tersYanit = await istemci.PostAsync("/Admin/Veterinerler/MusaitlikEkle", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = mToken3,
            ["VeterinerId"] = vetId.ToString(),
            ["Gun"] = ((int)DayOfWeek.Monday).ToString(),
            ["BaslangicSaati"] = "15:00",
            ["BitisSaati"] = "13:00"
        }));
        var tersGovde = await tersYanit.Content.ReadAsStringAsync();

        // Çalıştır 3 (Bitişik aralık: 12:00–13:00 -> kabul edilmeli):
        var mToken4 = await AntiforgeryTokenAlAsync(istemci, $"/Admin/Veterinerler/Detay/{vetId}");
        using var bitisikYanit = await istemci.PostAsync("/Admin/Veterinerler/MusaitlikEkle", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = mToken4,
            ["VeterinerId"] = vetId.ToString(),
            ["Gun"] = ((int)DayOfWeek.Monday).ToString(),
            ["BaslangicSaati"] = "12:00",
            ["BitisSaati"] = "13:00"
        }));

        // Doğrula (Assert):
        Assert.Equal(HttpStatusCode.OK, ortusenYanit.StatusCode);
        Assert.Matches("data-valmsg-for=\"BaslangicSaati\"[^>]*>[^<]*örtüşüyor", ortusenGovde);

        Assert.Equal(HttpStatusCode.OK, tersYanit.StatusCode);
        Assert.Matches("data-valmsg-for=\"BitisSaati\"[^>]*>[^<]*Bitiş saati başlangıç saatinden sonra olmalıdır", tersGovde);

        Assert.Equal(HttpStatusCode.Redirect, bitisikYanit.StatusCode);
    }

    /// <summary>
    /// Kullanılmayan bir hekim için ekle–detay–düzenle–sil akışının tamamlandığını ve silme
    /// sonrasında hesaptaki <c>Veteriner</c> rolünün kaldırıldığını; buna karşılık randevu geçmişi
    /// bulunan hekimin silinmesinin engellenip geçmişinin korunduğunu doğrular.
    /// </summary>
    [Fact]
    public async Task KullanilmayanHekim_TamCrudIleSilinirVeRolTutarliligiSaglanir_RandevuluHekimKorunur()
    {
        // Düzenle (Arrange):
        using var fabrika = new YalitilmisVeterinerFabrikasi();
        using var istemci = fabrika.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        await AdminOlarakGirisYapAsync(istemci);
        var (muayeneId, asiId) = await KlinikVeIkiHizmetHazirlaAsync(fabrika.Services);

        // Çalıştır 1: Bağımsız deneme hekimi için Ekle -> Detay -> Düzenle -> Sil
        var olusturToken = await AntiforgeryTokenAlAsync(istemci, "/Admin/Veterinerler/Olustur");
        using var olusturYanit = await istemci.PostAsync("/Admin/Veterinerler/Olustur", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = olusturToken,
            ["AdSoyad"] = "Deneme Hekimi",
            ["Unvan"] = "Vet. Hek.",
            ["YeniHesapEposta"] = "deneme.hekim@maviiz.local",
            ["YeniHesapParola"] = "Hekim123",
            ["YeniUzmanliklar"] = "Egzotik Hayvan",
            ["SeciliHizmetIdleri"] = muayeneId.ToString()
        }));
        Assert.Equal(HttpStatusCode.Redirect, olusturYanit.StatusCode);
        var denemeVetId = int.Parse(olusturYanit.Headers.Location!.ToString().Split('/').Last());

        var detayHtml = await istemci.GetStringAsync($"/Admin/Veterinerler/Detay/{denemeVetId}");
        Assert.Contains("Deneme Hekimi", detayHtml);

        var duzToken = await AntiforgeryTokenAlAsync(istemci, $"/Admin/Veterinerler/Duzenle/{denemeVetId}");
        using var duzYanit = await istemci.PostAsync($"/Admin/Veterinerler/Duzenle/{denemeVetId}", new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", duzToken),
            new("Id", denemeVetId.ToString()),
            new("AdSoyad", "Deneme Hekimi Güncel"),
            new("Unvan", "Uzman Vet. Hek."),
            new("SeciliHizmetIdleri", asiId.ToString())
        }));
        Assert.Equal(HttpStatusCode.Redirect, duzYanit.StatusCode);

        var silToken = await AntiforgeryTokenAlAsync(istemci, $"/Admin/Veterinerler/Sil/{denemeVetId}");
        using var silYanit = await istemci.PostAsync($"/Admin/Veterinerler/Sil/{denemeVetId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = silToken
        }));
        Assert.Equal(HttpStatusCode.Redirect, silYanit.StatusCode);

        // Doğrula 1: Profil silindi ve bağlı hesaptan Veteriner rolü kaldırıldı (Üye rolü kaldı).
        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var kullaniciYoneticisi = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();

            Assert.Null(await baglam.Veterinerler.FindAsync(denemeVetId));
            var eskiHekimHesabi = await kullaniciYoneticisi.FindByEmailAsync("deneme.hekim@maviiz.local");
            Assert.NotNull(eskiHekimHesabi);
            Assert.False(await kullaniciYoneticisi.IsInRoleAsync(eskiHekimHesabi, Roller.Veteriner));
            Assert.True(await kullaniciYoneticisi.IsInRoleAsync(eskiHekimHesabi, Roller.Uye));
        }

        // Düzenle 2 & Çalıştır 2: Randevu geçmişi bulunan hekim silinemez.
        int randevuluVetId;
        await using (var kapsam2 = fabrika.Services.CreateAsyncScope())
        {
            var baglam2 = kapsam2.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var kullaniciYoneticisi2 = kapsam2.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();
            var klinikId = (await baglam2.Klinikler.FirstAsync()).Id;

            var uye = new UygulamaKullanicisi { UserName = "sahip.vet@maviiz.local", Email = "sahip.vet@maviiz.local", AdSoyad = "Sahip" };
            var hekimHesap = new UygulamaKullanicisi { UserName = "gecmis.hekim@maviiz.local", Email = "gecmis.hekim@maviiz.local", AdSoyad = "Geçmişli Hekim" };
            Assert.True((await kullaniciYoneticisi2.CreateAsync(uye, "Guclu123")).Succeeded);
            Assert.True((await kullaniciYoneticisi2.CreateAsync(hekimHesap, "Hekim123")).Succeeded);
            await kullaniciYoneticisi2.AddToRoleAsync(hekimHesap, Roller.Veteriner);

            var vet = new Veteriner { KlinikId = klinikId, KullaniciId = hekimHesap.Id, AdSoyad = "Geçmişli Hekim" };
            var hayvan = new EvcilHayvan
            {
                SahipId = uye.Id,
                Ad = "Çakıl",
                Tur = "Kedi",
                Irk = "Tekir",
                DogumTarihi = new DateOnly(2023, 5, 10),
                KiloKg = 4.5m
            };
            var randevu = new Randevu
            {
                EvcilHayvan = hayvan,
                HizmetId = muayeneId,
                Veteriner = vet,
                BaslangicUtc = new DateTime(2026, 12, 1, 7, 0, 0, DateTimeKind.Utc),
                BitisUtc = new DateTime(2026, 12, 1, 7, 30, 0, DateTimeKind.Utc),
                Durum = RandevuDurumu.Tamamlandi,
                GecerliSureDakika = 30,
                GecerliUcretKurus = 60_000,
                OlusturmaTarihiUtc = new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc)
            };
            baglam2.AddRange(vet, hayvan, randevu);
            await baglam2.SaveChangesAsync();
            randevuluVetId = vet.Id;
        }

        var korumaToken = await AntiforgeryTokenAlAsync(istemci, $"/Admin/Veterinerler/Sil/{randevuluVetId}");
        using var korumaYanit = await istemci.PostAsync($"/Admin/Veterinerler/Sil/{randevuluVetId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = korumaToken
        }));
        var korumaGovde = await korumaYanit.Content.ReadAsStringAsync();

        // Doğrula 2:
        Assert.Equal(HttpStatusCode.OK, korumaYanit.StatusCode);
        Assert.Contains("geçmiş veya aktif randevu/aşı kayıtları bulunduğu için profili silinemez", korumaGovde);

        await using var kapsamSon = fabrika.Services.CreateAsyncScope();
        var baglamSon = kapsamSon.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.NotNull(await baglamSon.Veterinerler.FindAsync(randevuluVetId));
    }

    /// <summary>
    /// Doğrudan <see cref="VeterinerYonetimServisi"/> çağrıldığında Admin olmayan oturumların
    /// yazma ve silme işlemlerinde <see cref="IslemDurumu.Yetkisiz"/> aldığını doğrular.
    /// </summary>
    [Fact]
    public async Task VeterinerServisi_AdminOlmayanOturumlariReddeder()
    {
        // Düzenle (Arrange):
        var dosyaYolu = Path.Combine(Path.GetTempPath(), $"maviiz_vet_rol_{Guid.NewGuid():N}.db");
        var secenekler = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite($"Data Source={dosyaYolu}")
            .Options;

        try
        {
            var servisler = new ServiceCollection();
            servisler.AddLogging();
            servisler.AddDbContext<ApplicationDbContext>(o => o.UseSqlite($"Data Source={dosyaYolu}"));
            servisler.AddIdentityCore<UygulamaKullanicisi>()
                .AddRoles<IdentityRole>()
                .AddEntityFrameworkStores<ApplicationDbContext>();

            await using var saglayici = servisler.BuildServiceProvider();
            await using var kapsam = saglayici.CreateAsyncScope();
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await baglam.Database.MigrateAsync();

            var kullaniciYoneticisi = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();
            var veterinerServisi = new VeterinerYonetimServisi(
                baglam,
                kullaniciYoneticisi,
                new SahteOturumServisi(true, "vet-1", Roller.Veteriner));

            // Çalıştır (Act):
            var olusturSonuc = await veterinerServisi.VeterinerOlusturAsync(
                new VeterinerOlusturmaIstegi("Yetkisiz Hekim", null, null, null, "y@maviiz.local", "Hekim123", [], null, []));
            var musaitlikSonuc = await veterinerServisi.MusaitlikEkleAsync(1, DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(12, 0));
            var silSonuc = await veterinerServisi.VeterinerSilAsync(1);

            // Doğrula (Assert):
            Assert.Equal(IslemDurumu.Yetkisiz, olusturSonuc.Durum);
            Assert.Equal(IslemDurumu.Yetkisiz, musaitlikSonuc.Durum);
            Assert.Equal(IslemDurumu.Yetkisiz, silSonuc.Durum);
            Assert.Empty(await baglam.Veterinerler.ToListAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var ek in new[] { "", "-wal", "-shm" })
            {
                var yol = dosyaYolu + ek;
                if (File.Exists(yol))
                {
                    File.Delete(yol);
                }
            }
        }
    }
}
