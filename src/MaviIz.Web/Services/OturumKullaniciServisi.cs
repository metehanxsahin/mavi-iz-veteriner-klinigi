using System.Security.Claims;

namespace MaviIz.Web.Services;

/// <summary>
/// <see cref="IHttpContextAccessor"/> üzerinden geçerli HTTP isteğinin doğrulanmış
/// <see cref="ClaimsPrincipal"/> nesnesini okuyarak güvenilir kullanıcı kimliği sunan servis.
/// </summary>
/// <remarks>
/// Amaç: Hayvanlarım, Randevularım, REST API ve MCP katmanları sahip veya yönetici kimliğini
/// hiçbir zaman URL parametresinden ya da gizli form alanından almaz; her zaman oturum çerezi
/// veya bearer belirteciyle imzalanmış sunucu taleplerinden (<see cref="ClaimTypes.NameIdentifier"/>) okur.
/// </remarks>
public sealed class OturumKullaniciServisi : IOturumKullaniciServisi
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <summary>
    /// HTTP bağlam erişicisiyle oturum kullanıcısı servisini başlatır.
    /// </summary>
    /// <param name="httpContextAccessor">Geçerli isteğin <see cref="HttpContext"/> erişicisi.</param>
    public OturumKullaniciServisi(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    private ClaimsPrincipal? Kullanici => _httpContextAccessor.HttpContext?.User;

    /// <inheritdoc />
    public bool OturumAcikMi => Kullanici?.Identity?.IsAuthenticated == true;

    /// <inheritdoc />
    public string? KullaniciId => Kullanici?.FindFirstValue(ClaimTypes.NameIdentifier);

    /// <inheritdoc />
    public string? Eposta => Kullanici?.FindFirstValue(ClaimTypes.Email) ?? Kullanici?.Identity?.Name;

    /// <inheritdoc />
    public string ZorunluKullaniciIdGetir()
    {
        // Önemli ret koşulu: Oturum doğrulanmamışsa veya NameIdentifier talebi yoksa işlem
        // anonim ya da sahte kimlikle sürdürülmez, UnauthorizedAccessException ile durdurulur.
        if (!OturumAcikMi || string.IsNullOrWhiteSpace(KullaniciId))
        {
            throw new UnauthorizedAccessException("Bu işlem için kimliği doğrulanmış bir oturum gereklidir.");
        }

        return KullaniciId;
    }

    /// <inheritdoc />
    public bool RolundeMi(string rolAdi)
    {
        return Kullanici?.IsInRole(rolAdi) == true;
    }
}
