using System.ComponentModel.DataAnnotations;

namespace MaviIz.Web.Data.Entities;

/// <summary>
/// Tamamlanan bir randevu sonrasında veteriner hekimin girdiği klinik bulguları ve tedavi önerisini
/// saklayan varlık (<see cref="Randevu"/> ile 1:0..1).
/// </summary>
public class MuayeneNotu
{
    /// <summary>Muayene notunun birincil anahtarı.</summary>
    public int Id { get; set; }

    /// <summary>Notun ait olduğu randevunun benzersiz yabancı anahtarı (her randevuda en fazla bir not bulunur).</summary>
    public int RandevuId { get; set; }

    /// <summary>İlişkilendirilen randevu kaydı.</summary>
    public Randevu Randevu { get; set; } = null!;

    /// <summary>Hekimin muayene bulgularını yazdığı ana metin.</summary>
    [Required]
    [MaxLength(2000)]
    public string Icerik { get; set; } = string.Empty;

    /// <summary>Varsa ilaç, beslenme veya kontrol önerisi (isteğe bağlı).</summary>
    [MaxLength(1000)]
    public string? TedaviOnerisi { get; set; }

    /// <summary>Muayene notunun ilk kez oluşturulduğu UTC zaman damgası.</summary>
    public DateTime OlusturmaTarihiUtc { get; set; }

    /// <summary>Muayene notu sonradan güncellendiyse son düzenleme UTC zaman damgası.</summary>
    public DateTime? GuncellemeTarihiUtc { get; set; }
}
