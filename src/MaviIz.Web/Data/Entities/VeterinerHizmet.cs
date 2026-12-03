namespace MaviIz.Web.Data.Entities;

/// <summary>
/// <see cref="Veteriner"/> ile <see cref="Hizmet"/> arasındaki çoka-çok (M:N) yetkinlik ilişkisini
/// kuran ara varlık.
/// </summary>
/// <remarks>
/// Aynı klinikte bir hekim birden fazla hizmeti (ör. hem Genel Muayene hem Aşı Uygulaması) verebilir,
/// aynı hizmet de birden fazla hekim tarafından sunulabilir. Randevu uygunluğu hesaplanırken yalnızca
/// bu tabloda eşleşen hekimler aday olarak listelenir.
/// </remarks>
public class VeterinerHizmet
{
    /// <summary>Hizmeti verebilen veteriner hekimin yabancı anahtarı (bileşik anahtar parçası).</summary>
    public int VeterinerId { get; set; }

    /// <summary>İlişkilendirilen veteriner hekim.</summary>
    public Veteriner Veteriner { get; set; } = null!;

    /// <summary>Hekimin verebildiği hizmetin yabancı anahtarı (bileşik anahtar parçası).</summary>
    public int HizmetId { get; set; }

    /// <summary>İlişkilendirilen klinik hizmeti.</summary>
    public Hizmet Hizmet { get; set; } = null!;
}
