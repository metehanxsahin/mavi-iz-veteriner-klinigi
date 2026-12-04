using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MaviIz.Web.Data;
using MaviIz.Web.Models.Admin;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

namespace MaviIz.Web.Controllers;

/// <summary>
/// Mavi İz Veteriner Kliniği yönetim panelini sunan ve yalnızca <see cref="Roller.Admin"/>
/// rolündeki oturumlara açılan denetleyici.
/// </summary>
// OTURUM AÇMA (Authentication) VE YETKİLENDİRME (Authorization) FARKI:
// 1) Oturum açma: Kullanıcının kim olduğunu doğrular (ör. /Hesap/Giris ile e-posta/parola kontrolü).
//    Anonim bir ziyaretçi /Admin adresini isterse henüz kimliği olmadığı için /Hesap/Giris'e yönlendirilir.
// 2) Belirli bir işlemi yapma hakkı (Authorization): Kimliği doğrulanmış kullanıcının bu ekrana
//    yetkili olup olmadığını denetler. Örneğin sıradan bir Üye giriş yaptığında kimliği doğrulanmıştır;
//    ancak burada [Authorize(Roles = Roller.Admin)] koşulunu sağlamadığı için /Hesap/ErisimEngellendi
//    ekranına yönlendirilir ve HTTP 403 (Erişim Engellendi) yanıtı alır.
[Authorize(Roles = Roller.Admin)]
public class AdminController : Controller
{
    private readonly ApplicationDbContext _baglam;
    private readonly IOturumKullaniciServisi _oturumKullaniciServisi;

    /// <summary>
    /// Veritabanı bağlamını ve güvenilir oturum kimliği servisini alır.
    /// </summary>
    /// <param name="baglam">EF Core uygulama veritabanı bağlamı.</param>
    /// <param name="oturumKullaniciServisi">Oturumdaki kullanıcının doğrulanmış kimliğini okuyan servis.</param>
    public AdminController(
        ApplicationDbContext baglam,
        IOturumKullaniciServisi oturumKullaniciServisi)
    {
        _baglam = baglam;
        _oturumKullaniciServisi = oturumKullaniciServisi;
    }

    /// <summary>
    /// Yöneticinin kimlik özetini ve klinik genel sayılarını gösteren yönetim paneli ana ekranını döndürür.
    /// </summary>
    /// <returns><see cref="AdminPanelViewModel"/> verisiyle <c>Views/Admin/Index.cshtml</c> görünümü.</returns>
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken iptal = default)
    {
        // Yönetici kimliği istemciden değil, doğrudan ASP.NET Core Identity çerezinden çözülen
        // güvenilir oturum servisinden okunur.
        var yoneticiId = _oturumKullaniciServisi.ZorunluKullaniciIdGetir();
        var yoneticiEposta = _oturumKullaniciServisi.Eposta ?? "Yönetici";

        var model = new AdminPanelViewModel
        {
            YoneticiKullaniciId = yoneticiId,
            YoneticiEposta = yoneticiEposta,
            ToplamKullaniciSayisi = await _baglam.Users.CountAsync(iptal),
            ToplamHizmetSayisi = await _baglam.Hizmetler.CountAsync(iptal),
            ToplamVeterinerSayisi = await _baglam.Veterinerler.CountAsync(iptal),
            ToplamHayvanSayisi = await _baglam.EvcilHayvanlar.CountAsync(iptal)
        };

        return View(model);
    }
}
