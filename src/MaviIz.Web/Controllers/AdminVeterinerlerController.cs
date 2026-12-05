using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MaviIz.Web.Models.Admin;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

namespace MaviIz.Web.Controllers;

/// <summary>
/// Admin panelinde veteriner hekimlerin liste, detay, ekleme, düzenleme, silme (CRUD) işlemlerini,
/// uzmanlık/hizmet eşleşmelerini ve haftalık müsaitlik aralıklarını yöneten denetleyici.
/// </summary>
[Authorize(Roles = Roller.Admin)]
[Route("Admin/Veterinerler")]
public class AdminVeterinerlerController : Controller
{
    private readonly IVeterinerYonetimServisi _veterinerServisi;
    private readonly IHizmetYonetimServisi _hizmetServisi;
    private readonly IKlinikYonetimServisi _klinikServisi;

    /// <summary>
    /// Veteriner, hizmet ve klinik yönetim servislerini bağımlılık enjeksiyonuyla alır.
    /// </summary>
    public AdminVeterinerlerController(
        IVeterinerYonetimServisi veterinerServisi,
        IHizmetYonetimServisi hizmetServisi,
        IKlinikYonetimServisi klinikServisi)
    {
        _veterinerServisi = veterinerServisi;
        _hizmetServisi = hizmetServisi;
        _klinikServisi = klinikServisi;
    }

    /// <summary>
    /// Hekimleri isteğe bağlı hizmet filtresine göre listeler; seçilen hizmet verildiğinde
    /// yalnızca o hizmeti sunabilen hekimler görüntülenir.
    /// </summary>
    [HttpGet("")]
    public async Task<IActionResult> Index(int? hizmetId = null, CancellationToken iptal = default)
    {
        var klinik = await _klinikServisi.TekKlinigiGetirAsync(iptal);
        var hizmetler = await _hizmetServisi.TumHizmetleriListeleAsync(iptal);
        var veterinerler = await _veterinerServisi.TumVeterinerleriListeleAsync(hizmetId, iptal);

        var model = new VeterinerListeViewModel
        {
            KlinikBaslatildiMi = klinik is not null,
            SeciliHizmetId = hizmetId,
            Hizmetler = hizmetler,
            Veterinerler = veterinerler
        };

        return View(model);
    }

    /// <summary>
    /// Hekimin bağlı Identity hesabını, uzmanlıklarını, hizmetlerini ve müsaitlik takvimini gösterir.
    /// </summary>
    [HttpGet("Detay/{id:int}")]
    public async Task<IActionResult> Detay(int id, CancellationToken iptal = default)
    {
        var detay = await _veterinerServisi.VeterinerDetayGetirAsync(id, iptal);
        if (detay is null)
        {
            return NotFound();
        }

        return View(DetayViewModelOlustur(detay));
    }

    /// <summary>
    /// Yeni veteriner profili ekleme formunu gösterir.
    /// </summary>
    [HttpGet("Olustur")]
    public async Task<IActionResult> Olustur(CancellationToken iptal = default)
    {
        var klinik = await _klinikServisi.TekKlinigiGetirAsync(iptal);
        ViewData["KlinikBaslatildiMi"] = klinik is not null;

        var model = new VeterinerFormViewModel();
        await FormSecenekleriniDoldurAsync(model, iptal);
        return View(model);
    }

    /// <summary>
    /// Yeni veterineri tekil bir Identity hesabına bağlayarak oluşturur ve hesaba Veteriner rolü verir.
    /// </summary>
    [HttpPost("Olustur")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Olustur(VeterinerFormViewModel model, CancellationToken iptal = default)
    {
        var klinik = await _klinikServisi.TekKlinigiGetirAsync(iptal);
        ViewData["KlinikBaslatildiMi"] = klinik is not null;

        if (!ModelState.IsValid)
        {
            await FormSecenekleriniDoldurAsync(model, iptal);
            return View(model);
        }

        var istek = new VeterinerOlusturmaIstegi(
            model.AdSoyad,
            model.Unvan,
            model.Biyografi,
            model.MevcutKullaniciId,
            model.YeniHesapEposta,
            model.YeniHesapParola,
            model.SeciliUzmanlikIdleri,
            model.YeniUzmanliklar,
            model.SeciliHizmetIdleri);

        var sonuc = await _veterinerServisi.VeterinerOlusturAsync(istek, iptal);
        if (!sonuc.BasariliMi)
        {
            ModelState.AddModelError(sonuc.AlanAdi ?? string.Empty, sonuc.HataMesaji!);
            await FormSecenekleriniDoldurAsync(model, iptal);
            return View(model);
        }

        TempData["BasariMesaji"] = $"'{sonuc.Veri!.AdSoyad}' veteriner profili oluşturuldu.";
        return RedirectToAction(nameof(Detay), new { id = sonuc.Veri.Id });
    }

    /// <summary>
    /// Mevcut veteriner profili, uzmanlıkları ve hizmetlerini düzenleme formunu açar.
    /// </summary>
    [HttpGet("Duzenle/{id:int}")]
    public async Task<IActionResult> Duzenle(int id, CancellationToken iptal = default)
    {
        var detay = await _veterinerServisi.VeterinerDetayGetirAsync(id, iptal);
        if (detay is null)
        {
            return NotFound();
        }

        var model = new VeterinerFormViewModel
        {
            Id = detay.Veteriner.Id,
            AdSoyad = detay.Veteriner.AdSoyad,
            Unvan = detay.Veteriner.Unvan,
            Biyografi = detay.Veteriner.Biyografi,
            BagliHesapEposta = detay.Veteriner.Kullanici.Email,
            BagliKullaniciId = detay.Veteriner.KullaniciId,
            SeciliUzmanlikIdleri = detay.Veteriner.VeterinerUzmanliklari.Select(vu => vu.UzmanlikId).ToList(),
            SeciliHizmetIdleri = detay.Veteriner.VeterinerHizmetleri.Select(vh => vh.HizmetId).ToList()
        };

        await FormSecenekleriniDoldurAsync(model, iptal);
        return View(model);
    }

    /// <summary>
    /// Düzenlenen veteriner profili, uzmanlık ve hizmet eşleşmelerini kaydeder.
    /// </summary>
    [HttpPost("Duzenle/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Duzenle(int id, VeterinerFormViewModel model, CancellationToken iptal = default)
    {
        model.Id = id;

        if (!ModelState.IsValid)
        {
            var mevcut = await _veterinerServisi.VeterinerDetayGetirAsync(id, iptal);
            model.BagliHesapEposta = mevcut?.Veteriner.Kullanici.Email;
            model.BagliKullaniciId = mevcut?.Veteriner.KullaniciId;
            await FormSecenekleriniDoldurAsync(model, iptal);
            return View(model);
        }

        var istek = new VeterinerGuncellemeIstegi(
            id,
            model.AdSoyad,
            model.Unvan,
            model.Biyografi,
            model.SeciliUzmanlikIdleri,
            model.YeniUzmanliklar,
            model.SeciliHizmetIdleri);

        var sonuc = await _veterinerServisi.VeterinerGuncelleAsync(istek, iptal);
        if (!sonuc.BasariliMi)
        {
            if (sonuc.Durum == IslemDurumu.Bulunamadi)
            {
                return NotFound();
            }

            ModelState.AddModelError(sonuc.AlanAdi ?? string.Empty, sonuc.HataMesaji!);
            var mevcut = await _veterinerServisi.VeterinerDetayGetirAsync(id, iptal);
            model.BagliHesapEposta = mevcut?.Veteriner.Kullanici.Email;
            model.BagliKullaniciId = mevcut?.Veteriner.KullaniciId;
            await FormSecenekleriniDoldurAsync(model, iptal);
            return View(model);
        }

        TempData["BasariMesaji"] = $"'{sonuc.Veri!.AdSoyad}' veteriner profili güncellendi.";
        return RedirectToAction(nameof(Detay), new { id });
    }

    /// <summary>
    /// Veteriner silme onayı ekranını (varsa randevu/aşı geçmişi uyarısıyla) gösterir.
    /// </summary>
    [HttpGet("Sil/{id:int}")]
    public async Task<IActionResult> Sil(int id, CancellationToken iptal = default)
    {
        var detay = await _veterinerServisi.VeterinerDetayGetirAsync(id, iptal);
        if (detay is null)
        {
            return NotFound();
        }

        return View(DetayViewModelOlustur(detay));
    }

    /// <summary>
    /// Onaylanan silme isteğini ortak servise iletir; geçmişi varsa korur, bağımsızsa profili
    /// silip bağlı hesaptan Veteriner rolünü kaldırır.
    /// </summary>
    [HttpPost("Sil/{id:int}")]
    [ActionName("Sil")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SilOnay(int id, CancellationToken iptal = default)
    {
        var sonuc = await _veterinerServisi.VeterinerSilAsync(id, iptal);
        if (!sonuc.BasariliMi)
        {
            if (sonuc.Durum == IslemDurumu.Bulunamadi)
            {
                return NotFound();
            }

            var detay = await _veterinerServisi.VeterinerDetayGetirAsync(id, iptal);
            if (detay is null)
            {
                return NotFound();
            }

            ModelState.AddModelError(string.Empty, sonuc.HataMesaji!);
            return View("Sil", DetayViewModelOlustur(detay));
        }

        TempData["BasariMesaji"] = "Veteriner profili silindi ve bağlı hesaptaki hekim rolü güncellendi.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Hekimin detay ekranından gönderilen yeni haftalık müsaitlik aralığını ekler;
    /// örtüşen veya ters aralıklarda alana özgü hatayı doğrudan ilgili girdi altında gösterir.
    /// </summary>
    [HttpPost("MusaitlikEkle")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MusaitlikEkle(VeterinerMusaitlikFormViewModel model, CancellationToken iptal = default)
    {
        if (!ModelState.IsValid || !model.BaslangicSaati.HasValue || !model.BitisSaati.HasValue)
        {
            var detayGecersiz = await _veterinerServisi.VeterinerDetayGetirAsync(model.VeterinerId, iptal);
            if (detayGecersiz is null)
            {
                return NotFound();
            }

            return View("Detay", DetayViewModelOlustur(detayGecersiz, model));
        }

        var sonuc = await _veterinerServisi.MusaitlikEkleAsync(
            model.VeterinerId,
            model.Gun,
            model.BaslangicSaati.Value,
            model.BitisSaati.Value,
            iptal);

        if (!sonuc.BasariliMi)
        {
            if (sonuc.Durum == IslemDurumu.Bulunamadi)
            {
                return NotFound();
            }

            ModelState.AddModelError(sonuc.AlanAdi ?? string.Empty, sonuc.HataMesaji!);
            var detayHata = await _veterinerServisi.VeterinerDetayGetirAsync(model.VeterinerId, iptal);
            if (detayHata is null)
            {
                return NotFound();
            }

            return View("Detay", DetayViewModelOlustur(detayHata, model));
        }

        TempData["BasariMesaji"] = $"{GunYardimcisi.TurkceGunAdi(model.Gun)} günü için {model.BaslangicSaati.Value:HH\\:mm}–{model.BitisSaati.Value:HH\\:mm} müsaitlik aralığı eklendi.";
        return RedirectToAction(nameof(Detay), new { id = model.VeterinerId });
    }

    /// <summary>
    /// Hekimin haftalık müsaitlik takviminden seçilen zaman aralığını siler.
    /// </summary>
    [HttpPost("MusaitlikSil")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MusaitlikSil(int veterinerId, int aralikId, CancellationToken iptal = default)
    {
        var sonuc = await _veterinerServisi.MusaitlikSilAsync(veterinerId, aralikId, iptal);
        if (!sonuc.BasariliMi)
        {
            TempData["HataMesaji"] = sonuc.HataMesaji;
        }
        else
        {
            TempData["BasariMesaji"] = "Müsaitlik aralığı kaldırıldı.";
        }

        return RedirectToAction(nameof(Detay), new { id = veterinerId });
    }

    private async Task FormSecenekleriniDoldurAsync(VeterinerFormViewModel model, CancellationToken iptal)
    {
        model.BagimsizKullanicilar = await _veterinerServisi.BagimsizKullanicilariListeleAsync(iptal);
        model.TumUzmanliklar = await _veterinerServisi.TumUzmanliklariListeleAsync(iptal);
        model.TumHizmetler = await _hizmetServisi.TumHizmetleriListeleAsync(iptal);
    }

    private static VeterinerDetayViewModel DetayViewModelOlustur(
        VeterinerDetayBilgisi detay,
        VeterinerMusaitlikFormViewModel? formModel = null) => new()
    {
        Veteriner = detay.Veteriner,
        IliskiliRandevuSayisi = detay.IliskiliRandevuSayisi,
        IliskiliAsiSayisi = detay.IliskiliAsiSayisi,
        YeniMusaitlik = formModel ?? new VeterinerMusaitlikFormViewModel { VeterinerId = detay.Veteriner.Id }
    };
}
