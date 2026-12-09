using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Models.VeterinerPanel;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

namespace MaviIz.Web.Controllers;

/// <summary>
/// Yalnızca <see cref="Roller.Veteriner"/> rolündeki hekimlerin kendi profillerine atanmış
/// randevuları görüntülemesini, onaylamasını, reddetmesini, tamamlamasını ve tamamlanan
/// muayeneler için muayene notu yazıp düzenlemesini yöneten denetleyici.
/// </summary>
[Authorize(Roles = Roller.Veteriner)]
[Route("Veteriner")]
public class VeterinerController : Controller
{
    private readonly IRandevuServisi _randevuServisi;

    /// <summary>
    /// Ortak randevu servisini bağımlılık enjeksiyonuyla alır.
    /// </summary>
    public VeterinerController(IRandevuServisi randevuServisi)
    {
        _randevuServisi = randevuServisi;
    }

    /// <summary>
    /// Oturumdaki veteriner hekime atanmış randevuları isteğe bağlı durum filtresiyle listeler.
    /// </summary>
    [HttpGet("")]
    public async Task<IActionResult> Index(RandevuDurumu? durum = null, CancellationToken iptal = default)
    {
        var sonuc = await _randevuServisi.VeterinerinRandevulariniListeleAsync(durum, iptal);
        if (!sonuc.BasariliMi && sonuc.Durum == IslemDurumu.Yetkisiz)
        {
            return Forbid();
        }

        ViewData["SeciliDurum"] = durum;
        return View(sonuc.Veri!);
    }

    /// <summary>
    /// Yalnızca oturumdaki veteriner hekime atanmış tek bir randevunun ayrıntısını ve varsa
    /// muayene notu ekleme/düzenleme formunu açar. Başka hekimin randevusunda HTTP 403 döner.
    /// </summary>
    [HttpGet("Randevu/{id:int}")]
    public async Task<IActionResult> RandevuDetay(int id, CancellationToken iptal = default)
    {
        var sonuc = await _randevuServisi.VeterinerinRandevuDetayiniGetirAsync(id, iptal);
        if (!sonuc.BasariliMi)
        {
            return sonuc.Durum == IslemDurumu.Yetkisiz ? Forbid() : NotFound();
        }

        var detay = sonuc.Veri!;
        var model = new VeterinerRandevuDetayViewModel
        {
            Randevu = detay,
            MuayeneNotuFormu = new MuayeneNotuFormViewModel
            {
                RandevuId = detay.Id,
                Icerik = detay.MuayeneNotuIcerik ?? string.Empty,
                TedaviOnerisi = detay.TedaviOnerisi
            }
        };

        return View(model);
    }

    /// <summary>
    /// Bekleyen randevuyu atanmış hekim olarak onaylar; eşzamanlı geçişte hata nedenini bildirir.
    /// </summary>
    [HttpPost("Randevu/{id:int}/Onayla")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Onayla(int id, string? donus = null, CancellationToken iptal = default) =>
        DurumGecisiUygulaAsync(
            () => _randevuServisi.RandevuOnaylaAsync(id, iptal),
            id,
            "Randevu onaylandı.",
            donus);

    /// <summary>
    /// Bekleyen randevuyu atanmış hekim olarak reddeder ve zaman aralığını serbest bırakır.
    /// </summary>
    [HttpPost("Randevu/{id:int}/Reddet")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Reddet(int id, string? donus = null, CancellationToken iptal = default) =>
        DurumGecisiUygulaAsync(
            () => _randevuServisi.RandevuReddetAsync(id, iptal),
            id,
            "Randevu reddedildi ve saat aralığı yeniden serbest bırakıldı.",
            donus);

    /// <summary>
    /// Onaylanmış bir randevuyu tamamlandı durumuna geçirerek muayene notu girişini açar.
    /// </summary>
    [HttpPost("Randevu/{id:int}/Tamamla")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Tamamla(int id, string? donus = null, CancellationToken iptal = default) =>
        DurumGecisiUygulaAsync(
            () => _randevuServisi.RandevuTamamlaAsync(id, iptal),
            id,
            "Muayene tamamlandı; artık muayene notu girebilirsiniz.",
            donus);

    /// <summary>
    /// Tamamlanmış randevuya bağlı muayene notunu kaydeder veya günceller.
    /// </summary>
    [HttpPost("Randevu/{id:int}/MuayeneNotu")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MuayeneNotuKaydet(
        int id,
        MuayeneNotuFormViewModel model,
        CancellationToken iptal = default)
    {
        model.RandevuId = id;

        if (!ModelState.IsValid)
        {
            return await HataliNotFormuDonAsync(id, model, iptal);
        }

        var sonuc = await _randevuServisi.MuayeneNotuKaydetAsync(
            new MuayeneNotuKaydetIstegi(id, model.Icerik, model.TedaviOnerisi),
            iptal);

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

            ModelState.AddModelError(sonuc.AlanAdi ?? string.Empty, sonuc.HataMesaji!);
            return await HataliNotFormuDonAsync(id, model, iptal);
        }

        TempData["BasariMesaji"] = "Muayene notu kaydedildi ve hayvan sahibinin geçmişinde görüntülenecek biçimde güncellendi.";
        return RedirectToAction(nameof(RandevuDetay), new { id });
    }

    private async Task<IActionResult> DurumGecisiUygulaAsync(
        Func<Task<IslemSonucu<RandevuDetayBilgisi>>> gecisIslevi,
        int randevuId,
        string basariMesaji,
        string? donus)
    {
        var sonuc = await gecisIslevi();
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
            return string.Equals(donus, "liste", StringComparison.OrdinalIgnoreCase)
                ? RedirectToAction(nameof(Index))
                : RedirectToAction(nameof(RandevuDetay), new { id = randevuId });
        }

        TempData["BasariMesaji"] = basariMesaji;
        return string.Equals(donus, "liste", StringComparison.OrdinalIgnoreCase)
            ? RedirectToAction(nameof(Index))
            : RedirectToAction(nameof(RandevuDetay), new { id = randevuId });
    }

    private async Task<IActionResult> HataliNotFormuDonAsync(
        int id,
        MuayeneNotuFormViewModel model,
        CancellationToken iptal)
    {
        var detaySonucu = await _randevuServisi.VeterinerinRandevuDetayiniGetirAsync(id, iptal);
        if (!detaySonucu.BasariliMi)
        {
            return detaySonucu.Durum == IslemDurumu.Yetkisiz ? Forbid() : NotFound();
        }

        return View("RandevuDetay", new VeterinerRandevuDetayViewModel
        {
            Randevu = detaySonucu.Veri!,
            MuayeneNotuFormu = model
        });
    }
}
