using System.ComponentModel.DataAnnotations;

namespace MaviIz.Web.Models.VeterinerPanel;

/// <summary>
/// Veteriner hekimin tamamlanmış bir randevu için girdiği veya güncellediği muayene notu
/// ve tedavi önerisi form modeli.
/// </summary>
public class MuayeneNotuFormViewModel
{
    /// <summary>Muayene notunun bağlanacağı tamamlanmış randevunun kimliği.</summary>
    public int RandevuId { get; set; }

    /// <summary>Hekimin muayene bulgularını ve klinik değerlendirmesini yazdığı metin.</summary>
    [Required(ErrorMessage = "Muayene notu içeriği zorunludur.")]
    [StringLength(2000, MinimumLength = 3, ErrorMessage = "Muayene notu 3 ile 2000 karakter arasında olmalıdır.")]
    [Display(Name = "Muayene Notu")]
    public string Icerik { get; set; } = string.Empty;

    /// <summary>Varsa ilaç, beslenme veya kontrol tarihi önerisi.</summary>
    [StringLength(1000, ErrorMessage = "Tedavi önerisi en fazla 1000 karakter olabilir.")]
    [Display(Name = "Tedavi Önerisi (İsteğe Bağlı)")]
    public string? TedaviOnerisi { get; set; }
}
