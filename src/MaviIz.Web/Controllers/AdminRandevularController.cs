using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

namespace MaviIz.Web.Controllers;

/// <summary>
/// Admin panelinde klinikteki tüm randevuların listelendiği ve <see cref="RandevuDurumu.Bekliyor"/>
/// durumundaki kayıtların onaylanıp reddedildiği, yalnızca <see cref="Roller.Admin"/> rolüne açık denetleyici.
/// </summary>
[Authorize(Roles = Roller.Admin)]
[Route("Admin/Randevular")]
public class AdminRandevularController : Controller
{
    private readonly IRandevuServisi _randevuServisi;

    /// <summary>
    /// Ortak randevu servisini bağımlılık enjeksiyonuyla alır.
    /// </summary>
    public AdminRandevularController(IRandevuServisi randevuServisi)
    {
        _randevuServisi = randevuServisi;
    }

    /// <summary>
    /// Klinikteki tüm randevuları isteğe bağlı durum filtresiyle listeler.
    /// </summary>
    [HttpGet("")]
    public async Task<IActionResult> Index(RandevuDurumu? durum = null, CancellationToken iptal = default)
    {
        var sonuc = await _randevuServisi.TumRandevulariListeleAsync(durum, iptal);
        if (!sonuc.BasariliMi && sonuc.Durum == IslemDurumu.Yetkisiz)
        {
            return Forbid();
        }

        ViewData["SeciliDurum"] = durum;
        return View(sonuc.Veri!);
    }

    /// <summary>
    /// Bekleyen bir randevuyu yönetici yetkisiyle onaylar.
    /// </summary>
    [HttpPost("{id:int}/Onayla")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Onayla(int id, CancellationToken iptal = default)
    {
        var sonuc = await _randevuServisi.RandevuOnaylaAsync(id, iptal);
        if (!sonuc.BasariliMi)
        {
            if (sonuc.Durum == IslemDurumu.Yetkisiz)
            {
                return Forbid();
            }

            if (sonuc.Durum == IslemDurumu.Bulunamadi)
            {
                return NotFound();
            }

            TempData["HataMesaji"] = sonuc.HataMesaji;
            return RedirectToAction(nameof(Index));
        }

        TempData["BasariMesaji"] = $"#{id} numaralı randevu onaylandı.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Bekleyen bir randevuyu yönetici yetkisiyle reddeder ve zaman aralığını serbest bırakır.
    /// </summary>
    [HttpPost("{id:int}/Reddet")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reddet(int id, CancellationToken iptal = default)
    {
        var sonuc = await _randevuServisi.RandevuReddetAsync(id, iptal);
        if (!sonuc.BasariliMi)
        {
            if (sonuc.Durum == IslemDurumu.Yetkisiz)
            {
                return Forbid();
            }

            if (sonuc.Durum == IslemDurumu.Bulunamadi)
            {
                return NotFound();
            }

            TempData["HataMesaji"] = sonuc.HataMesaji;
            return RedirectToAction(nameof(Index));
        }

        TempData["BasariMesaji"] = $"#{id} numaralı randevu reddedildi ve saat yeniden serbest bırakıldı.";
        return RedirectToAction(nameof(Index));
    }
}
