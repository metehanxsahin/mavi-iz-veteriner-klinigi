using System.ComponentModel.DataAnnotations;

namespace MaviIz.Web.Models.Hesap;

/// <summary>
/// Hayvan sahibi (Üye) kayıt formundan sunucuya gönderilen üyelik bilgilerini taşıyan görünüm modeli.
/// </summary>
/// <remarks>
/// Güvenlik gereği bu modelde kasıtlı olarak bir <c>Rol</c> alanı bulunmaz; açık üyelik formundan
/// gelen tüm kayıtlar sunucu tarafında yalnızca <see cref="Security.Roller.Uye"/> rolüne atanır.
/// </remarks>
public sealed class KayitViewModel
{
    /// <summary>Üyenin tam adı ve soyadı.</summary>
    [Required(ErrorMessage = "Ad soyad alanı zorunludur.")]
    [StringLength(120, MinimumLength = 2, ErrorMessage = "Ad soyad 2 ile 120 karakter arasında olmalıdır.")]
    [Display(Name = "Ad Soyad")]
    public string AdSoyad { get; set; } = string.Empty;

    /// <summary>Üyelik girişi ve bildirimler için kullanılacak benzersiz e-posta adresi.</summary>
    [Required(ErrorMessage = "E-posta adresi zorunludur.")]
    [EmailAddress(ErrorMessage = "Geçerli bir e-posta adresi girin.")]
    [Display(Name = "E-posta Adresi")]
    public string Eposta { get; set; } = string.Empty;

    /// <summary>Sunucu parola politikasına uygun yeni hesap parolası.</summary>
    [Required(ErrorMessage = "Parola zorunludur.")]
    [StringLength(100, MinimumLength = 6, ErrorMessage = "Parola en az 6 karakter uzunluğunda olmalıdır.")]
    [DataType(DataType.Password)]
    [Display(Name = "Parola")]
    public string Parola { get; set; } = string.Empty;

    /// <summary>Yazım hatalarını önlemek için parolanın tekrar girişi.</summary>
    [Required(ErrorMessage = "Parola tekrarı zorunludur.")]
    [DataType(DataType.Password)]
    [Compare(nameof(Parola), ErrorMessage = "Parola ve parola tekrarı eşleşmiyor.")]
    [Display(Name = "Parola Tekrar")]
    public string ParolaTekrar { get; set; } = string.Empty;
}
