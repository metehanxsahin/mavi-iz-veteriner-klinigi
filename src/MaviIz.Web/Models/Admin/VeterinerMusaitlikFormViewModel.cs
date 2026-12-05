using System.ComponentModel.DataAnnotations;

namespace MaviIz.Web.Models.Admin;

/// <summary>
/// Hekim detay sayfasında haftalık yeni bir müsaitlik zaman aralığı eklemek için kullanılan form modeli.
/// </summary>
public sealed class VeterinerMusaitlikFormViewModel : IValidatableObject
{
    /// <summary>Müsaitlik eklenecek veteriner profilinin kimliği.</summary>
    public int VeterinerId { get; set; }

    /// <summary>Hekimin çalışacağı haftanın günü.</summary>
    [Required(ErrorMessage = "Gün seçimi zorunludur.")]
    [Display(Name = "Gün")]
    public DayOfWeek Gun { get; set; } = DayOfWeek.Monday;

    /// <summary>Hekimin hasta kabulüne başladığı yerel saat.</summary>
    [Required(ErrorMessage = "Başlangıç saati zorunludur.")]
    [Display(Name = "Başlangıç Saati")]
    public TimeOnly? BaslangicSaati { get; set; } = new TimeOnly(9, 0);

    /// <summary>Hekimin hasta kabulünü bitirdiği yerel saat.</summary>
    [Required(ErrorMessage = "Bitiş saati zorunludur.")]
    [Display(Name = "Bitiş Saati")]
    public TimeOnly? BitisSaati { get; set; } = new TimeOnly(12, 0);

    /// <summary>Bitiş saatinin başlangıç saatinden sonra olup olmadığını sunucuda doğrular.</summary>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (BaslangicSaati.HasValue && BitisSaati.HasValue && BitisSaati.Value <= BaslangicSaati.Value)
        {
            yield return new ValidationResult(
                "Bitiş saati başlangıç saatinden sonra olmalıdır.",
                [nameof(BitisSaati)]);
        }
    }
}
