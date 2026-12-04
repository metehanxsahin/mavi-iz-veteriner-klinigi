using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Security;

namespace MaviIz.Tests;

/// <summary>
/// ASP.NET Core Identity kayıt, giriş, çıkış, rol tabanlı yönetim paneli koruması,
/// normal üyelik parola politikası ve tekrar çalıştırılabilir başlangıç kurulumunu
/// gerçek HTTP istekleri ve geçici SQLite veritabanı üzerinde doğrulayan testler.
/// </summary>
public class KimlikVeYetkiTests
{
    private const string TestDemoAdminEposta = "test.admin@maviiz.local";
    private const string TestDemoKisaParola = "kisa";

    /// <summary>
    /// Her test için yalıtılmış geçici bir SQLite dosyası ve bellek içi demo admin yapılandırması
    /// (gerçek geliştirici gizli deposundan bağımsız) sunan test sunucusu fabrikası.
    /// </summary>
    private sealed class YalitilmisUygulamaFabrikasi : WebApplicationFactory<Program>
    {
        public string SqliteDosyaYolu { get; } =
            Path.Combine(Path.GetTempPath(), $"maviiz_kimlik_test_{Guid.NewGuid():N}.db");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configBuilder) =>
            {
                // Gerçek yerel user-secrets değerlerinin testleri etkilememesi için en son katmana
                // yalnız test ortamına ait yapay bağlantı dizesi ve demo admin bilgileri yazılır.
                configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = $"Data Source={SqliteDosyaYolu}",
                    ["DemoAdmin:Email"] = TestDemoAdminEposta,
                    ["DemoAdmin:Password"] = TestDemoKisaParola,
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

    private static async Task<string> AntiforgeryTokenAlAsync(HttpClient istemci, string formYolu)
    {
        var html = await istemci.GetStringAsync(formYolu);
        var eslesme = Regex.Match(
            html,
            "<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"",
            RegexOptions.IgnoreCase);

        Assert.True(eslesme.Success, $"'{formYolu}' sayfasında __RequestVerificationToken bulunamadı.");
        return WebUtility.HtmlDecode(eslesme.Groups[1].Value);
    }

    /// <summary>
    /// İlk oluşturmada <c>PasswordHasher</c> ile eklenen yerel demo yöneticisinin kısa parolasıyla
    /// giriş yapabildiğini, <c>/Admin</c> ekranını HTTP 200 ile açtığını ve çıkış yaptıktan sonra
    /// yeniden giriş sayfasına yönlendirildiğini doğrular.
    /// </summary>
    [Fact]
    public async Task DemoAdmin_KisaParolaIleGirisYapar_VeYonetimPanelineErisir()
    {
        // Düzenle (Arrange):
        // Çerezleri koruyan ve yönlendirmeleri kendimizin izleyebileceği bir istemci oluşturulur.
        using var fabrika = new YalitilmisUygulamaFabrikasi();
        using var istemci = fabrika.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        // Çalıştır 1 (Act - Giriş):
        var girisToken = await AntiforgeryTokenAlAsync(istemci, "/Hesap/Giris");
        using var girisYaniti = await istemci.PostAsync("/Hesap/Giris", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = girisToken,
            ["Eposta"] = TestDemoAdminEposta,
            ["Parola"] = TestDemoKisaParola
        }));

        // Doğrula 1: Giriş başarılı olup ana sayfaya yönlendirmeli ve /Admin 200 dönmelidir.
        Assert.Equal(HttpStatusCode.Redirect, girisYaniti.StatusCode);

        using var adminYaniti = await istemci.GetAsync("/Admin");
        var adminHtml = await adminYaniti.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, adminYaniti.StatusCode);
        Assert.Contains("Yönetim Paneli", adminHtml);
        Assert.Contains(TestDemoAdminEposta, adminHtml);

        // Çalıştır 2 & Doğrula 2 (Act & Assert - Çıkış):
        var cikisToken = Regex.Match(
            adminHtml,
            "action=\"/Hesap/Cikis\"[^>]*>.*?name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"",
            RegexOptions.Singleline | RegexOptions.IgnoreCase);
        Assert.True(cikisToken.Success, "Üst menüde çıkış formu antiforgery belirteci bulunamadı.");

        using var cikisYaniti = await istemci.PostAsync("/Hesap/Cikis", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(cikisToken.Groups[1].Value)
        }));
        Assert.Equal(HttpStatusCode.Redirect, cikisYaniti.StatusCode);

        using var cikisSonrasiAdmin = await istemci.GetAsync("/Admin");
        Assert.Equal(HttpStatusCode.Redirect, cikisSonrasiAdmin.StatusCode);
        Assert.Contains("/Hesap/Giris", cikisSonrasiAdmin.Headers.Location?.ToString());
    }

    /// <summary>
    /// Açık üyelik formuna dışarıdan fazladan <c>Rol=Admin</c> alanı eklense bile sunucunun
    /// yeni kullanıcıya yalnız <see cref="Roller.Uye"/> rolünü verdiğini ve <c>/Admin</c> isteğinin
    /// HTTP 403 Erişim Engellendi ile reddedildiğini doğrular.
    /// </summary>
    [Fact]
    public async Task AcikUyelik_YalnizUyeRoluVerir_VeYonetimAlaniReddedilir()
    {
        // Düzenle (Arrange):
        using var fabrika = new YalitilmisUygulamaFabrikasi();
        using var istemci = fabrika.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        const string yeniUyeEposta = "deniz.kaya@maviiz.local";
        var token = await AntiforgeryTokenAlAsync(istemci, "/Hesap/Kayit");

        // Çalıştır (Act):
        // Kötü niyetli veya manipüle edilmiş bir istemciyi simüle etmek için gövdeye Rol=Admin eklenir.
        using var kayitYaniti = await istemci.PostAsync("/Hesap/Kayit", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["AdSoyad"] = "Deniz Kaya",
            ["Eposta"] = yeniUyeEposta,
            ["Parola"] = "Guclu123",
            ["ParolaTekrar"] = "Guclu123",
            ["Rol"] = Roller.Admin
        }));

        // Doğrula (Assert):
        if (kayitYaniti.StatusCode != HttpStatusCode.Redirect)
        {
            var hataGovdesi = await kayitYaniti.Content.ReadAsStringAsync();
            Assert.Fail($"302 bekleniyordu, {kayitYaniti.StatusCode} geldi. Gövde: {hataGovdesi}");
        }

        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var kullaniciYoneticisi = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();
            var uye = await kullaniciYoneticisi.FindByEmailAsync(yeniUyeEposta);
            Assert.NotNull(uye);
            var roller = await kullaniciYoneticisi.GetRolesAsync(uye);
            Assert.Equal([Roller.Uye], roller);
        }

        // Oturumu açık Üye kullanıcısı /Admin sayfasını isterse /Hesap/ErisimEngellendi -> 403 almalıdır.
        using var yetkisizAdminIstegi = await istemci.GetAsync("/Admin");
        Assert.Equal(HttpStatusCode.Redirect, yetkisizAdminIstegi.StatusCode);
        var yonlendirmeHedefi = yetkisizAdminIstegi.Headers.Location?.ToString();
        Assert.Contains("/Hesap/ErisimEngellendi", yonlendirmeHedefi);

        using var erisimEngellendiSayfasi = await istemci.GetAsync(yonlendirmeHedefi!);
        Assert.Equal(HttpStatusCode.Forbidden, erisimEngellendiSayfasi.StatusCode);
    }

    /// <summary>
    /// Demo yöneticisi için kullanılan aynı kısa parolanın normal üyelik kayıt formunda
    /// Identity parola politikası tarafından reddedildiğini doğrular.
    /// </summary>
    [Fact]
    public async Task NormalUyelikFormu_AyniKisaParolayiReddeder()
    {
        // Düzenle (Arrange):
        using var fabrika = new YalitilmisUygulamaFabrikasi();
        using var istemci = fabrika.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        const string reddedilecekEposta = "zayif.parola@maviiz.local";
        var token = await AntiforgeryTokenAlAsync(istemci, "/Hesap/Kayit");

        // Çalıştır (Act):
        using var yanit = await istemci.PostAsync("/Hesap/Kayit", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["AdSoyad"] = "Kısa Parola Denemesi",
            ["Eposta"] = reddedilecekEposta,
            ["Parola"] = TestDemoKisaParola,
            ["ParolaTekrar"] = TestDemoKisaParola
        }));
        var govde = await yanit.Content.ReadAsStringAsync();

        // Doğrula (Assert):
        // Yönlendirme yapılmamalı, form Türkçe hata mesajıyla geri dönmeli ve kullanıcı kaydedilmemelidir.
        Assert.Equal(HttpStatusCode.OK, yanit.StatusCode);
        Assert.Contains("en az 6 karakter", govde);

        await using var kapsam = fabrika.Services.CreateAsyncScope();
        var kullaniciYoneticisi = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();
        Assert.Null(await kullaniciYoneticisi.FindByEmailAsync(reddedilecekEposta));
    }

    /// <summary>
    /// İki ardışık başlatmada üç rolün ve demo admin hesabının çoğalmadan tek kaldığını,
    /// ayrıca demo e-postayla zaten kayıtlı normal bir üyenin kendiliğinden Admin rolüne
    /// yükseltilmediğini doğrular.
    /// </summary>
    [Fact]
    public async Task IkiYenidenBaslatmada_RollerVeDemoAdminTekKalir_VeMevcutUyeYukseltilmez()
    {
        // Düzenle & Çalıştır 1:
        // İlk başlatma fabrika ayağa kalkarken çalışır; ardından UygulaAsync ikinci kez çalıştırılır.
        using var fabrika = new YalitilmisUygulamaFabrikasi();
        _ = fabrika.CreateClient();

        var ortam = fabrika.Services.GetRequiredService<IHostEnvironment>();
        var yapilandirma = fabrika.Services.GetRequiredService<IConfiguration>();
        await KimlikBaslangicVerisi.UygulaAsync(fabrika.Services, ortam, yapilandirma);

        await using (var kapsam = fabrika.Services.CreateAsyncScope())
        {
            var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var rolSayisi = await baglam.Roles.CountAsync();
            var demoKullanicilar = await baglam.Users
                .Where(u => u.Email == TestDemoAdminEposta)
                .ToListAsync();

            Assert.Equal(3, rolSayisi);
            Assert.Single(demoKullanicilar);
        }

        // Düzenle & Çalıştır 2 (Yetki Yükseltme Koruması):
        // DemoAdmin:Email ile aynı adrese sahip normal bir Üye önceden varsa UygulaAsync() onu Admin yapmamalıdır.
        var dosya2 = Path.Combine(Path.GetTempPath(), $"maviiz_yukseltme_{Guid.NewGuid():N}.db");
        try
        {
            var servisler = new ServiceCollection();
            servisler.AddLogging();
            servisler.AddDbContext<ApplicationDbContext>(o => o.UseSqlite($"Data Source={dosya2}"));
            servisler.AddIdentityCore<UygulamaKullanicisi>()
                .AddRoles<IdentityRole>()
                .AddEntityFrameworkStores<ApplicationDbContext>();

            await using var saglayici = servisler.BuildServiceProvider();
            await using (var kapsam2 = saglayici.CreateAsyncScope())
            {
                var db2 = kapsam2.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                await db2.Database.MigrateAsync();

                var rolYoneticisi = kapsam2.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
                await rolYoneticisi.CreateAsync(new IdentityRole(Roller.Uye));

                var kullaniciYoneticisi = kapsam2.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();
                var mevcutUye = new UygulamaKullanicisi
                {
                    UserName = TestDemoAdminEposta,
                    Email = TestDemoAdminEposta,
                    AdSoyad = "Önceden Kayıtlı Üye"
                };
                var uyeOlusturmaSonucu = await kullaniciYoneticisi.CreateAsync(mevcutUye, "Guclu!123");
                Assert.True(uyeOlusturmaSonucu.Succeeded, string.Join("; ", uyeOlusturmaSonucu.Errors.Select(e => e.Description)));
                var uyeRolSonucu = await kullaniciYoneticisi.AddToRoleAsync(mevcutUye, Roller.Uye);
                Assert.True(uyeRolSonucu.Succeeded, string.Join("; ", uyeRolSonucu.Errors.Select(e => e.Description)));
            }

            var sahteYapilandirma = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["DemoAdmin:Email"] = TestDemoAdminEposta,
                    ["DemoAdmin:Password"] = TestDemoKisaParola
                })
                .Build();

            await KimlikBaslangicVerisi.UygulaAsync(saglayici, ortam, sahteYapilandirma);

            await using var dogrulamaKapsami = saglayici.CreateAsyncScope();
            var dogrulamaYoneticisi = dogrulamaKapsami.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();
            var kullaniciSon = await dogrulamaYoneticisi.FindByEmailAsync(TestDemoAdminEposta);
            Assert.NotNull(kullaniciSon);
            Assert.False(await dogrulamaYoneticisi.IsInRoleAsync(kullaniciSon, Roller.Admin));
            Assert.True(await dogrulamaYoneticisi.IsInRoleAsync(kullaniciSon, Roller.Uye));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var ek in new[] { "", "-wal", "-shm" })
            {
                var yol = dosya2 + ek;
                if (File.Exists(yol))
                {
                    File.Delete(yol);
                }
            }
        }
    }

    /// <summary>
    /// Oturum açmamış (anonim) bir ziyaretçi yönetim panelini (<c>/Admin</c>) istediğinde
    /// kimlik doğrulaması için <c>/Hesap/Giris</c> sayfasına yönlendirildiğini doğrular.
    /// </summary>
    [Fact]
    public async Task AnonimKullanici_YonetimPanelineGidince_GirisEkraninaYonlendirilir()
    {
        // Düzenle (Arrange):
        using var fabrika = new YalitilmisUygulamaFabrikasi();
        using var istemci = fabrika.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        // Çalıştır (Act):
        using var yanit = await istemci.GetAsync("/Admin");

        // Doğrula (Assert):
        Assert.Equal(HttpStatusCode.Redirect, yanit.StatusCode);
        Assert.Contains("/Hesap/Giris", yanit.Headers.Location?.ToString());
    }
}
