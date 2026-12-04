using System.ComponentModel.DataAnnotations;

namespace MaviIz.Web.Models.Hesap;

/// <summary>
/// Kullanıcı giriş formundaki e-posta, parola ve yönlendirme bilgilerini taşıyan görünüm modeli.
/// </summary>
public sealed class GirisViewModel
{
    /// <summary>Kayıtlı hesabın e-posta adresi.</summary>
    [Required(ErrorMessage = "E-posta adresi zorunludur.")]
    [EmailAddress(ErrorMessage = "Geçerli bir e-posta adresi girin.")]
    [Display(Name = "E-posta Adresi")]
    public string Eposta { get; set; } = string.Empty;

    /// <summary>Hesaba ait parola.</summary>
    [Required(ErrorMessage = "Parola zorunludur.")]
    [DataType(DataType.Password)]
    [Display(Name = "Parola")]
    public string Parola { get; set; } = string.Empty;

    /// <summary>Tarayıcı kapatıldıktan sonra da oturum çerezinin korunup korunmayacağını belirtir.</summary>
    [Display(Name = "Beni Hatırla")]
    public bool BeniHatirla { get; set; }

    /// <summary>Giriş başarılı olduğunda güvenli biçimde dönülecek yerel sayfa adresi.</summary>
    public string? DonusAdresi { get; set; }
}
