using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using MaviIz.Web.Models;

namespace MaviIz.Web.Controllers;

/// <summary>
/// Mavi İz Veteriner Kliniği uygulamasının herkese açık karşılama ve genel hata ekranlarını
/// yöneten MVC denetleyicisi.
/// </summary>
public class HomeController : Controller
{
    /// <summary>
    /// Ziyaretçiye kliniğin adını, çalışma düzenini ve rol akışlarını tanıtan ana sayfayı döndürür.
    /// </summary>
    /// <returns>
    /// <see cref="AnaSayfaViewModel"/> verisiyle bağlanmış <c>Views/Home/Index.cshtml</c> görünümü (HTTP 200).
    /// </returns>
    /// <remarks>
    /// Veri akışı: İstek <c>/</c> veya <c>/Home/Index</c> rotasıyla bu aksiyona ulaşır, aksiyon görünüm
    /// modelini hazırlar ve Razor motoruna iletir. Herkese açık karşılama ekranı olduğundan yetkilendirme
    /// kaynaklı bir ret koşulu yoktur; beklenmeyen sunucu hataları istek hattınca <see cref="Error"/> aksiyonuna yönlendirilir.
    /// </remarks>
    [HttpGet]
    public IActionResult Index()
    {
        // Model-görünüm ilişkisi: Denetleyici sayfanın ihtiyaç duyduğu veriyi tip güvenli
        // AnaSayfaViewModel içinde toplar; View(model) çağrısı bu nesneyi Views/Home/Index.cshtml
        // şablonundaki @Model özelliğine bağlar ve ortak _Layout.cshtml düzeniyle birleştirir.
        var model = new AnaSayfaViewModel
        {
            KlinikAdi = "Mavi İz Veteriner Kliniği",
            SistemBasligi = "Randevu ve Hasta Takip Sistemi",
            KisaAciklama = "Evcil hayvanlarınızın muayene, aşı takvimi ve hekim randevularını tek merkezden, çakışmasız ve güvenli biçimde takip edin.",
            CalismaSaatleriOzeti = "Hafta içi 09.00–12.00 · 13.00–17.00",
            OneCikanHizmetler =
            [
                new HizmetTanitimOgesi(
                    "Genel Muayene",
                    30,
                    "Kapsamlı fiziksel değerlendirme, kilo kontrolü ve hekim muayene notu kaydı."),
                new HizmetTanitimOgesi(
                    "Aşı Uygulaması",
                    15,
                    "Koruyucu aşı uygulaması, geçmiş kayıt takibi ve bir sonraki doz tarihinin planlanması."),
                new HizmetTanitimOgesi(
                    "Diş ve Bakım Kontrolleri",
                    30,
                    "Uzmanlık alanına uygun veteriner hekimlerle planlı ağız, tüy ve genel bakım işlemleri.")
            ]
        };

        return View(model);
    }

    /// <summary>
    /// İşlenemeyen bir çalışma zamanı hatası oluştuğunda kullanıcıya izleme kimliği içeren Türkçe hata ekranını gösterir.
    /// </summary>
    /// <returns>İstek izleme kimliğini taşıyan <c>Views/Shared/Error.cshtml</c> görünümü.</returns>
    /// <remarks>
    /// Veri akışı: Etkin <see cref="Activity"/> veya <see cref="HttpContext.TraceIdentifier"/> üzerinden
    /// tekil istek kimliği okunur. Önbellekleme tamamen kapatılır; aksi hâlde geçici bir arıza düzeldikten
    /// sonra bile tarayıcı önbellekten eski hata sayfasını göstermeye devam edebilir.
    /// </remarks>
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel
        {
            RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier
        });
    }
}
