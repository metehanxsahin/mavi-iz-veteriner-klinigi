using System.ComponentModel.DataAnnotations;
using MaviIz.Web.Services;

namespace MaviIz.Web.Models.Asilar;

/// <summary>
/// Admin ve hayvanla tamamlanmış randevusu olan yetkili veteriner hekimlerin
/// aşı kaydı ekleme ve düzenleme ekranlarında kullandığı form modeli.
/// </summary>
public class AsiKaydiFormViewModel : IValidatableObject
{
    /// <summary>Düzenlenen aşı kaydının kimliği; yeni kayıtta <c>null</c> olur.</summary>
    public int? Id { get; set; }

    /// <summary>Aşı kaydının ait olduğu evcil hayvanın kimliği.</summary>
    [Required(ErrorMessage = "Lütfen bir evcil hayvan seçin.")]
    [Display(Name = "Evcil Hayvan")]
    public int? EvcilHayvanId { get; set; }

    /// <summary>Uygulanan aşının adı (ör. Kuduz Aşısı, Karma Aşı).</summary>
    [Required(ErrorMessage = "Aşı adı zorunludur.")]
    [StringLength(120, MinimumLength = 2, ErrorMessage = "Aşı adı 2 ile 120 karakter arasında olmalıdır.")]
    [Display(Name = "Aşı Adı")]
    public string AsiAdi { get; set; } = string.Empty;

    /// <summary>Aşının fiilen yapıldığı geçmiş veya bugünkü klinik yerel tarihi.</summary>
    [Required(ErrorMessage = "Uygulama tarihi zorunludur.")]
    [DataType(DataType.Date)]
    [Display(Name = "Uygulama Tarihi")]
    public DateOnly? UygulamaTarihi { get; set; }

    /// <summary>Varsa bir sonraki dozun yapılacağı planlı tarih; tek dozluk aşılarda boş bırakılır.</summary>
    [DataType(DataType.Date)]
    [Display(Name = "Sonraki Doz Tarihi (İsteğe Bağlı)")]
    public DateOnly? SonrakiDozTarihi { get; set; }

    /// <summary>Aşı uygulamasına ilişkin ek klinik notlar.</summary>
    [StringLength(500, ErrorMessage = "Aşı notları en fazla 500 karakter olabilir.")]
    [Display(Name = "Klinik Notlar (İsteğe Bağlı)")]
    public string? Notlar { get; set; }

    /// <summary>Oturumdaki Admin veya Veterinerin kayıt açabileceği uygun evcil hayvan listesi.</summary>
    public IReadOnlyList<HayvanSecenekAdayi> UygunHayvanlar { get; set; } = [];

    /// <summary>Düzenleme ekranında salt okunur gösterilen hayvan adı.</summary>
    public string? EvcilHayvanAdi { get; set; }

    /// <summary>Tarayıcıda uygulama tarihi üst sınırı için ISO klinik bugünü.</summary>
    public string BugunKlinikTarihiIso { get; set; } = string.Empty;

    /// <summary>
    /// Sunucu model bağlama aşamasında sonraki doz tarihinin uygulama tarihinden sonra olduğunu doğrular.
    /// </summary>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (UygulamaTarihi.HasValue && SonrakiDozTarihi.HasValue && SonrakiDozTarihi.Value <= UygulamaTarihi.Value)
        {
            yield return new ValidationResult(
                "Sonraki doz tarihi, aşı uygulama tarihinden sonraki bir gün olmalıdır.",
                [nameof(SonrakiDozTarihi)]);
        }
    }
}
