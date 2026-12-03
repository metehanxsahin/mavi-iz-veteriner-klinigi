using System.ComponentModel.DataAnnotations;

namespace MaviIz.Web.Data.Entities;

/// <summary>
/// Bir evcil hayvana uygulanan aşının adını, yapılma tarihini ve varsa bir sonraki doz tarihini
/// saklayan sağlık kaydını temsil eder (<see cref="EvcilHayvan"/> ile 1:N).
/// </summary>
public class AsiKaydi
{
    /// <summary>Aşı kaydının birincil anahtarı.</summary>
    public int Id { get; set; }

    /// <summary>Aşının uygulandığı evcil hayvanın yabancı anahtarı.</summary>
    public int EvcilHayvanId { get; set; }

    /// <summary>İlişkilendirilen evcil hayvan.</summary>
    public EvcilHayvan EvcilHayvan { get; set; } = null!;

    /// <summary>Aşının kaydını giren veya uygulayan veteriner hekimin isteğe bağlı yabancı anahtarı.</summary>
    public int? VeterinerId { get; set; }

    /// <summary>İlişkilendirilen veteriner hekim (isteğe bağlı).</summary>
    public Veteriner? Veteriner { get; set; }

    /// <summary>Uygulanan aşının adı (ör. Kuduz Aşısı, Karma Aşı).</summary>
    [Required]
    [MaxLength(120)]
    public string AsiAdi { get; set; } = string.Empty;

    /// <summary>Aşının yapıldığı yerel tarih (geçmiş veya bugün olabilir).</summary>
    public DateOnly UygulamaTarihi { get; set; }

    /// <summary>
    /// Bir sonraki dozun yapılacağı yerel tarih; yalnız tek dozluk tamamlanmış aşılarda <c>null</c> kalır.
    /// Girildiğinde <see cref="UygulamaTarihi"/> tarihinden sonra olmalıdır.
    /// </summary>
    public DateOnly? SonrakiDozTarihi { get; set; }

    /// <summary>Aşı uygulamasına ilişkin ek klinik açıklama (isteğe bağlı).</summary>
    [MaxLength(500)]
    public string? Notlar { get; set; }
}
