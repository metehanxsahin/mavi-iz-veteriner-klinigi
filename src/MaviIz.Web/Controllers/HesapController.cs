using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Models.Hesap;
using MaviIz.Web.Security;

namespace MaviIz.Web.Controllers;

/// <summary>
/// ASP.NET Core Identity üzerinden Türkçe kullanıcı kaydı (açık üyelik), oturum açma,
/// güvenli çıkış ve yetkisiz erişim geri bildirim ekranlarını yöneten denetleyici.
/// </summary>
public class HesapController : Controller
{
    private readonly UserManager<UygulamaKullanicisi> _kullaniciYoneticisi;
    private readonly SignInManager<UygulamaKullanicisi> _oturumYoneticisi;

    /// <summary>
    /// Kullanıcı ve oturum yöneticilerini bağımlılık enjeksiyonuyla alır.
    /// </summary>
    /// <param name="kullaniciYoneticisi">Identity kullanıcı ve rol yöneticisi.</param>
    /// <param name="oturumYoneticisi">Identity çerez oturumu yöneticisi.</param>
    public HesapController(
        UserManager<UygulamaKullanicisi> kullaniciYoneticisi,
        SignInManager<UygulamaKullanicisi> oturumYoneticisi)
    {
        _kullaniciYoneticisi = kullaniciYoneticisi;
        _oturumYoneticisi = oturumYoneticisi;
    }

    /// <summary>
    /// Hayvan sahibi (Üye) kayıt formunu görüntüler.
    /// </summary>
    /// <param name="returnUrl">Kayıt sonrası dönülecek isteğe bağlı yerel adres.</param>
    /// <returns>Kayıt Razor görünümü.</returns>
    [HttpGet]
    public IActionResult Kayit(string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;
        return View(new KayitViewModel());
    }

    /// <summary>
    /// Yeni bir hayvan sahibi hesabı oluşturur ve yalnızca <see cref="Roller.Uye"/> rolünü atar.
    /// </summary>
    /// <param name="model">Formdan gelen ad soyad, e-posta ve parola bilgileri.</param>
    /// <param name="returnUrl">Kayıt tamamlandığında güvenli yerel yönlendirme adresi.</param>
    /// <returns>Başarıda ana sayfaya veya yerel adrese yönlendirme; doğrulama/parola hatasında kayıt formu.</returns>
    /// <remarks>
    /// Veri akışı: Form doğrulaması geçtikten sonra <see cref="UserManager{TUser}.CreateAsync(TUser, string)"/>
    /// Identity parola kurallarını (en az 6 karakter, rakam, küçük/büyük harf) uygular; kısa veya
    /// zayıf parola Türkçe hata mesajlarıyla reddedilir. Ardından sunucu kullanıcıya yalnızca
    /// <see cref="Roller.Uye"/> rolünü bağlar.
    /// </remarks>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Kayit(KayitViewModel model, string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var temizEposta = model.Eposta.Trim();
        var yeniKullanici = new UygulamaKullanicisi
        {
            UserName = temizEposta,
            Email = temizEposta,
            AdSoyad = model.AdSoyad.Trim()
        };

        // Parola burada doğrudan CreateAsync(kullanici, parola) aşırı yüküne verilir; böylece
        // normal üyelik formunda küresel Identity parola kuralları eksiksiz uygulanır ve üç karakterli
        // kısa ders parolası gibi zayıf parolalar sunucu tarafından reddedilir.
        var olusturmaSonucu = await _kullaniciYoneticisi.CreateAsync(yeniKullanici, model.Parola);
        if (!olusturmaSonucu.Succeeded)
        {
            foreach (var hata in olusturmaSonucu.Errors)
            {
                ModelState.AddModelError(string.Empty, hata.Description);
            }

            return View(model);
        }

        // KRİTİK YETKİ KARARI — Açık üyelikte Üye rolünün sunucuda verilmesi:
        // İstemci form gövdesine gizli bir "Rol=Admin" veya "Rol=Veteriner" alanı eklese bile
        // sunucu bunu kesinlikle dikkate almaz; rol ataması yalnız burada sabit Roller.Uye değeriyle
        // yapılır. Böylece açık kayıt üzerinden yetki yükseltme olasılığı kapatılır.
        var rolSonucu = await _kullaniciYoneticisi.AddToRoleAsync(yeniKullanici, Roller.Uye);
        if (!rolSonucu.Succeeded)
        {
            // Rol ataması başarısız olursa rolsüz (yetim) kullanıcı bırakmamak için kaydı geri alırız.
            await _kullaniciYoneticisi.DeleteAsync(yeniKullanici);
            foreach (var hata in rolSonucu.Errors)
            {
                ModelState.AddModelError(string.Empty, hata.Description);
            }

            return View(model);
        }

        await _oturumYoneticisi.SignInAsync(yeniKullanici, isPersistent: false);
        return YerelAdreseYonlendir(returnUrl);
    }

    /// <summary>
    /// Kullanıcı giriş formunu gösterir.
    /// </summary>
    /// <param name="returnUrl">Yetkilendirme yönlendirmesinden gelen dönüş adresi.</param>
    /// <returns>Giriş Razor görünümü.</returns>
    [HttpGet]
    public IActionResult Giris(string? returnUrl = null)
    {
        return View(new GirisViewModel { DonusAdresi = returnUrl });
    }

    /// <summary>
    /// E-posta ve parola ile kimlik doğrulaması yaparak oturum çerezini başlatır.
    /// </summary>
    /// <param name="model">Giriş formundan gelen kimlik bilgileri.</param>
    /// <returns>Başarıda hedef yerel adres; hata veya kilitte giriş formu.</returns>
    /// <remarks>
    /// Önemli ret koşulu: E-posta bulunamadığında ya da parola uyuşmadığında hesap varlığını
    /// sızdırmamak için her iki durumda da aynı genel Türkçe hata mesajı döndürülür.
    /// </remarks>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Giris(GirisViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var temizEposta = model.Eposta.Trim();
        var kullanici = await _kullaniciYoneticisi.FindByEmailAsync(temizEposta);
        if (kullanici is null)
        {
            ModelState.AddModelError(string.Empty, "E-posta adresi veya parola hatalı.");
            return View(model);
        }

        var girisSonucu = await _oturumYoneticisi.PasswordSignInAsync(
            kullanici,
            model.Parola,
            model.BeniHatirla,
            lockoutOnFailure: true);

        if (girisSonucu.Succeeded)
        {
            return YerelAdreseYonlendir(model.DonusAdresi);
        }

        if (girisSonucu.IsLockedOut)
        {
            ModelState.AddModelError(
                string.Empty,
                "Çok sayıda hatalı giriş denemesi nedeniyle hesabınız geçici olarak kilitlendi. Lütfen birkaç dakika sonra tekrar deneyin.");
            return View(model);
        }

        ModelState.AddModelError(string.Empty, "E-posta adresi veya parola hatalı.");
        return View(model);
    }

    /// <summary>
    /// Oturumu kapatır ve çerezi sonlandırır.
    /// </summary>
    /// <returns>Ana sayfaya yönlendirme.</returns>
    /// <remarks>
    /// Çıkış işlemi yalnızca POST ve <c>ValidateAntiForgeryToken</c> koruması ile kabul edilir;
    /// böylece dış bir sayfadaki sahte bağlantı üzerinden kullanıcının oturumu habersiz sonlandırılamaz.
    /// </remarks>
    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cikis()
    {
        await _oturumYoneticisi.SignOutAsync();
        return RedirectToAction("Index", "Home");
    }

    /// <summary>
    /// Yerelde oturum açmış kullanıcının kendi kısa ömürlü (30 dakika) API/MCP erişim
    /// belirtecini alabileceği bilgi ve üretme sayfasını açar.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = KimlikPolitikalari.YalnizCerez)]
    public async Task<IActionResult> ErisimBelirteci()
    {
        var kullanici = await _kullaniciYoneticisi.GetUserAsync(User);
        if (kullanici is null)
        {
            return Challenge(IdentityConstants.ApplicationScheme);
        }

        var roller = await _kullaniciYoneticisi.GetRolesAsync(kullanici);
        ViewData["KullaniciEposta"] = kullanici.Email ?? kullanici.UserName;
        ViewData["KullaniciRoller"] = string.Join(", ", roller);
        return View();
    }

    /// <summary>
    /// Yerelde Identity çereziyle giriş yapmış kullanıcı için 30 dakika geçerli kısa ömürlü
    /// Identity bearer erişim belirteci (<see cref="IdentityConstants.BearerScheme"/>) üretir.
    /// </summary>
    /// <remarks>
    /// Güvenlik ve kimlik bağlama açıklaması:
    /// 1) Bu işlem yalnız Identity çerez şemasıyla doğrulanmış bir oturumdan
    ///    (<c>[Authorize(AuthenticationSchemes = IdentityConstants.ApplicationScheme)]</c>) ve
    ///    geçerli <c>ValidateAntiForgeryToken</c> doğrulamasıyla çağrılabilir; haricî siteler gizlice
    ///    belirteç isteyemez.
    /// 2) İstemci gövdesinden hiçbir kullanıcı kimliği, e-posta veya rol parametresi alınmaz.
    ///    Kimlik doğrudan oturum çerezindeki <c>User</c> taleplerinden
    ///    (<see cref="UserManager{TUser}.GetUserAsync"/>) okunur ve
    ///    <see cref="SignInManager{TUser}.CreateUserPrincipalAsync"/> ile veritabanındaki güncel
    ///    kullanıcı kimliği (<c>NameIdentifier</c>), roller ve güvenlik damgası (<c>SecurityStamp</c>)
    ///    yeni bearer biletine bağlanır.
    /// 3) <c>SignIn(..., IdentityConstants.BearerScheme)</c> sonucunda ASP.NET Core bearer işleyicisi
    ///    şifrelenmiş kısa ömürlü belirteci JSON olarak döndürür; üretilen gizli değer asla sunucu
    ///    günlüklerine, veritabanına veya örnek çıktılara yazılmaz ve yanıt <c>no-store</c> ile korunur.
    /// </remarks>
    [HttpPost]
    [Authorize(Policy = KimlikPolitikalari.YalnizCerez)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ErisimBelirteciOlustur()
    {
        var kullanici = await _kullaniciYoneticisi.GetUserAsync(User);
        if (kullanici is null)
        {
            return Unauthorized();
        }

        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";

        var kimlik = await _oturumYoneticisi.CreateUserPrincipalAsync(kullanici);
        return SignIn(kimlik, authenticationScheme: IdentityConstants.BearerScheme);
    }

    /// <summary>
    /// Kimliği doğrulanmış ancak rolü yetersiz bir kullanıcı yetkisiz bir sayfayı açmaya
    /// çalıştığında gösterilen HTTP 403 Erişim Engellendi sayfasını döndürür.
    /// </summary>
    /// <param name="returnUrl">Erişilmek istenen adres.</param>
    /// <returns>403 durum kodlu erişim engellendi görünümü.</returns>
    [HttpGet]
    public IActionResult ErisimEngellendi(string? returnUrl = null)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        ViewData["ReturnUrl"] = returnUrl;
        return View();
    }

    private IActionResult YerelAdreseYonlendir(string? donusAdresi)
    {
        // Açık yönlendirme (Open Redirect) koruması: Yalnız uygulama içindeki yerel URL'lere izin verilir.
        if (!string.IsNullOrWhiteSpace(donusAdresi) && Url.IsLocalUrl(donusAdresi))
        {
            return LocalRedirect(donusAdresi);
        }

        return RedirectToAction("Index", "Home");
    }
}
