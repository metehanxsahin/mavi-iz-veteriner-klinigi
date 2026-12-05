using System.ComponentModel.DataAnnotations;

namespace MaviIz.Web.Models.Admin;

/// <summary>
/// Tek kliniğin adını, adresini ve telefonunu başlatmak veya güncellemek için kullanılan form modeli.
/// </summary>
public sealed class KlinikBilgiFormViewModel
{
    /// <summary>Kliniğin arayüzde ve randevu kayıtlarında görünen adı.</summary>
    [Required(ErrorMessage = "Klinik adı zorunludur.")]
    [StringLength(150, MinimumLength = 2, ErrorMessage = "Klinik adı 2 ile 150 karakter arasında olmalıdır.")]
    [Display(Name = "Klinik Adı")]
    public string Ad { get; set; } = string.Empty;

    /// <summary>Kliniğin açık adresi (isteğe bağlı).</summary>
    [StringLength(300, ErrorMessage = "Adres en fazla 300 karakter olabilir.")]
    [Display(Name = "Adres")]
    public string? Adres { get; set; }

    /// <summary>Kliniğin iletişim telefon numarası (isteğe bağlı).</summary>
    [StringLength(30, ErrorMessage = "Telefon en fazla 30 karakter olabilir.")]
    [Display(Name = "Telefon")]
    public string? Telefon { get; set; }
}
