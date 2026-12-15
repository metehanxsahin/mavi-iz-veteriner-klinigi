using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using MaviIz.Web.Models;
using MaviIz.Web.Security;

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
        var oturumAcikMi = User.Identity?.IsAuthenticated == true;
        var aktifRolEtiketi = oturumAcikMi ? AktifRolEtiketiniCoz() : null;
        var hizliIslemler = oturumAcikMi ? RolHizliIslemleriniOlustur() : [];

        // Model-görünüm ilişkisi: Denetleyici sayfanın ihtiyaç duyduğu veriyi tip güvenli
        // AnaSayfaViewModel içinde toplar; View(model) çağrısı bu nesneyi Views/Home/Index.cshtml
        // şablonundaki @Model özelliğine bağlar ve ortak _Layout.cshtml düzeniyle birleştirir.
        var model = new AnaSayfaViewModel
        {
            KlinikAdi = "Mavi İz Veteriner Kliniği",
            SistemBasligi = "Randevu ve Hasta Takip Sistemi",
            KisaAciklama = "Evcil hayvanlarınızın muayene, aşı takvimi ve hekim randevularını tek merkezden, çakışmasız ve güvenli biçimde takip edin.",
            CalismaSaatleriOzeti = "Hafta içi 09.00–12.00 · 13.00–17.00",
            OturumAcikMi = oturumAcikMi,
            KullaniciAdi = oturumAcikMi ? User.Identity?.Name : null,
            AktifRolEtiketi = aktifRolEtiketi,
            HizliIslemler = hizliIslemler,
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

    private string? AktifRolEtiketiniCoz()
    {
        if (User.IsInRole(Roller.Admin))
        {
            return Roller.Admin;
        }

        if (User.IsInRole(Roller.Veteriner))
        {
            return Roller.Veteriner;
        }

        return User.IsInRole(Roller.Uye) ? Roller.Uye : null;
    }

    // Giriş yaptıktan sonra kullanıcının rolüne göre en sık yapacağı işlemleri
    // veritabanına ek yük getirmeden oturum rollerinden üretir; son erişim denetimi
    // hedef denetleyicilerdeki [Authorize] ve servis katmanında yine uygulanır.
    private IReadOnlyList<HizliIslemOgesi> RolHizliIslemleriniOlustur()
    {
        var islemler = new List<HizliIslemOgesi>();

        if (User.IsInRole(Roller.Admin))
        {
            islemler.Add(new HizliIslemOgesi(
                "Yönetim Paneli",
                "Klinik özeti, ilk kurulum durumu ve tüm yönetim modüllerine tek merkezden erişin.",
                "Admin",
                "Index",
                "Panele Git",
                BirincilMi: true));
            islemler.Add(new HizliIslemOgesi(
                "Klinik Saatleri",
                "Kliniğin açık çalışma aralıklarını, öğle arasını ve kapalı günlerini düzenleyin.",
                "Admin",
                "Klinik",
                "Saatleri Düzenle"));
            islemler.Add(new HizliIslemOgesi(
                "Hizmet Yönetimi",
                "Muayene ve aşı hizmetlerinin dakika süresini ve TL ücret tarifesini yönetin.",
                "AdminHizmetler",
                "Index",
                "Hizmetleri Yönet"));
            islemler.Add(new HizliIslemOgesi(
                "Veteriner Hekimler",
                "Hekim profillerini hesaplara bağlayın, uzmanlık ve müsaitlik aralıklarını tanımlayın.",
                "AdminVeterinerler",
                "Index",
                "Hekimleri Yönet"));
            islemler.Add(new HizliIslemOgesi(
                "Randevu Onayları",
                "Klinikteki bekleyen randevuları onaylayın veya reddederek saatleri serbest bırakın.",
                "AdminRandevular",
                "Index",
                "Randevuları Gör"));
            islemler.Add(new HizliIslemOgesi(
                "Hizmet Ciro Raporları",
                "Tamamlanan randevuların hizmet bazlı adet ve kuruş/TL ciro dökümünü inceleyin.",
                "AdminRaporlar",
                "Index",
                "Raporu Aç"));
        }

        if (User.IsInRole(Roller.Veteriner))
        {
            islemler.Add(new HizliIslemOgesi(
                "Bekleyen Randevularım",
                "Size atanan bekleyen randevuları hızla inceleyip onaylayın veya reddedin.",
                "Veteriner",
                "Index",
                "Bekleyenleri Aç",
                BirincilMi: true,
                DurumParametresi: "Bekliyor"));
            islemler.Add(new HizliIslemOgesi(
                "Veteriner Paneli",
                "Tüm randevularınızı görüntüleyin, onaylı muayeneleri tamamlayıp klinik not yazın.",
                "Veteriner",
                "Index",
                "Paneline Git"));
            islemler.Add(new HizliIslemOgesi(
                "Aşı Kayıtları",
                "Tamamlanan muayenelerinize ait hastaların aşı geçmişini ve yaklaşan dozlarını yönetin.",
                "Asilar",
                "Index",
                "Aşıları Gör"));
            islemler.Add(new HizliIslemOgesi(
                "Yeni Aşı Kaydı",
                "Muayenesini tamamladığınız bir evcil hayvan için yeni aşı dozu ve rapel tarihi ekleyin.",
                "Asilar",
                "Olustur",
                "Aşı Kaydı Ekle"));
        }

        if (User.IsInRole(Roller.Uye))
        {
            islemler.Add(new HizliIslemOgesi(
                "Yeni Randevu Al",
                "Evcil hayvanınız için hizmet süresine uygun hekim ve boş saat seçerek randevu oluşturun.",
                "Randevularim",
                "Olustur",
                "Randevu Al",
                BirincilMi: true));
            islemler.Add(new HizliIslemOgesi(
                "Hayvanlarım",
                "Kayıtlı evcil hayvanlarınızın muayene notlarını, aşı takvimini ve kilosunu yönetin.",
                "Hayvanlarim",
                "Index",
                "Hayvanlarımı Gör"));
            islemler.Add(new HizliIslemOgesi(
                "Yeni Hayvan Ekle",
                "Ad, tür, ırk, doğum tarihi ve kilo (ör. 4,5 kg) bilgileriyle yeni dostunuzu kaydedin.",
                "Hayvanlarim",
                "Olustur",
                "Hayvan Ekle"));
            islemler.Add(new HizliIslemOgesi(
                "Randevularım",
                "Oluşturduğunuz randevuların onay durumunu takip edin, bekleyenleri taşıyın veya silin.",
                "Randevularim",
                "Index",
                "Randevularımı Gör"));
            islemler.Add(new HizliIslemOgesi(
                "API / MCP Belirteci",
                "Yapay zekâ asistanı veya REST istemcisi için 30 dakikalık kişisel erişim belirteci üretin.",
                "Hesap",
                "ErisimBelirteci",
                "Belirteç Al"));
        }

        return islemler;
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
