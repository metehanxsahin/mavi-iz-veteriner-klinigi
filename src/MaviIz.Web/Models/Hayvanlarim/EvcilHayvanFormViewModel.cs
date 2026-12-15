using System.ComponentModel.DataAnnotations;
using MaviIz.Web.Services;

namespace MaviIz.Web.Models.Hayvanlarim;

/// <summary>
/// Üyenin yeni evcil hayvan ekleme ve mevcut hayvanını düzenleme ekranları için form görünüm modeli.
/// </summary>
/// <remarks>
/// Güvenlik kararı: Bu model üzerinde bilerek <c>SahipId</c> özelliği tanımlanmamıştır.
/// Böylece ASP.NET Core model bağlayıcısı tarayıcıdan sahte bir sahip kimliği gelse bile
/// bağlayamaz (over-posting koruması); sahiplik bilgisi her zaman sunucudaki oturumdan alınır.
///
/// 4,5 kg veri aktarımı: Form alanından metin (<see cref="string"/>) olarak gelen <c>"4,5"</c>
/// değeri tarayıcıda <c>site.js</c> içindeki <c>pozitifkilo</c> kuralıyla denetlendikten sonra
/// HTTP POST gövdesiyle bu modele bağlanır; <see cref="Validate"/> metodu ve
/// <see cref="EvcilHayvanServisi.TryKiloMetnindenCevir"/> virgülü noktaya çevirip
/// <c>InvariantCulture</c> üzerinden <c>4.5m</c> değerine dönüştürür. Negatif veya sıfır değerler
/// JavaScript kapalı olsa bile sunucu <c>ModelState</c> aşamasında kesin olarak reddedilir.
/// </remarks>
public class EvcilHayvanFormViewModel : IValidatableObject
{
    /// <summary>Düzenleme işleminde hedef hayvanın birincil anahtarı; yeni kayıtta <c>null</c> olur.</summary>
    public int? Id { get; set; }

    /// <summary>Evcil hayvanın adı.</summary>
    [Required(ErrorMessage = "Hayvan adı zorunludur.")]
    [StringLength(80, MinimumLength = 2, ErrorMessage = "Hayvan adı 2 ile 80 karakter arasında olmalıdır.")]
    [Display(Name = "Hayvan Adı")]
    public string Ad { get; set; } = string.Empty;

    /// <summary>Evcil hayvanın türü (ör. Kedi, Köpek, Kuş).</summary>
    [Required(ErrorMessage = "Hayvan türü zorunludur.")]
    [StringLength(60, MinimumLength = 2, ErrorMessage = "Hayvan türü 2 ile 60 karakter arasında olmalıdır.")]
    [Display(Name = "Tür")]
    public string Tur { get; set; } = string.Empty;

    /// <summary>Evcil hayvanın ırkı (ör. Tekir, Golden Retriever).</summary>
    [Required(ErrorMessage = "Hayvan ırkı zorunludur.")]
    [StringLength(80, MinimumLength = 2, ErrorMessage = "Hayvan ırkı 2 ile 80 karakter arasında olmalıdır.")]
    [Display(Name = "Irk")]
    public string Irk { get; set; } = string.Empty;

    /// <summary>Evcil hayvanın doğum tarihi (bugünden ileri bir tarih olamaz).</summary>
    [Required(ErrorMessage = "Doğum tarihi zorunludur.")]
    [DataType(DataType.Date)]
    [Display(Name = "Doğum Tarihi")]
    public DateOnly? DogumTarihi { get; set; }

    /// <summary>
    /// Kilogram cinsinden ağırlık metni; Türkçe virgül (<c>4,5</c>) ve nokta (<c>4.5</c>) girişlerini
    /// aynı biçimde kabul etmek üzere metin olarak taşınır ve istemci + sunucuda doğrulanır.
    /// </summary>
    [Required(ErrorMessage = "Kilo bilgisi zorunludur.")]
    [RegularExpression(@"^\d+([.,]\d{1,2})?$",
        ErrorMessage = "Kilo sıfırdan büyük, en fazla iki ondalık basamaklı geçerli bir sayı olmalıdır (ör. 4,5).")]
    [Display(Name = "Kilo (kg)")]
    public string KiloKg { get; set; } = string.Empty;

    /// <summary>
    /// Sunucu tarafında JavaScript'ten bağımsız olarak kilo aralığını (0 &lt; kilo &lt;= 500)
    /// ve geçerli sayısal dönüşümü <see cref="ModelState"/> aşamasında kesin olarak doğrular.
    /// </summary>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrWhiteSpace(KiloKg) &&
            !EvcilHayvanServisi.TryKiloMetnindenCevir(KiloKg, out _, out var hataMesaji))
        {
            yield return new ValidationResult(
                hataMesaji ?? "Kilo sıfırdan büyük olmalıdır (ör. 4,5).",
                [nameof(KiloKg)]);
        }
    }
}
