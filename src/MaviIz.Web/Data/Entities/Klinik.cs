using System.ComponentModel.DataAnnotations;

namespace MaviIz.Web.Data.Entities;

/// <summary>
/// Mavi İz Veteriner Kliniği ana işletme kaydını, yerel saat dilimini ve kliniğe bağlı
/// çalışma aralıklarını, hizmetleri ve veteriner hekimleri temsil eden kök varlık.
/// </summary>
/// <remarks>
/// Uygulama tek klinik modeliyle çalışır; klinik saat dilimi varsayılan olarak
/// <c>Europe/Istanbul</c> seçilir ve tüm randevu zaman hesaplamaları bu bağlamda yapılır.
/// </remarks>
public class Klinik
{
    /// <summary>Kliniğin veritabanındaki birincil anahtarı.</summary>
    public int Id { get; set; }

    /// <summary>Kliniğin resmî adı (ör. Mavi İz Veteriner Kliniği).</summary>
    [Required]
    [MaxLength(150)]
    public string Ad { get; set; } = string.Empty;

    /// <summary>
    /// Kliniğin yerel randevu saatlerini yorumlamak için kullanılan IANA saat dilimi kimliği.
    /// Windows ortamında çözümlenmezse saat servisi üzerinden <c>Turkey Standard Time</c> karşılığına eşlenir.
    /// </summary>
    [Required]
    [MaxLength(64)]
    public string SaatDilimi { get; set; } = "Europe/Istanbul";

    /// <summary>Kliniğin açık adresi (isteğe bağlı).</summary>
    [MaxLength(300)]
    public string? Adres { get; set; }

    /// <summary>Kliniğin iletişim telefon numarası (isteğe bağlı).</summary>
    [MaxLength(30)]
    public string? Telefon { get; set; }

    /// <summary>Kliniğin haftalık açık olduğu çalışma zaman aralıkları (1:N).</summary>
    public ICollection<KlinikCalismaAraligi> CalismaAraliklari { get; set; } = new List<KlinikCalismaAraligi>();

    /// <summary>Bu klinikte tanımlı veterinerlik ve bakım hizmetleri (1:N).</summary>
    public ICollection<Hizmet> Hizmetler { get; set; } = new List<Hizmet>();

    /// <summary>Bu klinikte görev yapan veteriner hekim profilleri (1:N).</summary>
    public ICollection<Veteriner> Veterinerler { get; set; } = new List<Veteriner>();
}
