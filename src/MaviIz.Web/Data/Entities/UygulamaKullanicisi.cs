using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace MaviIz.Web.Data.Entities;

/// <summary>
/// Sistemde oturum açabilen tüm kullanıcıları (Hayvan Sahibi / Üye, Veteriner Hekim ve Admin)
/// ASP.NET Core Identity altyapısı üzerinde temsil eden kimlik varlığı.
/// </summary>
/// <remarks>
/// İlişkiler:
/// <list type="bullet">
/// <item><description><see cref="EvcilHayvanlar"/> ile bire-çok (1:N) sahip–hayvan ilişkisi kurar; bir üye birden fazla evcil hayvan kaydedebilir.</description></item>
/// <item><description><see cref="VeterinerProfili"/> ile bire-bir (1:0..1) hesap–hekim ilişkisi kurar; yalnız hekim rolündeki hesapların klinik profili bulunur.</description></item>
/// </list>
/// </remarks>
public class UygulamaKullanicisi : IdentityUser
{
    /// <summary>
    /// Kullanıcının arayüzde, randevu ekranlarında ve muayene kayıtlarında görünen adı ve soyadı.
    /// </summary>
    [Required]
    [MaxLength(120)]
    public string AdSoyad { get; set; } = string.Empty;

    /// <summary>
    /// Kullanıcı aynı zamanda klinikte görev yapan bir veteriner hekim ise ilişkili hekim profili (1:0..1).
    /// Sıradan hayvan sahibi üyelerde bu gezinme özelliği <c>null</c> kalır.
    /// </summary>
    public Veteriner? VeterinerProfili { get; set; }

    /// <summary>
    /// Bu kullanıcıya ait kayıtlı evcil hayvanların koleksiyonu (1:N).
    /// Sahiplik denetimleri randevu ve hayvan ekranlarında bu kullanıcı kimliği üzerinden kısıtlanır.
    /// </summary>
    public ICollection<EvcilHayvan> EvcilHayvanlar { get; set; } = new List<EvcilHayvan>();
}
