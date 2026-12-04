using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Security;

namespace MaviIz.Web.Data;

/// <summary>
/// Uygulama açılışında standart üç rolün (<see cref="Roller.Admin"/>, <see cref="Roller.Veteriner"/>,
/// <see cref="Roller.Uye"/>) varlığını güvence altına alan ve yalnız yerel geliştirme
/// (<c>Development</c>) ortamında ders yöneticisi demo hesabını ilk kez oluşturan başlangıç sınıfı.
/// </summary>
public static class KimlikBaslangicVerisi
{
    /// <summary>
    /// Veritabanı migration'larını uygular, rolleri tekrar çalıştırmada çoğaltmadan oluşturur ve
    /// yalnız yerel geliştirme ortamında tanımlıysa demo admin hesabını ekler.
    /// </summary>
    /// <param name="hizmetler">Kök bağımlılık sağlayıcısı.</param>
    /// <param name="ortam">Etkin barındırma ortamı (<c>Development</c> / <c>Production</c>).</param>
    /// <param name="yapilandirma">Yerel <c>user-secrets</c> dahil yapılandırma kaynağı.</param>
    /// <param name="iptal">İptal belirteci.</param>
    /// <returns>Asenkron kurulum görevi.</returns>
    public static async Task UygulaAsync(
        IServiceProvider hizmetler,
        IHostEnvironment ortam,
        IConfiguration yapilandirma,
        CancellationToken iptal = default)
    {
        await using var kapsam = hizmetler.CreateAsyncScope();
        var baglam = kapsam.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var rolYoneticisi = kapsam.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var kullaniciYoneticisi = kapsam.ServiceProvider.GetRequiredService<UserManager<UygulamaKullanicisi>>();

        if (baglam.Database.IsRelational())
        {
            await baglam.Database.MigrateAsync(iptal);
        }

        // Tekrar çalıştırılabilirlik (Idempotency) kararı:
        // Web uygulaması her yeniden başlatıldığında başlangıç kodu yeniden çalışır.
        // RoleExistsAsync denetimi olmadan doğrudan CreateAsync çağrısı yapılsaydı ikinci
        // açılışta yinelenen rol hatası oluşur veya roller çoğaltılmaya çalışılırdı.
        foreach (var rolAdi in Roller.TumRoller)
        {
            if (!await rolYoneticisi.RoleExistsAsync(rolAdi))
            {
                var rolSonucu = await rolYoneticisi.CreateAsync(new IdentityRole(rolAdi));
                if (!rolSonucu.Succeeded)
                {
                    var hatalar = string.Join("; ", rolSonucu.Errors.Select(e => e.Description));
                    throw new InvalidOperationException($"'{rolAdi}' rolü oluşturulamadı: {hatalar}");
                }
            }
        }

        // Yerel kapsam kararı:
        // Demo yönetici hesabı yalnız geliştirici bilgisayarında (Development) ve dotnet user-secrets
        // üzerinden DemoAdmin:Email ile DemoAdmin:Password anahtarları sağlanmışsa oluşturulur.
        // Üretim (Production) ortamında veya gizli anahtarlar boşken yönetici hesabı açılmaz.
        if (!ortam.IsDevelopment())
        {
            return;
        }

        var ayarlar = yapilandirma.GetSection(DemoAdminAyarlari.BolumAdi).Get<DemoAdminAyarlari>();
        if (ayarlar is null
            || string.IsNullOrWhiteSpace(ayarlar.Email)
            || string.IsNullOrWhiteSpace(ayarlar.Password))
        {
            return;
        }

        var demoEposta = ayarlar.Email.Trim();

        // Kritik güvenlik ve yetki yükseltme koruması:
        // Aynı e-posta adresiyle daha önce kayıtlı bir kullanıcı varsa (örneğin bir önceki çalıştırmadan
        // kalan demo admin veya aynı e-postayla önceden açılmış sıradan bir Üye hesabı), bu hesap
        // hiçbir koşulda kendiliğinden Admin rolüne yükseltilmez ve mevcut parolası değiştirilmez.
        var mevcutKullanici = await kullaniciYoneticisi.FindByEmailAsync(demoEposta);
        if (mevcutKullanici is not null)
        {
            return;
        }

        var demoYonetici = new UygulamaKullanicisi
        {
            UserName = demoEposta,
            Email = demoEposta,
            AdSoyad = string.IsNullOrWhiteSpace(ayarlar.AdSoyad) ? "Klinik Yöneticisi" : ayarlar.AdSoyad.Trim(),
            EmailConfirmed = true
        };

        // Özel demo parolası kararı:
        // Global Identity parola politikasını zayıflatmak yerine (böylece normal üyelik formunda aynı kısa
        // parola reddedilmeye devam eder), yalnız bu yerel demo yöneticisinin ilk oluşturulmasında ders
        // parolası Identity'nin kendi PasswordHasher'ı ile işlenip CreateAsync(kullanici) aşırı yüküyle kaydedilir.
        demoYonetici.PasswordHash = kullaniciYoneticisi.PasswordHasher.HashPassword(demoYonetici, ayarlar.Password);

        var olusturmaSonucu = await kullaniciYoneticisi.CreateAsync(demoYonetici);
        if (!olusturmaSonucu.Succeeded)
        {
            var hatalar = string.Join("; ", olusturmaSonucu.Errors.Select(e => e.Description));
            throw new InvalidOperationException($"Yerel demo admin hesabı oluşturulamadı: {hatalar}");
        }

        var rolAtamaSonucu = await kullaniciYoneticisi.AddToRoleAsync(demoYonetici, Roller.Admin);
        if (!rolAtamaSonucu.Succeeded)
        {
            var hatalar = string.Join("; ", rolAtamaSonucu.Errors.Select(e => e.Description));
            throw new InvalidOperationException($"Yerel demo admin hesabına Admin rolü atanamadı: {hatalar}");
        }
    }
}
