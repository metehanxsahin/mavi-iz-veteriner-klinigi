namespace MaviIz.Web.Services;

/// <summary>
/// Uygulama servislerinin ve denetleyicilerin oturumdaki kullanıcının kimliğini
/// form, sorgu dizesi veya istemci girdisi yerine doğrudan güvenilir kimlik taleplerinden
/// (<c>ClaimsPrincipal</c>) okumasını sağlayan sözleşme.
/// </summary>
public interface IOturumKullaniciServisi
{
    /// <summary>Geçerli HTTP isteğinde kimliği doğrulanmış bir oturum bulunup bulunmadığını belirtir.</summary>
    bool OturumAcikMi { get; }

    /// <summary>Oturumdaki kullanıcının Identity birincil kimliği (<c>ClaimTypes.NameIdentifier</c>); oturum yoksa <c>null</c>.</summary>
    string? KullaniciId { get; }

    /// <summary>Oturumdaki kullanıcının e-posta talebi (<c>ClaimTypes.Email</c>).</summary>
    string? Eposta { get; }

    /// <summary>
    /// Oturumdaki kullanıcının kimliğini zorunlu olarak döndürür; oturum açılmamışsa
    /// <see cref="UnauthorizedAccessException"/> fırlatır.
    /// </summary>
    /// <returns>Doğrulanmış kullanıcı kimliği.</returns>
    string ZorunluKullaniciIdGetir();

    /// <summary>Oturumdaki kullanıcının belirtilen rolde olup olmadığını denetler.</summary>
    /// <param name="rolAdi">Denetlenecek rol adı (ör. <c>Admin</c>).</param>
    /// <returns>Kullanıcı belirtilen role sahipse <c>true</c>, aksi hâlde <c>false</c>.</returns>
    bool RolundeMi(string rolAdi);
}
