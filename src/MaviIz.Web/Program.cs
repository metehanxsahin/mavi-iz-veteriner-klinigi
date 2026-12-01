using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.Extensions.WebEncoders;

var builder = WebApplication.CreateBuilder(args);

// 1. Bağımlılıkların Kaydı (Dependency Injection):
// MVC denetleyicilerini (Controller) ve Razor görünümlerini (View) uygulama konteynerine ekler.
builder.Services.AddControllersWithViews();

// Kritik karar: Razor varsayılan olarak ASCII dışındaki Türkçe harfleri (İ, ğ, ş, ü, ö, ç) HTML varlık
// koduna (ör. &#x130;) dönüştürür. Latin-1 ve Latin Extended-A aralıklarına izin vererek HTML etiket
// kaçışını (<, >, &, ", ') XSS'e karşı korurken "Mavi İz Veteriner Kliniği" gibi Türkçe metinlerin
// HTTP yanıt gövdesinde doğrudan okunabilir UTF-8 olarak üretilmesini sağlıyoruz.
builder.Services.Configure<WebEncoderOptions>(options =>
{
    options.TextEncoderSettings = new TextEncoderSettings(
        UnicodeRanges.BasicLatin,
        UnicodeRanges.Latin1Supplement,
        UnicodeRanges.LatinExtendedA);
});

var app = builder.Build();

// 2. HTTP İstek Hattı (Middleware Pipeline):
// Geliştirme dışı ortamlarda iç istisna ayrıntılarını gizleyip kullanıcıyı Türkçe hata ekranına
// yönlendirir ve tarayıcıya HTTPS zorunluluğunu (HSTS) bildirir.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthorization();
app.MapStaticAssets();

// 3. Varsayılan MVC Rotası:
// Gelen URL'yi "{controller}/{action}/{id?}" şablonuna göre çözümler.
// Sınır örneği: Tarayıcı kök adres olan "/" yolunu istediğinde parça verilmediği için varsayılan
// olarak HomeController.Index() çalışır; hiçbir denetleyiciyle eşleşmeyen "/TanimsizBolum/Sayfa"
// gibi bir adreste ise rota eşleşmez ve istemciye HTTP 404 (Bulunamadı) yanıtı döner.
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();

/// <summary>
/// Bütünleştirme testlerinde <c>WebApplicationFactory&lt;Program&gt;</c> üzerinden uygulamanın
/// gerçek HTTP istek hattıyla bellek içinde başlatılabilmesini sağlayan giriş sınıfı.
/// </summary>
public partial class Program;
