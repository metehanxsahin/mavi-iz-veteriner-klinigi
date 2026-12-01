namespace MaviIz.Web.Models;

/// <summary>
/// Beklenmeyen uygulama hatalarında kullanıcıya teknik yığın izi yerine takip edilebilir
/// bir istek kimliği sunmak için kullanılan görünüm modeli.
/// </summary>
public class ErrorViewModel
{
    /// <summary>Hatanın oluştuğu HTTP isteğine ait benzersiz izleme kimliği.</summary>
    public string? RequestId { get; set; }

    /// <summary>
    /// İstek kimliğinin ekranda gösterilip gösterilmeyeceğini belirler.
    /// Sınır örneği: <see cref="RequestId"/> boş veya <c>null</c> olduğunda kullanıcıya
    /// anlamsız boş bir etiket göstermemek için <c>false</c> döner.
    /// </summary>
    public bool ShowRequestId => !string.IsNullOrEmpty(RequestId);
}
