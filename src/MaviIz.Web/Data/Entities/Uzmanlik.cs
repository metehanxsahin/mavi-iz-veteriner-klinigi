using System.ComponentModel.DataAnnotations;

namespace MaviIz.Web.Data.Entities;

/// <summary>
/// Veteriner hekimlerin sahip olabileceği mesleki uzmanlık alanını temsil eder
/// (ör. Küçük Hayvan, Egzotik Hayvan, Cerrahi, Dermatoloji).
/// </summary>
public class Uzmanlik
{
    /// <summary>Uzmanlık alanının birincil anahtarı.</summary>
    public int Id { get; set; }

    /// <summary>Sistemde benzersiz olan uzmanlık alanı adı.</summary>
    [Required]
    [MaxLength(100)]
    public string Ad { get; set; } = string.Empty;

    /// <summary>Bu uzmanlığa sahip veteriner hekimlerle çoka-çok (M:N) bağlantı kayıtları.</summary>
    public ICollection<VeterinerUzmanlik> VeterinerUzmanliklari { get; set; } = new List<VeterinerUzmanlik>();
}
