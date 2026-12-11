using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MaviIz.Web.Models.Asilar;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

namespace MaviIz.Web.Controllers;

/// <summary>
/// <see cref="Roller.Admin"/> ve ilgili hayvanla tamamlanmış randevusu bulunan
/// <see cref="Roller.Veteriner"/> hekimler için aşı kaydı liste, detay, ekleme,
/// düzenleme ve silme (CRUD) işlemlerini yöneten denetleyici.
/// </summary>
[Authorize(Roles = Roller.Admin + "," + Roller.Veteriner)]
[Route("Asilar")]
public class AsilarController : Controller
{
    private readonly IAsiKaydiServisi _asiServisi;
    private readonly IKlinikSaatServisi _saatServisi;

    /// <summary>
    /// Aşı kaydı servisini ve İstanbul saat servisini bağımlılık enjeksiyonuyla alır.
    /// </summary>
    public AsilarController(
        IAsiKaydiServisi asiServisi,
        IKlinikSaatServisi saatServisi)
    {
        _asiServisi = asiServisi;
        _saatServisi = saatServisi;
    }

    /// <summary>
    /// Oturumdaki Admin veya yetkili Veterinerin yönetebildiği aşı kayıtlarını listeler.
    /// </summary>
    [HttpGet("")]
    public async Task<IActionResult> Index(int? evcilHayvanId = null, CancellationToken iptal = default)
    {
        var sonuc = await _asiServisi.YonetimAsiKayitlariniListeleAsync(evcilHayvanId, iptal);
        if (!sonuc.BasariliMi && sonuc.Durum == IslemDurumu.Yetkisiz)
        {
            return Forbid();
        }

        var adaylarSonucu = await _asiServisi.YonetimIcinUygunHayvanlariListeleAsync(iptal);
        ViewData["UygunHayvanlar"] = adaylarSonucu.BasariliMi ? adaylarSonucu.Veri! : Array.Empty<HayvanSecenekAdayi>();
        ViewData["SeciliHayvanId"] = evcilHayvanId;

        return View(sonuc.Veri!);
    }

    /// <summary>
    /// Seçilen aşı kaydının ayrıntılarını gösterir.
    /// </summary>
    [HttpGet("Detay/{id:int}")]
    public async Task<IActionResult> Detay(int id, CancellationToken iptal = default)
    {
        var sonuc = await _asiServisi.AsiKaydiDetayGetirAsync(id, iptal);
        if (!sonuc.BasariliMi)
        {
            return sonuc.Durum == IslemDurumu.Yetkisiz ? Forbid() : NotFound();
        }

        return View(sonuc.Veri!);
    }

    /// <summary>
    /// Yeni aşı kaydı ekleme formunu açar.
    /// </summary>
    [HttpGet("Olustur")]
    public async Task<IActionResult> Olustur(int? evcilHayvanId = null, CancellationToken iptal = default)
    {
        var model = new AsiKaydiFormViewModel
        {
            EvcilHayvanId = evcilHayvanId,
            UygulamaTarihi = _saatServisi.BugunKlinikTarihi
        };

        await FormSecenekleriniYukleAsync(model, iptal);
        return View(model);
    }

    /// <summary>
    /// Yeni aşı kaydını doğrular ve ortak servis üzerinden kaydeder.
    /// </summary>
    [HttpPost("Olustur")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Olustur(AsiKaydiFormViewModel model, CancellationToken iptal = default)
    {
        await FormSecenekleriniYukleAsync(model, iptal);

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var sonuc = await _asiServisi.AsiKaydiOlusturAsync(
            new AsiKaydiOlusturmaIstegi(
                model.EvcilHayvanId!.Value,
                model.AsiAdi,
                model.UygulamaTarihi!.Value,
                model.SonrakiDozTarihi,
                model.Notlar),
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
            return View(model);
        }

        TempData["BasariMesaji"] = $"'{sonuc.Veri!.AsiAdi}' aşı kaydı oluşturuldu.";
        return RedirectToAction(nameof(Detay), new { id = sonuc.Veri.Id });
    }

    /// <summary>
    /// Mevcut bir aşı kaydını düzenleme formuyla açar.
    /// </summary>
    [HttpGet("Duzenle/{id:int}")]
    public async Task<IActionResult> Duzenle(int id, CancellationToken iptal = default)
    {
        var sonuc = await _asiServisi.AsiKaydiDetayGetirAsync(id, iptal);
        if (!sonuc.BasariliMi)
        {
            return sonuc.Durum == IslemDurumu.Yetkisiz ? Forbid() : NotFound();
        }

        var kayit = sonuc.Veri!;
        var model = new AsiKaydiFormViewModel
        {
            Id = kayit.Id,
            EvcilHayvanId = kayit.EvcilHayvanId,
            EvcilHayvanAdi = kayit.EvcilHayvanAdi,
            AsiAdi = kayit.AsiAdi,
            UygulamaTarihi = kayit.UygulamaTarihi,
            SonrakiDozTarihi = kayit.SonrakiDozTarihi,
            Notlar = kayit.Notlar,
            BugunKlinikTarihiIso = _saatServisi.BugunKlinikTarihi.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        };

        return View(model);
    }

    /// <summary>
    /// Mevcut aşı kaydındaki güncellemeleri doğrular ve kaydeder.
    /// </summary>
    [HttpPost("Duzenle/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Duzenle(int id, AsiKaydiFormViewModel model, CancellationToken iptal = default)
    {
        model.Id = id;
        model.BugunKlinikTarihiIso = _saatServisi.BugunKlinikTarihi.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        if (!ModelState.IsValid)
        {
            var detayKontrol = await _asiServisi.AsiKaydiDetayGetirAsync(id, iptal);
            if (!detayKontrol.BasariliMi)
            {
                return detayKontrol.Durum == IslemDurumu.Yetkisiz ? Forbid() : NotFound();
            }

            model.EvcilHayvanId = detayKontrol.Veri!.EvcilHayvanId;
            model.EvcilHayvanAdi = detayKontrol.Veri.EvcilHayvanAdi;
            return View(model);
        }

        var sonuc = await _asiServisi.AsiKaydiGuncelleAsync(
            new AsiKaydiGuncellemeIstegi(
                id,
                model.AsiAdi,
                model.UygulamaTarihi!.Value,
                model.SonrakiDozTarihi,
                model.Notlar),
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

            var detay = await _asiServisi.AsiKaydiDetayGetirAsync(id, iptal);
            if (detay.BasariliMi)
            {
                model.EvcilHayvanId = detay.Veri!.EvcilHayvanId;
                model.EvcilHayvanAdi = detay.Veri.EvcilHayvanAdi;
            }

            ModelState.AddModelError(sonuc.AlanAdi ?? string.Empty, sonuc.HataMesaji!);
            return View(model);
        }

        TempData["BasariMesaji"] = $"'{sonuc.Veri!.AsiAdi}' aşı kaydı güncellendi.";
        return RedirectToAction(nameof(Detay), new { id });
    }

    /// <summary>
    /// Seçilen aşı kaydı için silme onayı ekranını gösterir.
    /// </summary>
    [HttpGet("Sil/{id:int}")]
    public async Task<IActionResult> Sil(int id, CancellationToken iptal = default)
    {
        var sonuc = await _asiServisi.AsiKaydiDetayGetirAsync(id, iptal);
        if (!sonuc.BasariliMi)
        {
            return sonuc.Durum == IslemDurumu.Yetkisiz ? Forbid() : NotFound();
        }

        return View(sonuc.Veri!);
    }

    /// <summary>
    /// Onaylanan silme isteğini ortak servise iletir ve aşı kaydını kaldırır.
    /// </summary>
    [HttpPost("Sil/{id:int}")]
    [ActionName("Sil")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SilOnay(int id, CancellationToken iptal = default)
    {
        var sonuc = await _asiServisi.AsiKaydiSilAsync(id, iptal);
        if (!sonuc.BasariliMi)
        {
            return sonuc.Durum == IslemDurumu.Yetkisiz ? Forbid() : NotFound();
        }

        TempData["BasariMesaji"] = "Aşı kaydı silindi.";
        return RedirectToAction(nameof(Index));
    }

    private async Task FormSecenekleriniYukleAsync(AsiKaydiFormViewModel model, CancellationToken iptal)
    {
        model.BugunKlinikTarihiIso = _saatServisi.BugunKlinikTarihi.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var adaySonucu = await _asiServisi.YonetimIcinUygunHayvanlariListeleAsync(iptal);
        model.UygunHayvanlar = adaySonucu.BasariliMi ? adaySonucu.Veri! : [];
    }
}
