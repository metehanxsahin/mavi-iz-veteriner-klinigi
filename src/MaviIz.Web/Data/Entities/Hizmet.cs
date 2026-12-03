using System.ComponentModel.DataAnnotations;

namespace MaviIz.Web.Data.Entities;

/// <summary>
/// Klinikte sunulan bir muayene, aşı veya bakım hizmetinin güncel tarife tanımını temsil eder.
/// </summary>
/// <remarks>
/// Bu tablodaki <see cref="SureDakika"/> ve <see cref="UcretKurus"/> alanları güncel fiyat ve süre
/// listesini tutar. Yeni randevu oluşturulurken bu değerler <see cref="Randevu"/> satırına kopyalanır;
/// böylece gelecekte tarife güncellendiğinde geçmiş randevuların maliyeti ve süresi bozulmaz.
/// </remarks>
public class Hizmet
{
    /// <summary>Hizmetin birincil anahtarı.</summary>
    public int Id { get; set; }

    /// <summary>Hizmeti sunan kliniğin yabancı anahtarı (Klinik ile 1:N).</summary>
    public int KlinikId { get; set; }

    /// <summary>Hizmetin aynı klinik içinde benzersiz olan Türkçe adı (ör. Genel Muayene, Aşı Uygulaması).</summary>
    [Required]
    [MaxLength(120)]
    public string Ad { get; set; } = string.Empty;

    /// <summary>Hizmetin kapsamını ve uygulanışını açıklayan isteğe bağlı metin.</summary>
    [MaxLength(500)]
    public string? Aciklama { get; set; }

    /// <summary>Hizmetin dakika cinsinden planlanan süresi (ör. Genel Muayene için 30, Aşı Uygulaması için 15); sıfırdan büyük olmalıdır.</summary>
    public int SureDakika { get; set; }

    /// <summary>
    /// Hizmetin tam sayı kuruş cinsinden güncel ücreti (ör. 600 TL için <c>60000</c>, 350 TL için <c>35000</c>).
    /// Ondalık yuvarlama hatalarını önlemek amacıyla parasal tutarlar <c>float/double</c> yerine tam sayı kuruş saklanır.
    /// </summary>
    public long UcretKurus { get; set; }

    /// <summary>Hizmetin yeni randevular için seçilebilir olup olmadığını belirtir.</summary>
    public bool AktifMi { get; set; } = true;

    /// <summary>Hizmetin bağlı olduğu klinik.</summary>
    public Klinik Klinik { get; set; } = null!;

    /// <summary>Bu hizmeti verebilen veteriner hekimlerle çoka-çok (M:N) eşleşme kayıtları.</summary>
    public ICollection<VeterinerHizmet> VeterinerHizmetleri { get; set; } = new List<VeterinerHizmet>();

    /// <summary>Bu hizmet için oluşturulmuş tüm randevu kayıtları (1:N).</summary>
    public ICollection<Randevu> Randevular { get; set; } = new List<Randevu>();
}
