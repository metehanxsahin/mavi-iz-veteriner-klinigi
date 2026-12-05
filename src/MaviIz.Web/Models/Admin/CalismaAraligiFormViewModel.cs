using System.ComponentModel.DataAnnotations;

namespace MaviIz.Web.Models.Admin;

/// <summary>
/// Kliniğin haftalık çalışma takvimine yeni bir açık zaman aralığı eklemek için kullanılan form modeli.
/// </summary>
public sealed class CalismaAraligiFormViewModel : IValidatableObject
{
    /// <summary>Aralığın geçerli olacağı haftanın günü.</summary>
    [Required(ErrorMessage = "Gün seçimi zorunludur.")]
    [Display(Name = "Gün")]
    public DayOfWeek Gun { get; set; } = DayOfWeek.Monday;

    /// <summary>Kliniğin ilgili aralıkta açıldığı yerel saat (ör. 09:00).</summary>
    [Required(ErrorMessage = "Başlangıç saati zorunludur.")]
    [Display(Name = "Başlangıç Saati")]
    public TimeOnly? BaslangicSaati { get; set; } = new TimeOnly(9, 0);

    /// <summary>Kliniğin ilgili aralıkta kapandığı yerel saat (ör. 12:00).</summary>
    [Required(ErrorMessage = "Bitiş saati zorunludur.")]
    [Display(Name = "Bitiş Saati")]
    public TimeOnly? BitisSaati { get; set; } = new TimeOnly(12, 0);

    /// <summary>
    /// Sunucu tarafında bitiş saatinin başlangıç saatinden sonra olup olmadığını doğrular.
    /// </summary>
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
