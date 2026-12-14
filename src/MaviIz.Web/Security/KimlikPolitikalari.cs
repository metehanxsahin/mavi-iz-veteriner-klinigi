using Microsoft.AspNetCore.Identity;

namespace MaviIz.Web.Security;

/// <summary>
/// MVC çerez şeması (<see cref="IdentityConstants.ApplicationScheme"/>) ile kısa ömürlü
/// Identity bearer şemasını (<see cref="IdentityConstants.BearerScheme"/>) denetleyicilerde
/// derleme zamanı sabiti olarak seçebilmek için kullanılan yetkilendirme politika adları.
/// </summary>
public static class KimlikPolitikalari
{
    /// <summary>Yalnız tarayıcıdaki Identity oturum çerezini kabul eden politika (ör. belirteç alma ucu).</summary>
    public const string YalnizCerez = "YalnizCerez";

    /// <summary>Yalnız kısa ömürlü Identity bearer belirtecini kabul eden politika (ör. <c>POST /api/randevular</c>).</summary>
    public const string YalnizBearer = "YalnizBearer";

    /// <summary>Hem Identity bearer belirtecini hem yetkili tarayıcı çerezini kabul eden okuma politikası.</summary>
    public const string CerezVeyaBearer = "CerezVeyaBearer";

    /// <summary>
    /// <c>/mcp</c> Streamable HTTP uç noktasında yalnızca kısa ömürlü Identity bearer belirtecini ve
    /// <see cref="Roller.Uye"/> rolünü doğrulayan yetkilendirme politikası.
    /// </summary>
    public const string McpUyeBearer = "McpUyeBearer";
}
