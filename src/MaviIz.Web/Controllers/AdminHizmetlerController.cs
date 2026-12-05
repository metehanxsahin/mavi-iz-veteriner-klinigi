using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MaviIz.Web.Models.Admin;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

namespace MaviIz.Web.Controllers;

/// <summary>
/// Admin panelinde klinik hizmetlerinin liste, detay, ekleme, düzenleme ve silme (CRUD)
/// işlemlerini yöneten ve yalnızca <see cref="Roller.Admin"/> rolüne açık denetleyici.
/// </summary>
[Authorize(Roles = Roller.Admin)]
[Route("Admin/Hizmetler")]
public class AdminHizmetlerController : Controller
{
    private readonly IHizmetYonetimServisi _hizmetServisi;
    private readonly IKlinikYonetimServisi _klinikServisi;

    /// <summary>
    /// Hizmet ve klinik yönetim servislerini bağımlılık enjeksiyonuyla alır.
    /// </summary>
    public AdminHizmetlerController(
        IHizmetYonetimServisi hizmetServisi,
        IKlinikYonetimServisi klinikServisi)
    {
        _hizmetServisi = hizmetServisi;
        _klinikServisi = klinikServisi;
    }

    /// <summary>
    /// Klinikte tanımlı tüm hizmetleri ad, süre, TL ücreti ve durum bilgileriyle listeler.
    /// </summary>
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken iptal = default)
    {
        var klinik = await _klinikServisi.TekKlinigiGetirAsync(iptal);
        ViewData["KlinikBaslatildiMi"] = klinik is not null;
        var hizmetler = await _hizmetServisi.TumHizmetleriListeleAsync(iptal);
        return View(hizmetler);
    }

    /// <summary>
    /// Seçilen hizmetin tüm ayrıntılarını ve randevu/hekim kullanım sayılarını görüntüler.
    /// </summary>
    [HttpGet("Detay/{id:int}")]
    public async Task<IActionResult> Detay(int id, CancellationToken iptal = default)
    {
        var detay = await _hizmetServisi.HizmetDetayGetirAsync(id, iptal);
        if (detay is null)
        {
            return NotFound();
        }

        return View(DetayViewModelOlustur(detay));
    }

    /// <summary>
    /// Yeni hizmet ekleme formunu gösterir.
    /// </summary>
    [HttpGet("Olustur")]
    public async Task<IActionResult> Olustur(CancellationToken iptal = default)
    {
        var klinik = await _klinikServisi.TekKlinigiGetirAsync(iptal);
        ViewData["KlinikBaslatildiMi"] = klinik is not null;
        return View(new HizmetFormViewModel());
    }

    /// <summary>
    /// Formdan gelen hizmet bilgilerini doğrular, TL tutarını kuruşa çevirerek yeni hizmeti kaydeder.
    /// </summary>
    [HttpPost("Olustur")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Olustur(HizmetFormViewModel model, CancellationToken iptal = default)
    {
        var klinik = await _klinikServisi.TekKlinigiGetirAsync(iptal);
        ViewData["KlinikBaslatildiMi"] = klinik is not null;

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var sonuc = await _hizmetServisi.HizmetOlusturAsync(
            model.Ad,
            model.Aciklama,
            model.SureDakika,
            model.UcretTl,
            model.AktifMi,
            iptal);

        if (!sonuc.BasariliMi)
        {
            ModelState.AddModelError(sonuc.AlanAdi ?? string.Empty, sonuc.HataMesaji!);
            return View(model);
        }

        TempData["BasariMesaji"] = $"'{sonuc.Veri!.Ad}' hizmeti eklendi.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Mevcut hizmetin bilgilerini düzenleme formuyla açar; kuruş tutarı forma TL olarak aktarılır.
    /// </summary>
    [HttpGet("Duzenle/{id:int}")]
    public async Task<IActionResult> Duzenle(int id, CancellationToken iptal = default)
    {
        var detay = await _hizmetServisi.HizmetDetayGetirAsync(id, iptal);
        if (detay is null)
        {
            return NotFound();
        }

        var model = new HizmetFormViewModel
        {
            Id = detay.Hizmet.Id,
            Ad = detay.Hizmet.Ad,
            Aciklama = detay.Hizmet.Aciklama,
            SureDakika = detay.Hizmet.SureDakika,
            UcretTl = ParaBirimiDonusturucu.KurustanFormDegerine(detay.Hizmet.UcretKurus),
            AktifMi = detay.Hizmet.AktifMi
        };

        return View(model);
    }

    /// <summary>
    /// Düzenlenen hizmet bilgilerini doğrular ve veritabanında günceller.
    /// </summary>
    [HttpPost("Duzenle/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Duzenle(int id, HizmetFormViewModel model, CancellationToken iptal = default)
    {
        model.Id = id;

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var sonuc = await _hizmetServisi.HizmetGuncelleAsync(
            id,
            model.Ad,
            model.Aciklama,
            model.SureDakika,
            model.UcretTl,
            model.AktifMi,
            iptal);

        if (!sonuc.BasariliMi)
        {
            if (sonuc.Durum == IslemDurumu.Bulunamadi)
            {
                return NotFound();
            }

            ModelState.AddModelError(sonuc.AlanAdi ?? string.Empty, sonuc.HataMesaji!);
            return View(model);
        }

        TempData["BasariMesaji"] = $"'{sonuc.Veri!.Ad}' hizmeti güncellendi.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Seçilen hizmetin silme onayı ekranını (varsa geçmiş randevu uyarısıyla) gösterir.
    /// </summary>
    [HttpGet("Sil/{id:int}")]
    public async Task<IActionResult> Sil(int id, CancellationToken iptal = default)
    {
        var detay = await _hizmetServisi.HizmetDetayGetirAsync(id, iptal);
        if (detay is null)
        {
            return NotFound();
        }

        return View(DetayViewModelOlustur(detay));
    }

    /// <summary>
    /// Onaylanan silme isteğini ortak hizmet servisine iletir; geçmiş randevuya bağlıysa
    /// silme ekranında anlaşılır Türkçe açıklama gösterir.
    /// </summary>
    [HttpPost("Sil/{id:int}")]
    [ActionName("Sil")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SilOnay(int id, CancellationToken iptal = default)
    {
        var sonuc = await _hizmetServisi.HizmetSilAsync(id, iptal);
        if (!sonuc.BasariliMi)
        {
            if (sonuc.Durum == IslemDurumu.Bulunamadi)
            {
                return NotFound();
            }

            var detay = await _hizmetServisi.HizmetDetayGetirAsync(id, iptal);
            if (detay is null)
            {
                return NotFound();
            }

            ModelState.AddModelError(string.Empty, sonuc.HataMesaji!);
            return View("Sil", DetayViewModelOlustur(detay));
        }

        TempData["BasariMesaji"] = "Hizmet kaydı silindi.";
        return RedirectToAction(nameof(Index));
    }

    private static HizmetDetayViewModel DetayViewModelOlustur(HizmetDetayBilgisi detay) => new()
    {
        Hizmet = detay.Hizmet,
        UcretTlMetni = ParaBirimiDonusturucu.KurustanTlMetnine(detay.Hizmet.UcretKurus),
        IliskiliRandevuSayisi = detay.IliskiliRandevuSayisi,
        AtanmisVeterinerSayisi = detay.AtanmisVeterinerSayisi
    };
}
