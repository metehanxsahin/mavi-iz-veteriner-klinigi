namespace MaviIz.Web.Data.Entities;

/// <summary>
/// <see cref="Veteriner"/> ile <see cref="Uzmanlik"/> arasındaki çoka-çok (M:N) ilişkiyi kuran ara varlık.
/// Bir hekim birden fazla uzmanlık alanına sahip olabilir; bir uzmanlık alanı da birden fazla hekimde bulunabilir.
/// </summary>
public class VeterinerUzmanlik
{
    /// <summary>İlişkilendirilen veteriner hekimin yabancı anahtarı (bileşik anahtar parçası).</summary>
    public int VeterinerId { get; set; }

    /// <summary>İlişkilendirilen veteriner hekim.</summary>
    public Veteriner Veteriner { get; set; } = null!;

    /// <summary>İlişkilendirilen uzmanlık alanının yabancı anahtarı (bileşik anahtar parçası).</summary>
    public int UzmanlikId { get; set; }

    /// <summary>İlişkilendirilen uzmanlık alanı.</summary>
    public Uzmanlik Uzmanlik { get; set; } = null!;
}
