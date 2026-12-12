using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MaviIz.Web.Models.Admin;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

namespace MaviIz.Web.Controllers;

/// <summary>
/// Admin rolündeki yöneticilerin <c>GET /api/raporlar/hizmetler</c> ucundan gelen
/// hizmet adet ve ciro özetlerini canlı filtreleyip tablo hâlinde gördüğü MVC denetleyicisi.
/// </summary>
[Authorize(Roles = Roller.Admin)]
[Route("Admin/Raporlar")]
public class AdminRaporlarController : Controller
{
    private readonly IKlinikSaatServisi _saatServisi;

    /// <summary>
    /// Klinik yerel tarihi için saat servisini alır.
    /// </summary>
    public AdminRaporlarController(IKlinikSaatServisi saatServisi)
    {
        _saatServisi = saatServisi;
    }

    /// <summary>
    /// Rapor filtreleme ekranını içinde bulunulan ayın ilk gününden bugüne kadar olan
    /// varsayılan yerel tarih aralığıyla açar; veriler istemciden REST API ile yüklenir.
    /// </summary>
    [HttpGet("")]
    public IActionResult Index()
    {
        var bugun = _saatServisi.BugunKlinikTarihi;
        var ayBasi = new DateOnly(bugun.Year, bugun.Month, 1);

        var model = new AdminRaporFiltreViewModel
        {
            VarsayilanBaslangicTarihi = ayBasi,
            VarsayilanBitisTarihi = bugun,
            SaatDilimi = _saatServisi.SaatDilimiKimligi
        };

        return View(model);
    }
}
