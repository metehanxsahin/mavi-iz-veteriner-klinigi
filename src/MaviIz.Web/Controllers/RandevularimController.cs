using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Models.Randevularim;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

namespace MaviIz.Web.Controllers;

/// <summary>
/// Üye rolündeki hayvan sahiplerinin kendi randevuları için liste, detay, oluşturma,
/// bekleyen kaydı düzenleme, silme onayı ve P08 servisinden dinamik uygun saat getirme
/// akışlarını yöneten MVC denetleyicisi.
/// </summary>
[Authorize(Roles = Roller.Uye)]
[Route("Randevularim")]
public class RandevularimController : Controller
{
    private readonly IRandevuServisi _randevuServisi;
    private readonly IRandevuUygunlukServisi _uygunlukServisi;
    private readonly IEvcilHayvanServisi _hayvanServisi;
    private readonly IHizmetYonetimServisi _hizmetServisi;
    private readonly IKlinikSaatServisi _saatServisi;

    /// <summary>
    /// Randevu, uygunluk, evcil hayvan, hizmet ve saat servislerini bağımlılık enjeksiyonuyla alır.
    /// </summary>
    public RandevularimController(
        IRandevuServisi randevuServisi,
        IRandevuUygunlukServisi uygunlukServisi,
        IEvcilHayvanServisi hayvanServisi,
        IHizmetYonetimServisi hizmetServisi,
        IKlinikSaatServisi saatServisi)
    {
        _randevuServisi = randevuServisi;
        _uygunlukServisi = uygunlukServisi;
        _hayvanServisi = hayvanServisi;
        _hizmetServisi = hizmetServisi;
        _saatServisi = saatServisi;
    }

    /// <summary>
    /// Oturumdaki üyenin tüm randevularını durum rozetleri ve özet bilgileriyle listeler.
    /// </summary>
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken iptal = default)
    {
        var sonuc = await _randevuServisi.UyeninRandevulariniListeleAsync(iptal);
        if (!sonuc.BasariliMi && sonuc.Durum == IslemDurumu.Yetkisiz)
        {
            return Forbid();
        }

        return View(sonuc.Veri!);
    }

    /// <summary>
    /// Seçilen randevunun hayvan, hekim, hizmet, tarih/saat, süre, ücret ve durum ayrıntılarını gösterir.
    /// Yabancı üyeye ait randevularda HTTP 404 döner.
    /// </summary>
    [HttpGet("Detay/{id:int}")]
    public async Task<IActionResult> Detay(int id, CancellationToken iptal = default)
    {
        var sonuc = await _randevuServisi.UyeninRandevuDetayiniGetirAsync(id, iptal);
        if (!sonuc.BasariliMi)
        {
            return sonuc.Durum == IslemDurumu.Yetkisiz ? Forbid() : NotFound();
        }

        return View(sonuc.Veri!);
    }

    /// <summary>
    /// P13 REST API hazırlanana kadar randevu formundaki hizmet/tarih değişikliğinde P08 uygunluk
    /// servisinden hesaplanan hekim ve 15 dakikalık saat seçeneklerini JSON olarak döndürür.
    /// </summary>
    [HttpGet("UygunSaatler")]
    public async Task<IActionResult> UygunSaatler(
        int hizmetId,
        DateOnly tarih,
        int? haricRandevuId = null,
        CancellationToken iptal = default)
    {
        var sonuc = await _uygunlukServisi.UygunSaatleriHesaplaAsync(
            hizmetId,
            tarih,
            haricRandevuId,
            iptal);

        if (!sonuc.BasariliMi)
        {
            return Json(new
            {
                basarili = false,
                hata = sonuc.HataMesaji ?? "Uygun saatler hesaplanamadı."
            });
        }

        var veri = sonuc.Veri!;
        var ucretTlMetni = ParaBirimiDonusturucu.KurustanTlMetnine(veri.UcretKurus);

        return Json(new
        {
            basarili = true,
            hizmetAdi = veri.HizmetAdi,
            sureDakika = veri.SureDakika,
            ucretTlMetni,
            hizmetOzeti = $"{veri.HizmetAdi} · {veri.SureDakika} dakika · {ucretTlMetni}",
            hekimler = veri.Hekimler.Select(h => new
            {
                veterinerId = h.VeterinerId,
                adSoyad = h.AdSoyad,
                unvan = h.Unvan,
                uygunSaatler = h.UygunSaatler.Select(s => new
                {
                    baslangic = s.BaslangicSaati.ToString("HH:mm", CultureInfo.InvariantCulture),
                    bitis = s.BitisSaati.ToString("HH:mm", CultureInfo.InvariantCulture),
                    etiket = $"{s.BaslangicSaati.ToString("HH:mm", CultureInfo.InvariantCulture)}–{s.BitisSaati.ToString("HH:mm", CultureInfo.InvariantCulture)}"
                })
            })
        });
    }

    /// <summary>
    /// Yeni randevu oluşturma formunu üyenin hayvanları, aktif hizmetler ve seçili güne ait
    /// uygun saat seçenekleriyle açar.
    /// </summary>
    [HttpGet("Olustur")]
    public async Task<IActionResult> Olustur(
        int? evcilHayvanId = null,
        int? hizmetId = null,
        DateOnly? klinikYerelTarihi = null,
        CancellationToken iptal = default)
    {
        var model = new RandevuFormViewModel
        {
            EvcilHayvanId = evcilHayvanId,
            HizmetId = hizmetId,
            KlinikYerelTarihi = klinikYerelTarihi ?? _saatServisi.BugunKlinikTarihi
        };

        await FormSecenekleriniYukleAsync(model, haricRandevuId: null, varsayilanSecimleriUygula: true, iptal);
        return View(model);
    }

    /// <summary>
    /// Formdan gelen randevu isteğini doğrular ve ortak <see cref="IRandevuServisi"/> üzerinden kaydeder.
    /// Form açıkken saat dolduysa kullanıcının seçimini korur, Türkçe doluluk açıklaması gösterir
    /// ve kalan uygun saatleri yeniden yükler.
    /// </summary>
    [HttpPost("Olustur")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Olustur(RandevuFormViewModel model, CancellationToken iptal = default)
    {
        // VIEWMODEL DOĞRULAMASI:
        // Önce DataAnnotations alan kuralları (hayvan, hizmet, tarih, hekim, saat zorunluluğu) denetlenir;
        // ardından saat metni 24 saatlik "HH:mm" biçimine çevrilerek servise geçmeden olası biçim hataları yakalanır.
        if (!ModelState.IsValid)
        {
            await FormSecenekleriniYukleAsync(model, haricRandevuId: null, varsayilanSecimleriUygula: false, iptal);
            return View(model);
        }

        if (!TimeOnly.TryParseExact(
                model.BaslangicSaati?.Trim(),
                "HH:mm",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var baslangicSaati))
        {
            ModelState.AddModelError(nameof(model.BaslangicSaati), "Lütfen geçerli bir başlangıç saati seçin.");
            await FormSecenekleriniYukleAsync(model, haricRandevuId: null, varsayilanSecimleriUygula: false, iptal);
            return View(model);
        }

        var sonuc = await _randevuServisi.RandevuOlusturAsync(
            new RandevuOlusturmaIstegi(
                model.EvcilHayvanId!.Value,
                model.HizmetId!.Value,
                model.VeterinerId!.Value,
                model.KlinikYerelTarihi!.Value,
                baslangicSaati),
            iptal);

        if (!sonuc.BasariliMi)
        {
            return await BasarisizRandevuFormuDonAsync(model, sonuc, haricRandevuId: null, iptal);
        }

        TempData["BasariMesaji"] = "Randevunuz 'Bekliyor' durumunda oluşturuldu.";
        return RedirectToAction(nameof(Detay), new { id = sonuc.Veri!.Id });
    }

    /// <summary>
    /// Yalnızca <see cref="RandevuDurumu.Bekliyor"/> durumundaki randevuyu düzenleme formunda açar.
    /// </summary>
    [HttpGet("Duzenle/{id:int}")]
    public async Task<IActionResult> Duzenle(
        int id,
        int? evcilHayvanId = null,
        int? hizmetId = null,
        DateOnly? klinikYerelTarihi = null,
        CancellationToken iptal = default)
    {
        var detaySonucu = await _randevuServisi.UyeninRandevuDetayiniGetirAsync(id, iptal);
        if (!detaySonucu.BasariliMi)
        {
            return detaySonucu.Durum == IslemDurumu.Yetkisiz ? Forbid() : NotFound();
        }

        var detay = detaySonucu.Veri!;
        if (detay.Durum != RandevuDurumu.Bekliyor)
        {
            TempData["HataMesaji"] = "Yalnızca Bekliyor durumundaki randevular düzenlenebilir.";
            return RedirectToAction(nameof(Detay), new { id });
        }

        var model = new RandevuFormViewModel
        {
            Id = detay.Id,
            EvcilHayvanId = evcilHayvanId ?? detay.EvcilHayvanId,
            HizmetId = hizmetId ?? detay.HizmetId,
            KlinikYerelTarihi = klinikYerelTarihi ?? detay.KlinikYerelTarihi,
            VeterinerId = detay.VeterinerId,
            BaslangicSaati = detay.BaslangicSaati.ToString("HH:mm", CultureInfo.InvariantCulture)
        };

        await FormSecenekleriniYukleAsync(model, haricRandevuId: id, varsayilanSecimleriUygula: false, iptal);
        return View(model);
    }

    /// <summary>
    /// Bekleyen randevudaki değişiklikleri ortak <see cref="IRandevuServisi"/> üzerinden kaydeder;
    /// çakışma durumunda seçimleri koruyarak güncel uygun saatleri yeniden sunar.
    /// </summary>
    [HttpPost("Duzenle/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Duzenle(
        int id,
        RandevuFormViewModel model,
        CancellationToken iptal = default)
    {
        model.Id = id;

        if (!ModelState.IsValid)
        {
            await FormSecenekleriniYukleAsync(model, haricRandevuId: id, varsayilanSecimleriUygula: false, iptal);
            return View(model);
        }

        if (!TimeOnly.TryParseExact(
                model.BaslangicSaati?.Trim(),
                "HH:mm",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var baslangicSaati))
        {
            ModelState.AddModelError(nameof(model.BaslangicSaati), "Lütfen geçerli bir başlangıç saati seçin.");
            await FormSecenekleriniYukleAsync(model, haricRandevuId: id, varsayilanSecimleriUygula: false, iptal);
            return View(model);
        }

        var sonuc = await _randevuServisi.BekleyenRandevuyuGuncelleAsync(
            new RandevuGuncellemeIstegi(
                id,
                model.EvcilHayvanId!.Value,
                model.HizmetId!.Value,
                model.VeterinerId!.Value,
                model.KlinikYerelTarihi!.Value,
                baslangicSaati),
            iptal);

        if (!sonuc.BasariliMi)
        {
            return await BasarisizRandevuFormuDonAsync(model, sonuc, haricRandevuId: id, iptal);
        }

        TempData["BasariMesaji"] = "Bekleyen randevu bilgileri güncellendi.";
        return RedirectToAction(nameof(Detay), new { id });
    }

    /// <summary>
    /// Bekleyen randevu için silme onayı ekranını gösterir; başkasının kaydında HTTP 404 döner.
    /// </summary>
    [HttpGet("Sil/{id:int}")]
    public async Task<IActionResult> Sil(int id, CancellationToken iptal = default)
    {
        var detaySonucu = await _randevuServisi.UyeninRandevuDetayiniGetirAsync(id, iptal);
        if (!detaySonucu.BasariliMi)
        {
            return detaySonucu.Durum == IslemDurumu.Yetkisiz ? Forbid() : NotFound();
        }

        return View(detaySonucu.Veri!);
    }

    /// <summary>
    /// Onaylanan bekleyen randevu silme isteğini ortak servise iletir ve saati yeniden serbest bırakır.
    /// </summary>
    [HttpPost("Sil/{id:int}")]
    [ActionName("Sil")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SilOnay(int id, CancellationToken iptal = default)
    {
        var sonuc = await _randevuServisi.BekleyenRandevuyuSilAsync(id, iptal);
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

            var detaySonucu = await _randevuServisi.UyeninRandevuDetayiniGetirAsync(id, iptal);
            if (!detaySonucu.BasariliMi)
            {
                return NotFound();
            }

            ModelState.AddModelError(string.Empty, sonuc.HataMesaji!);
            return View("Sil", detaySonucu.Veri!);
        }

        TempData["BasariMesaji"] = "Bekleyen randevu silindi ve saat aralığı yeniden serbest bırakıldı.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> BasarisizRandevuFormuDonAsync(
        RandevuFormViewModel model,
        IslemSonucu<RandevuDetayBilgisi> sonuc,
        int? haricRandevuId,
        CancellationToken iptal)
    {
        if (sonuc.Durum == IslemDurumu.Yetkisiz)
        {
            return Forbid();
        }

        if (haricRandevuId.HasValue && sonuc.Durum == IslemDurumu.Bulunamadi)
        {
            var mevcut = await _randevuServisi.UyeninRandevuDetayiniGetirAsync(haricRandevuId.Value, iptal);
            if (!mevcut.BasariliMi)
            {
                return NotFound();
            }
        }

        // SERVİS ÇAKIŞMASININ KULLANICI MESAJINA ÇEVRİLMESİ VE SEÇİMİN KORUNMASI:
        // Form açıkken başka bir oturum aynı saati doldurduğunda RandevuServisi IslemDurumu.Cakisma döner.
        // Bu satırlarda teknik durum kodu kullanıcıya açık Türkçe bir uyarıya çevrilir; kullanıcının seçtiği
        // hayvan, hizmet, tarih ve hekim korunurken dolu saat temizlenir ve P08 servisinden kalan taze
        // uygun saat seçenekleri yeniden formda sunulur.
        if (sonuc.Durum == IslemDurumu.Cakisma)
        {
            var mesaj = sonuc.HataMesaji
                ?? "Seçtiğiniz saat form açıkken başka bir randevu ile doldu. Aşağıdan kalan uygun saatlerden birini seçebilirsiniz.";
            model.DolulukUyarisi = mesaj;
            ModelState.Remove(nameof(model.BaslangicSaati));
            model.BaslangicSaati = null;
            ModelState.AddModelError(
                nameof(model.BaslangicSaati),
                "Seçtiğiniz saat dolduğu için yenilenen listeden başka bir uygun saat seçin.");
        }
        else
        {
            ModelState.AddModelError(sonuc.AlanAdi ?? string.Empty, sonuc.HataMesaji!);
        }

        await FormSecenekleriniYukleAsync(model, haricRandevuId, varsayilanSecimleriUygula: false, iptal);
        return View(model);
    }

    private async Task FormSecenekleriniYukleAsync(
        RandevuFormViewModel model,
        int? haricRandevuId,
        bool varsayilanSecimleriUygula,
        CancellationToken iptal)
    {
        var hayvanlarSonuc = await _hayvanServisi.UyeninHayvanlariniListeleAsync(iptal);
        model.UyeHayvanlari = hayvanlarSonuc.BasariliMi ? hayvanlarSonuc.Veri! : [];

        var tumHizmetler = await _hizmetServisi.TumHizmetleriListeleAsync(iptal);
        model.AktifHizmetler = tumHizmetler.Where(h => h.AktifMi).ToList();
        model.BugunKlinikTarihiIso = _saatServisi.BugunKlinikTarihi.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        if (varsayilanSecimleriUygula)
        {
            if (!model.EvcilHayvanId.HasValue && model.UyeHayvanlari.Count > 0)
            {
                model.EvcilHayvanId = model.UyeHayvanlari[0].Id;
            }

            if (!model.HizmetId.HasValue && model.AktifHizmetler.Count > 0)
            {
                var genelMuayene = model.AktifHizmetler
                    .FirstOrDefault(h => h.Ad.Contains("Genel Muayene", StringComparison.OrdinalIgnoreCase));
                model.HizmetId = (genelMuayene ?? model.AktifHizmetler[0]).Id;
            }
        }

        if (model.HizmetId.HasValue && model.KlinikYerelTarihi.HasValue)
        {
            var uygunlukSonucu = await _uygunlukServisi.UygunSaatleriHesaplaAsync(
                model.HizmetId.Value,
                model.KlinikYerelTarihi.Value,
                haricRandevuId,
                iptal);

            if (uygunlukSonucu.BasariliMi)
            {
                model.Uygunluk = uygunlukSonucu.Veri!;
                var u = model.Uygunluk;
                model.SeciliHizmetOzeti =
                    $"{u.HizmetAdi} · {u.SureDakika} dakika · {ParaBirimiDonusturucu.KurustanTlMetnine(u.UcretKurus)}";

                if (varsayilanSecimleriUygula && !model.VeterinerId.HasValue && u.Hekimler.Count > 0)
                {
                    var ilkUygunHekim = u.Hekimler.FirstOrDefault(h => h.UygunSaatler.Count > 0) ?? u.Hekimler[0];
                    model.VeterinerId = ilkUygunHekim.VeterinerId;
                }
            }
            else if (!string.IsNullOrWhiteSpace(uygunlukSonucu.HataMesaji))
            {
                ModelState.AddModelError(string.Empty, uygunlukSonucu.HataMesaji);
            }
        }
    }
}
