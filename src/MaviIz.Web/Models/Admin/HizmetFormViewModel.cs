using System.ComponentModel.DataAnnotations;
using MaviIz.Web.Services;

namespace MaviIz.Web.Models.Admin;

/// <summary>
/// Yeni hizmet ekleme ve mevcut hizmeti düzenleme ekranlarında kullanılan form modeli.
/// </summary>
/// <remarks>
/// Kullanıcı formda ücreti TL olarak (<see cref="UcretTl"/>) girer; kuruş dönüşümü
/// sunucuda tek nokta olan <see cref="ParaBirimiDonusturucu"/> üzerinden yapılır.
/// </remarks>
public sealed class HizmetFormViewModel : IValidatableObject
{
    /// <summary>Düzenleme işleminde güncellenecek hizmetin kimliği.</summary>
    public int Id { get; set; }

    /// <summary>Hizmetin Türkçe adı (ör. Genel Muayene, Aşı Uygulaması).</summary>
    [Required(ErrorMessage = "Hizmet adı zorunludur.")]
    [StringLength(120, MinimumLength = 2, ErrorMessage = "Hizmet adı 2 ile 120 karakter arasında olmalıdır.")]
    [Display(Name = "Hizmet Adı")]
    public string Ad { get; set; } = string.Empty;

    /// <summary>Hizmetin kapsamını açıklayan isteğe bağlı metin.</summary>
    [StringLength(500, ErrorMessage = "Açıklama en fazla 500 karakter olabilir.")]
    [Display(Name = "Açıklama")]
    public string? Aciklama { get; set; }

    /// <summary>Dakika cinsinden hizmet süresi (pozitif tam sayı olmalıdır).</summary>
    [Required(ErrorMessage = "Hizmet süresi zorunludur.")]
    [Range(1, 480, ErrorMessage = "Hizmet süresi 1 ile 480 dakika arasında pozitif bir tam sayı olmalıdır.")]
    [Display(Name = "Süre (Dakika)")]
    public int SureDakika { get; set; } = 30;

    /// <summary>TL cinsinden hizmet ücreti metni (sıfır veya pozitif; ör. 600 veya 350,50).</summary>
    [Required(ErrorMessage = "Hizmet ücreti zorunludur.")]
    [RegularExpression(@"^\d+([.,]\d{1,2})?$", ErrorMessage = "Ücret sıfır veya daha büyük, en fazla iki ondalıklı geçerli bir TL tutarı olmalıdır.")]
    [Display(Name = "Ücret (TL)")]
    public string UcretTl { get; set; } = string.Empty;

    /// <summary>Hizmetin yeni randevularda seçilebilir olup olmadığını belirtir.</summary>
    [Display(Name = "Yeni randevularda aktif")]
    public bool AktifMi { get; set; } = true;

    /// <summary>
    /// JavaScript kapalıyken veya doğrudan HTTP isteğinde TL tutarının sıfır ya da pozitif
    /// kuruşa çevrilebildiğini sunucu <c>ModelState</c> düzeyinde kesin olarak doğrular.
    /// </summary>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrWhiteSpace(UcretTl) &&
            !ParaBirimiDonusturucu.TryTlMetnindenKurusaCevir(UcretTl, out _, out var hataMesaji))
        {
            yield return new ValidationResult(
                hataMesaji ?? "Ücret sıfır veya daha büyük, en fazla iki ondalıklı geçerli bir TL tutarı olmalıdır (ör. 350,50).",
                [nameof(UcretTl)]);
        }
    }
}
