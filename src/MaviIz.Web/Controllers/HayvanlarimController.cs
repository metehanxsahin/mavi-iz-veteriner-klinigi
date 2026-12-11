using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MaviIz.Web.Models.Hayvanlarim;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

namespace MaviIz.Web.Controllers;

/// <summary>
/// Üye rolündeki hayvan sahiplerinin yalnızca kendi evcil hayvanları için
/// liste, detay, ekleme, düzenleme ve silme (CRUD) akışlarını yöneten denetleyici.
/// </summary>
[Authorize(Roles = Roller.Uye)]
[Route("Hayvanlarim")]
public class HayvanlarimController : Controller
{
    private readonly IEvcilHayvanServisi _hayvanServisi;
    private readonly IKlinikSaatServisi _saatServisi;
    private readonly IRandevuServisi _randevuServisi;
    private readonly IAsiKaydiServisi _asiServisi;

    /// <summary>
    /// Evcil hayvan, klinik saat, ortak randevu geçmişi ve aşı takvimi servislerini alır.
    /// </summary>
    public HayvanlarimController(
        IEvcilHayvanServisi hayvanServisi,
        IKlinikSaatServisi saatServisi,
        IRandevuServisi randevuServisi,
        IAsiKaydiServisi asiServisi)
    {
        _hayvanServisi = hayvanServisi;
        _saatServisi = saatServisi;
        _randevuServisi = randevuServisi;
        _asiServisi = asiServisi;
    }

    /// <summary>
    /// Yalnızca oturumdaki üyeye ait evcil hayvanları listeler.
    /// </summary>
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken iptal = default)
    {
        var sonuc = await _hayvanServisi.UyeninHayvanlariniListeleAsync(iptal);
        if (!sonuc.BasariliMi && sonuc.Durum == IslemDurumu.Yetkisiz)
        {
            return Forbid();
        }

        return View(sonuc.Veri!);
    }

    /// <summary>
    /// İstenen evcil hayvanın ayrıntılarını gösterir; kayıt oturumdaki üyeye ait değilse HTTP 404 döner.
    /// </summary>
    [HttpGet("Detay/{id:int}")]
    public async Task<IActionResult> Detay(int id, CancellationToken iptal = default)
    {
        var sonuc = await _hayvanServisi.UyeninHayvanDetayiniGetirAsync(id, iptal);
        if (!sonuc.BasariliMi)
        {
            return sonuc.Durum == IslemDurumu.Yetkisiz ? Forbid() : NotFound();
        }

        var gecmisSonucu = await _randevuServisi.UyeninHayvanRandevuGecmisiniGetirAsync(id, iptal);
        var muayeneGecmisi = gecmisSonucu.BasariliMi ? gecmisSonucu.Veri! : [];

        var asiSonucu = await _asiServisi.UyeninHayvanAsiTakviminiGetirAsync(id, iptal);
        var asiTakvimi = asiSonucu.BasariliMi ? asiSonucu.Veri : null;

        return View(DetayViewModelOlustur(sonuc.Veri!, muayeneGecmisi, asiTakvimi));
    }

    /// <summary>
    /// Yeni evcil hayvan ekleme formunu gösterir.
    /// </summary>
    [HttpGet("Olustur")]
    public IActionResult Olustur()
    {
        BugunTarihiniViewDataYaYaz();
        return View(new EvcilHayvanFormViewModel());
    }

    /// <summary>
    /// Yeni evcil hayvan kaydını doğrular; sahiplik bilgisi formdan değil sunucudaki oturumdan alınır.
    /// </summary>
    [HttpPost("Olustur")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Olustur(EvcilHayvanFormViewModel model, CancellationToken iptal = default)
    {
        BugunTarihiniViewDataYaYaz();

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        // Oluşturma ve düzenlemede SahipId hiçbir form alanından okunmaz;
        // EvcilHayvanServisi sahip kimliğini doğrudan ClaimsPrincipal oturumundan alır.
        var sonuc = await _hayvanServisi.HayvanOlusturAsync(
            model.Ad,
            model.Tur,
            model.Irk,
            model.DogumTarihi!.Value,
            model.KiloKg,
            iptal);

        if (!sonuc.BasariliMi)
        {
            if (sonuc.Durum == IslemDurumu.Yetkisiz)
            {
                return Forbid();
            }

            ModelState.AddModelError(sonuc.AlanAdi ?? string.Empty, sonuc.HataMesaji!);
            return View(model);
        }

        TempData["BasariMesaji"] = $"'{sonuc.Veri!.Ad}' adlı evcil hayvan eklendi.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Oturumdaki üyeye ait evcil hayvanı düzenleme formunda açar; başkasının kaydında HTTP 404 döner.
    /// </summary>
    [HttpGet("Duzenle/{id:int}")]
    public async Task<IActionResult> Duzenle(int id, CancellationToken iptal = default)
    {
        var sonuc = await _hayvanServisi.UyeninHayvanDetayiniGetirAsync(id, iptal);
        if (!sonuc.BasariliMi)
        {
            return sonuc.Durum == IslemDurumu.Yetkisiz ? Forbid() : NotFound();
        }

        BugunTarihiniViewDataYaYaz();

        var hayvan = sonuc.Veri!.Hayvan;
        var model = new EvcilHayvanFormViewModel
        {
            Id = hayvan.Id,
            Ad = hayvan.Ad,
            Tur = hayvan.Tur,
            Irk = hayvan.Irk,
            DogumTarihi = hayvan.DogumTarihi,
            KiloKg = EvcilHayvanServisi.KilodanFormDegerine(hayvan.KiloKg)
        };

        return View(model);
    }

    /// <summary>
    /// Düzenlenen evcil hayvan bilgilerini doğrular ve yalnızca oturumdaki üyeye aitse günceller.
    /// </summary>
    [HttpPost("Duzenle/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Duzenle(
        int id,
        EvcilHayvanFormViewModel model,
        CancellationToken iptal = default)
    {
        model.Id = id;
        BugunTarihiniViewDataYaYaz();

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var sonuc = await _hayvanServisi.HayvanGuncelleAsync(
            id,
            model.Ad,
            model.Tur,
            model.Irk,
            model.DogumTarihi!.Value,
            model.KiloKg,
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

        TempData["BasariMesaji"] = $"'{sonuc.Veri!.Ad}' adlı evcil hayvan güncellendi.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Oturumdaki üyeye ait evcil hayvan için silme onayı ekranını gösterir; yabancı kayıtta HTTP 404 döner.
    /// </summary>
    [HttpGet("Sil/{id:int}")]
    public async Task<IActionResult> Sil(int id, CancellationToken iptal = default)
    {
        var sonuc = await _hayvanServisi.UyeninHayvanDetayiniGetirAsync(id, iptal);
        if (!sonuc.BasariliMi)
        {
            return sonuc.Durum == IslemDurumu.Yetkisiz ? Forbid() : NotFound();
        }

        var gecmisSonucu = await _randevuServisi.UyeninHayvanRandevuGecmisiniGetirAsync(id, iptal);
        var muayeneGecmisi = gecmisSonucu.BasariliMi ? gecmisSonucu.Veri! : [];

        var asiSonucu = await _asiServisi.UyeninHayvanAsiTakviminiGetirAsync(id, iptal);
        var asiTakvimi = asiSonucu.BasariliMi ? asiSonucu.Veri : null;

        return View(DetayViewModelOlustur(sonuc.Veri!, muayeneGecmisi, asiTakvimi));
    }

    /// <summary>
    /// Razor silme onay formundan gelen isteği işler; sunucuda sahip kimliği son kez yeniden doğrulanır.
    /// Klinik geçmişi bulunan hayvanda silmeyi durdurup koruyucu açıklamayı gösterir.
    /// </summary>
    [HttpPost("Sil/{id:int}")]
    [ActionName("Sil")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SilOnay(int id, CancellationToken iptal = default)
    {
        var sonuc = await _hayvanServisi.HayvanSilAsync(id, iptal);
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

            var detaySonucu = await _hayvanServisi.UyeninHayvanDetayiniGetirAsync(id, iptal);
            if (!detaySonucu.BasariliMi)
            {
                return NotFound();
            }

            ModelState.AddModelError(string.Empty, sonuc.HataMesaji!);
            return View("Sil", DetayViewModelOlustur(detaySonucu.Veri!));
        }

        TempData["BasariMesaji"] = "Evcil hayvan kaydı silindi.";
        return RedirectToAction(nameof(Index));
    }

    private void BugunTarihiniViewDataYaYaz()
    {
        ViewData["BugunKlinikTarihiIso"] = _saatServisi.BugunKlinikTarihi.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static EvcilHayvanDetayViewModel DetayViewModelOlustur(
        EvcilHayvanDetayBilgisi detay,
        IReadOnlyList<HayvanMuayeneGecmisiSatiri>? muayeneGecmisi = null,
        HayvanAsiTakvimiSonucu? asiTakvimi = null) => new()
    {
        Hayvan = detay.Hayvan,
        KiloMetni = EvcilHayvanServisi.KiloMetnineCevir(detay.Hayvan.KiloKg),
        IliskiliRandevuSayisi = detay.IliskiliRandevuSayisi,
        IliskiliAsiSayisi = detay.IliskiliAsiSayisi,
        MuayeneGecmisi = muayeneGecmisi ?? [],
        AsiTakvimi = asiTakvimi
    };
}
