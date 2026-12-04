namespace MaviIz.Web.Security;

/// <summary>
/// Mavi İz Veteriner Kliniği uygulamasında ASP.NET Core Identity üzerinden
/// tanımlanan üç temel kullanıcı rolünün sabit adlarını tutar.
/// </summary>
/// <remarks>
/// Rol adları denetleyici özniteliklerinde (<c>[Authorize(Roles = ...)]</c>),
/// başlangıç verisi kurulumunda ve kayıt akışında tek kaynaktan referans alınır;
/// böylece yazım hatası nedeniyle yetki kontrollerinin devre dışı kalması önlenir.
/// </remarks>
public static class Roller
{
    /// <summary>Klinik çalışma saatleri, hizmetler, veterinerler ve ciro raporlarını yöneten klinik yöneticisi rolü.</summary>
    public const string Admin = "Admin";

    /// <summary>Yalnızca kendisine atanan randevuları onaylayıp reddeden, muayene notu ve aşı kaydı giren hekim rolü.</summary>
    public const string Veteriner = "Veteriner";

    /// <summary>Kendi evcil hayvanlarını kaydeden ve uygun saatlere randevu alan hayvan sahibi rolü.</summary>
    public const string Uye = "Üye";

    /// <summary>Sistemin başlangıcında varlığı güvence altına alınan tüm standart rollerin salt okunur listesi.</summary>
    public static readonly IReadOnlyList<string> TumRoller = [Admin, Veteriner, Uye];
}
