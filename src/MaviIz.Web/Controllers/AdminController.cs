using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MaviIz.Web.Data;
using MaviIz.Web.Models.Admin;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

namespace MaviIz.Web.Controllers;

/// <summary>
/// Mavi İz Veteriner Kliniği yönetim panelini, tek kliniğin başlatılmasını ve haftalık
/// çalışma saatlerinin yönetimini sunan, yalnızca <see cref="Roller.Admin"/> rolüne açık denetleyici.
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
    private readonly IKlinikYonetimServisi _klinikYonetimServisi;
    private readonly IKlinikSaatServisi _saatServisi;

    /// <summary>
    /// Veritabanı bağlamını, oturum servisini ve klinik yönetim servislerini alır.
    /// </summary>
    public AdminController(
        ApplicationDbContext baglam,
        IOturumKullaniciServisi oturumKullaniciServisi,
        IKlinikYonetimServisi klinikYonetimServisi,
        IKlinikSaatServisi saatServisi)
    {
        _baglam = baglam;
        _oturumKullaniciServisi = oturumKullaniciServisi;
        _klinikYonetimServisi = klinikYonetimServisi;
        _saatServisi = saatServisi;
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
        var klinik = await _klinikYonetimServisi.TekKlinigiGetirAsync(iptal);

        var model = new AdminPanelViewModel
        {
            YoneticiKullaniciId = yoneticiId,
            YoneticiEposta = yoneticiEposta,
            KlinikBaslatildiMi = klinik is not null,
            KlinikAdi = klinik?.Ad ?? "Henüz başlatılmadı",
            ToplamKullaniciSayisi = await _baglam.Users.CountAsync(iptal),
            ToplamHizmetSayisi = await _baglam.Hizmetler.CountAsync(iptal),
            ToplamVeterinerSayisi = await _baglam.Veterinerler.CountAsync(iptal),
            ToplamHayvanSayisi = await _baglam.EvcilHayvanlar.CountAsync(iptal)
        };

        return View(model);
    }

    /// <summary>
    /// Tek kliniğin bilgilerini ve haftalık çalışma saatleri ekranını görüntüler.
    /// Boş veritabanında yöneticiye tek kliniği başlatma formu sunar.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Klinik(CancellationToken iptal = default)
    {
        var model = await KlinikGorunumModeliOlusturAsync(iptal: iptal);
        return View(model);
    }

    /// <summary>
    /// Tek kliniği ilk kez başlatır veya adını, adresini ve telefonunu günceller.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Klinik(KlinikBilgiFormViewModel model, CancellationToken iptal = default)
    {
        if (!ModelState.IsValid)
        {
            return View("Klinik", await KlinikGorunumModeliOlusturAsync(klinikBilgi: model, iptal: iptal));
        }

        var sonuc = await _klinikYonetimServisi.KlinikBilgileriniKaydetAsync(
            model.Ad,
            model.Adres,
            model.Telefon,
            iptal);

        if (!sonuc.BasariliMi)
        {
            ModelState.AddModelError(sonuc.AlanAdi ?? string.Empty, sonuc.HataMesaji!);
            return View("Klinik", await KlinikGorunumModeliOlusturAsync(klinikBilgi: model, iptal: iptal));
        }

        TempData["BasariMesaji"] = "Klinik bilgileri kaydedildi.";
        return RedirectToAction(nameof(Klinik));
    }

    /// <summary>
    /// Haftanın seçilen gününe yeni bir açık çalışma zaman aralığı ekler.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CalismaAraligiEkle(CalismaAraligiFormViewModel model, CancellationToken iptal = default)
    {
        if (!ModelState.IsValid || !model.BaslangicSaati.HasValue || !model.BitisSaati.HasValue)
        {
            return View("Klinik", await KlinikGorunumModeliOlusturAsync(yeniAralik: model, iptal: iptal));
        }

        var sonuc = await _klinikYonetimServisi.CalismaAraligiEkleAsync(
            model.Gun,
            model.BaslangicSaati.Value,
            model.BitisSaati.Value,
            iptal);

        if (!sonuc.BasariliMi)
        {
            ModelState.AddModelError(sonuc.AlanAdi ?? string.Empty, sonuc.HataMesaji!);
            return View("Klinik", await KlinikGorunumModeliOlusturAsync(yeniAralik: model, iptal: iptal));
        }

        TempData["BasariMesaji"] = $"{GunYardimcisi.TurkceGunAdi(model.Gun)} günü için {model.BaslangicSaati.Value:HH\\:mm}–{model.BitisSaati.Value:HH\\:mm} çalışma aralığı eklendi.";
        return RedirectToAction(nameof(Klinik));
    }

    /// <summary>
    /// Kliniğin haftalık çalışma takviminden seçilen zaman aralığını kaldırır.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CalismaAraligiSil(int id, CancellationToken iptal = default)
    {
        var sonuc = await _klinikYonetimServisi.CalismaAraligiSilAsync(id, iptal);
        if (!sonuc.BasariliMi)
        {
            TempData["HataMesaji"] = sonuc.HataMesaji;
        }
        else
        {
            TempData["BasariMesaji"] = "Çalışma aralığı kaldırıldı.";
        }

        return RedirectToAction(nameof(Klinik));
    }

    private async Task<KlinikAyarlariViewModel> KlinikGorunumModeliOlusturAsync(
        KlinikBilgiFormViewModel? klinikBilgi = null,
        CalismaAraligiFormViewModel? yeniAralik = null,
        CancellationToken iptal = default)
    {
        var klinik = await _klinikYonetimServisi.TekKlinigiGetirAsync(iptal);

        return new KlinikAyarlariViewModel
        {
            KlinikBaslatildiMi = klinik is not null,
            SaatDilimi = klinik?.SaatDilimi ?? _saatServisi.SaatDilimiKimligi,
            KlinikBilgi = klinikBilgi ?? new KlinikBilgiFormViewModel
            {
                Ad = klinik?.Ad ?? "Mavi İz Veteriner Kliniği",
                Adres = klinik?.Adres,
                Telefon = klinik?.Telefon
            },
            YeniAralik = yeniAralik ?? new CalismaAraligiFormViewModel(),
            CalismaAraliklari = klinik?.CalismaAraliklari.ToList() ?? []
        };
    }
}
