using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.WebEncoders;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Mcp;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

var builder = WebApplication.CreateBuilder(args);

// 1. Bağımlılıkların Kaydı (Dependency Injection):
// Zaman ve klinik saat dilimi servislerini tekil (Singleton) olarak kaydeder; böylece tüm uygulama
// boyunca İstanbul saat dilimi ("Europe/Istanbul" / "Turkey Standard Time") tek kaynaktan çözülür.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IKlinikSaatServisi, KlinikSaatServisi>();

// EF Core SQLite veritabanı bağlamını kaydeder. Bağlantı dizesi IConfiguration üzerinden
// gecikmeli (lazy) çözülür; böylece geliştirme ortamındaki appsettings / user-secrets ve
// testlerdeki geçici SQLite yapılandırmaları tam olarak birleştikten sonra okunur.
builder.Services.AddDbContext<ApplicationDbContext>((hizmetSaglayici, options) =>
{
    var yapilandirma = hizmetSaglayici.GetRequiredService<IConfiguration>();
    var baglantiDizesi = yapilandirma.GetConnectionString("DefaultConnection")
        ?? "Data Source=maviiz.db";
    options.UseSqlite(baglantiDizesi);
});

// ASP.NET Core Identity servislerini (kullanıcı, rol, parola politikası ve Türkçe hata mesajları)
// kaydeder. Normal üyelikte en az 6 karakter, büyük harf, küçük harf ve rakam zorunludur.
builder.Services.AddIdentity<UygulamaKullanicisi, IdentityRole>(options =>
    {
        options.Password.RequiredLength = 6;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = false;

        options.User.RequireUniqueEmail = true;
        options.SignIn.RequireConfirmedAccount = false;

        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddErrorDescriber<TurkceIdentityErrorDescriber>()
    .AddDefaultTokenProviders();

// Oturum çerezi ayarları: MVC sayfa isteklerinde kimliği doğrulanmamış kullanıcıyı /Hesap/Giris'e,
// yetkisi yetersiz oturumları ise /Hesap/ErisimEngellendi ekranına yönlendirir.
// Kritik karar: /api ile başlayan REST API uçlarında HTML giriş sayfasına 302 yönlendirmesi yapmak
// yerine doğrudan HTTP 401 (Unauthorized) ve HTTP 403 (Forbidden) durum kodları döndürülür; böylece
// JavaScript fetch/AJAX ve dış API istemcileri yetki durumunu doğru durum koduyla okuyabilir.
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Hesap/Giris";
    options.LogoutPath = "/Hesap/Cikis";
    options.AccessDeniedPath = "/Hesap/ErisimEngellendi";
    options.Cookie.Name = "MaviIz.Oturum";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.SlidingExpiration = true;
    options.Events.OnRedirectToLogin = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) ||
            context.Request.Path.StartsWithSegments("/mcp", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) ||
            context.Request.Path.StartsWithSegments("/mcp", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
});

// Yerel kısa ömürlü Identity bearer belirteç şeması:
// MVC ekranları varsayılan Identity çerez şemasını (IdentityConstants.ApplicationScheme) kullanmaya
// devam eder; API yazma ucu (POST /api/randevular) ve MCP sunucusu ise bu kısa ömürlü bearer
// şemasını doğrulayarak tarayıcı çerezinden bağımsız yetkili çağrı kabul eder.
builder.Services.AddAuthentication()
    .AddBearerToken(IdentityConstants.BearerScheme, options =>
    {
        options.BearerTokenExpiration = TimeSpan.FromMinutes(30);
        options.RefreshTokenExpiration = TimeSpan.FromHours(1);
    });

// Yetkilendirme politikaları:
// - YalnizCerez: Kısa ömürlü bearer belirteci üreten uçta yalnızca gerçek tarayıcı oturumu kabul edilir.
// - YalnizBearer: API yazma ucunda (ve MCP'de) yalnızca kısa ömürlü bearer belirteci zorunlu tutulur.
// - CerezVeyaBearer: API okuma uçlarında hem bearer belirteci hem tarayıcı çereziyle erişim sağlanır.
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(KimlikPolitikalari.YalnizCerez, politika =>
        politika.AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
            .RequireAuthenticatedUser());

    options.AddPolicy(KimlikPolitikalari.YalnizBearer, politika =>
        politika.AddAuthenticationSchemes(IdentityConstants.BearerScheme)
            .RequireAuthenticatedUser());

    options.AddPolicy(KimlikPolitikalari.CerezVeyaBearer, politika =>
        politika.AddAuthenticationSchemes(
                IdentityConstants.BearerScheme,
                IdentityConstants.ApplicationScheme)
            .RequireAuthenticatedUser());

    // MCP uç noktası yalnız kısa ömürlü Identity bearer belirtecini ve Üye rolünü kabul eder;
    // belirteçsiz veya tarayıcı çerezli anonim çağrılar /mcp kapısından HTTP 401 ile geri döner,
    // Admin/Veteriner gibi Üye dışı roller ise HTTP 403 ile reddedilir.
    options.AddPolicy(KimlikPolitikalari.McpUyeBearer, politika =>
        politika.AddAuthenticationSchemes(IdentityConstants.BearerScheme)
            .RequireAuthenticatedUser()
            .RequireRole(Roller.Uye));
});

// Servislerin oturum sahibinin kimliğini istemci parametresinden değil, güvenilir HTTP bağlamından
// (ClaimsPrincipal) okuyabilmesi için erişici ve oturum servisini kaydeder.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IOturumKullaniciServisi, OturumKullaniciServisi>();

// Klinik çalışma aralıkları, hizmet CRUD, veteriner hekim, üye evcil hayvan ve randevu uygunluk iş kurallarını yöneten ortak servisleri kaydeder.
builder.Services.AddScoped<IKlinikYonetimServisi, KlinikYonetimServisi>();
builder.Services.AddScoped<IHizmetYonetimServisi, HizmetYonetimServisi>();
builder.Services.AddScoped<IVeterinerYonetimServisi, VeterinerYonetimServisi>();
builder.Services.AddScoped<IEvcilHayvanServisi, EvcilHayvanServisi>();
builder.Services.AddScoped<IRandevuUygunlukServisi, RandevuUygunlukServisi>();
builder.Services.AddScoped<IRandevuServisi, RandevuServisi>();
builder.Services.AddScoped<IAsiKaydiServisi, AsiKaydiServisi>();
builder.Services.AddScoped<IHizmetRaporServisi, HizmetRaporServisi>();

// Uygulama açılışında üç rolü çoğaltmadan oluşturan ve yalnız yerel geliştirme ortamında
// tanımlıysa demo yönetici hesabını ilk kez ekleyen barındırılan hizmeti kaydeder.
builder.Services.AddHostedService<KimlikBaslangicHizmeti>();

// MVC denetleyicilerini (Controller) ve Razor görünümlerini (View) uygulama konteynerine ekler.
// Kritik karar: Tarayıcıda JavaScript kapalıyken veya doğrudan HTTP isteği geldiğinde ASP.NET Core
// model bağlayıcısının üreteceği sayı/tarih dönüştürme hataları varsayılan olarak İngilizce gelir
// ("The value '...' is not valid..."). ModelBindingMessageProvider burada Türkçeleştirilerek sunucu
// tarafında her koşulda anlaşılır Türkçe alan hataları üretilmesi sağlanır.
builder.Services.AddControllersWithViews(options =>
{
    var mesaj = options.ModelBindingMessageProvider;
    mesaj.SetValueMustBeANumberAccessor(_ => "Bu alan geçerli bir sayı olmalıdır.");
    mesaj.SetNonPropertyValueMustBeANumberAccessor(() => "Girilen değer geçerli bir sayı olmalıdır.");
    mesaj.SetAttemptedValueIsInvalidAccessor((deger, alan) => $"'{deger}' değeri {alan} alanı için geçerli değil.");
    mesaj.SetNonPropertyAttemptedValueIsInvalidAccessor(deger => $"'{deger}' değeri bu alan için geçerli değil.");
    mesaj.SetValueIsInvalidAccessor(deger => $"'{deger}' değeri geçerli değil.");
    mesaj.SetUnknownValueIsInvalidAccessor(alan => $"{alan} alanı için girilen değer geçersiz.");
    mesaj.SetNonPropertyUnknownValueIsInvalidAccessor(() => "Girilen değer geçersiz.");
    mesaj.SetValueMustNotBeNullAccessor(_ => "Bu alan zorunludur.");
    mesaj.SetMissingBindRequiredValueAccessor(alan => $"{alan} alanı zorunludur.");
    mesaj.SetMissingKeyOrValueAccessor(() => "Bu alan zorunludur.");
    mesaj.SetMissingRequestBodyRequiredValueAccessor(() => "İstek gövdesi boş olamaz.");
});

// MCP SUNUCUSU VE STREAMABLE HTTP TAŞIMA KAYDI:
// ModelContextProtocol.AspNetCore (2.4.1) paketiyle aynı Web uygulaması içinde MCP sunucusu açılır.
// Durumsuz (Stateless) Streamable HTTP kipi sayesinde her araç çağrısında o HTTP isteğinin kendi
// Authorization: Bearer <belirteç> başlığına ait HttpContext ve ClaimsPrincipal kimliği korunur.
builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new Implementation
        {
            Name = "MaviIz.VeterinerKlinigi.Mcp",
            Version = "1.0.0"
        };
    })
    .WithHttpTransport(options =>
    {
        options.SessionMode = HttpServerSessionMode.Stateless;
    })
    .WithTools<MaviIzMcpAraclari>();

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

// Yetkilendirme sırası kararı:
// Önce UseAuthentication() gelen çerezden kullanıcının kim olduğunu çözer (oturum açma denetimi);
// ardından UseAuthorization() bu kimliğin hedef action'daki [Authorize(Roles = ...)] koşuluna
// yetkili olup olmadığını denetler. UseAuthentication() unutulursa oturumlu Admin bile anonim sayılır.
app.UseAuthentication();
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

// YETKİLİ MCP UÇ NOKTASI (/mcp):
// Kimlik doğrulaması burada, HTTP isteği araçlara ulaşmadan önce KimlikPolitikalari.McpUyeBearer
// politikasıyla gerçekleşir. İstek geçerli bir Üye bearer belirteci taşımıyorsa 401/403 döner;
// doğrulama geçtiğinde HttpContext.User talepleri aracın çağırdığı ortak servislere aktarılır.
app.MapMcp("/mcp").RequireAuthorization(KimlikPolitikalari.McpUyeBearer);

app.Run();

/// <summary>
/// Bütünleştirme testlerinde <c>WebApplicationFactory&lt;Program&gt;</c> üzerinden uygulamanın
/// gerçek HTTP istek hattıyla bellek içinde başlatılabilmesini sağlayan giriş sınıfı.
/// </summary>
public partial class Program;
