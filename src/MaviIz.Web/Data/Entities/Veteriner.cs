using System.ComponentModel.DataAnnotations;

namespace MaviIz.Web.Data.Entities;

/// <summary>
/// Klinikte görev yapan bir veteriner hekimin mesleki profilini, uzmanlıklarını, verebildiği hizmetleri
/// ve haftalık çalışma saatlerini temsil eder.
/// </summary>
/// <remarks>
/// <see cref="KullaniciId"/> üzerinden <see cref="UygulamaKullanicisi"/> ile bire-bir (1:0..1) bağlanır;
/// böylece hekim oturum açtığında yalnızca kendi profiline atanmış randevuları ve aşı işlemlerini yönetebilir.
/// </remarks>
public class Veteriner
{
    /// <summary>Veteriner profilinin birincil anahtarı.</summary>
    public int Id { get; set; }

    /// <summary>Hekimin görev yaptığı kliniğin yabancı anahtarı (Klinik ile 1:N).</summary>
    public int KlinikId { get; set; }

    /// <summary>
    /// Hekimin oturum açtığı <see cref="UygulamaKullanicisi"/> kaydının benzersiz yabancı anahtarı (1:0..1).
    /// Bir kullanıcı hesabına en fazla bir veteriner profili bağlanabilir.
    /// </summary>
    [Required]
    public string KullaniciId { get; set; } = string.Empty;

    /// <summary>Hekimin randevu ve listelerde gösterilecek adı ve soyadı.</summary>
    [Required]
    [MaxLength(120)]
    public string AdSoyad { get; set; } = string.Empty;

    /// <summary>Hekimin mesleki unvanı (ör. Vet. Hek., Uzman Vet. Hek.).</summary>
    [MaxLength(80)]
    public string? Unvan { get; set; }

    /// <summary>Hekimin deneyimi ve ilgilendiği alanlar hakkında kısa tanıtım yazısı.</summary>
    [MaxLength(500)]
    public string? Biyografi { get; set; }

    /// <summary>Hekimin bağlı olduğu klinik.</summary>
    public Klinik Klinik { get; set; } = null!;

    /// <summary>Hekimin Identity kullanıcı hesabı (1:0..1).</summary>
    public UygulamaKullanicisi Kullanici { get; set; } = null!;

    /// <summary>Hekimin sahip olduğu uzmanlık alanları (M:N ara varlık koleksiyonu).</summary>
    public ICollection<VeterinerUzmanlik> VeterinerUzmanliklari { get; set; } = new List<VeterinerUzmanlik>();

    /// <summary>Hekimin verebildiği klinik hizmetleri (M:N ara varlık koleksiyonu).</summary>
    public ICollection<VeterinerHizmet> VeterinerHizmetleri { get; set; } = new List<VeterinerHizmet>();

    /// <summary>Hekimin haftalık müsait olduğu çalışma aralıkları (1:N).</summary>
    public ICollection<VeterinerMusaitlik> MusaitlikAraliklari { get; set; } = new List<VeterinerMusaitlik>();

    /// <summary>Bu hekime alınmış randevular (1:N).</summary>
    public ICollection<Randevu> Randevular { get; set; } = new List<Randevu>();

    /// <summary>Bu hekim tarafından kaydedilmiş aşı kayıtları (1:N).</summary>
    public ICollection<AsiKaydi> AsiKayitlari { get; set; } = new List<AsiKaydi>();
}
