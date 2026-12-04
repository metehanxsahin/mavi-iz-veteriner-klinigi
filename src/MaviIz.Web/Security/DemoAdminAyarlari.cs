namespace MaviIz.Web.Security;

/// <summary>
/// Yalnızca yerel geliştirme (<c>Development</c>) ortamında kullanılacak ders yöneticisi hesabının
/// yapılandırma anahtarlarını temsil eden ayar sınıfı.
/// </summary>
/// <remarks>
/// Güvenlik gereği e-posta ve parola değerleri <c>appsettings.json</c> dosyasına veya kaynak koda konmaz;
/// geliştirici bilgisayarında <c>dotnet user-secrets</c> aracılığıyla <c>DemoAdmin:Email</c> ve
/// <c>DemoAdmin:Password</c> anahtarlarından okunur.
/// </remarks>
public sealed class DemoAdminAyarlari
{
    /// <summary>Yapılandırma dosyasındaki veya kullanıcı gizli deposundaki bölüm adı.</summary>
    public const string BolumAdi = "DemoAdmin";

    /// <summary>Yerel ders yöneticisinin e-posta adresi (<c>DemoAdmin:Email</c>).</summary>
    public string? Email { get; set; }

    /// <summary>Yerel ders yöneticisinin ilk kurulumda hashlenecek parolası (<c>DemoAdmin:Password</c>).</summary>
    public string? Password { get; set; }

    /// <summary>İlk kez oluşturulan demo yönetici kaydına yazılacak ad soyad bilgisi.</summary>
    public string AdSoyad { get; set; } = "Klinik Yöneticisi";
}
