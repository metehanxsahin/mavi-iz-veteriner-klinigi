using System.ComponentModel.DataAnnotations;

namespace MaviIz.Web.Data.Entities;

/// <summary>
/// Bir hayvan sahibine (<see cref="UygulamaKullanicisi"/>) bağlı evcil hayvan kaydını temsil eder.
/// </summary>
/// <remarks>
/// Bir üye birden fazla evcil hayvana sahip olabilir (1:N); her hayvan ise yalnızca tek bir üyeye aittir.
/// Aynı veya farklı üyelerde aynı adlı birden fazla hayvan (ör. iki ayrı Çakıl) bulunabileceğinden
/// hayvanlar adla değil benzersiz <see cref="Id"/> ve <see cref="SahipId"/> çiftiyle ayırt edilir.
/// </remarks>
public class EvcilHayvan
{
    /// <summary>Evcil hayvanın benzersiz birincil anahtarı.</summary>
    public int Id { get; set; }

    /// <summary>Hayvanın sahibi olan <see cref="UygulamaKullanicisi"/> kaydının yabancı anahtarı.</summary>
    [Required]
    public string SahipId { get; set; } = string.Empty;

    /// <summary>Evcil hayvanın sahibi olan kullanıcı (1:N).</summary>
    public UygulamaKullanicisi Sahip { get; set; } = null!;

    /// <summary>Evcil hayvanın adı (ör. Çakıl, Zeytin).</summary>
    [Required]
    [MaxLength(80)]
    public string Ad { get; set; } = string.Empty;

    /// <summary>Evcil hayvanın türü (ör. Kedi, Köpek, Kuş).</summary>
    [Required]
    [MaxLength(60)]
    public string Tur { get; set; } = string.Empty;

    /// <summary>Evcil hayvanın ırkı (ör. Tekir, Golden Retriever).</summary>
    [Required]
    [MaxLength(80)]
    public string Irk { get; set; } = string.Empty;

    /// <summary>Evcil hayvanın doğum tarihi (gelecekte bir tarih olamaz).</summary>
    public DateOnly DogumTarihi { get; set; }

    /// <summary>Evcil hayvanın kilogram cinsinden ağırlığı; sıfırdan büyük olmalıdır.</summary>
    public decimal KiloKg { get; set; }

    /// <summary>İsteğe bağlı olarak yüklenen evcil hayvan fotoğrafının göreli dosya yolu.</summary>
    [MaxLength(260)]
    public string? FotografYolu { get; set; }

    /// <summary>Bu evcil hayvana ait geçmiş ve planlı aşı kayıtları (1:N).</summary>
    public ICollection<AsiKaydi> AsiKayitlari { get; set; } = new List<AsiKaydi>();

    /// <summary>Bu evcil hayvan için oluşturulmuş randevular (1:N).</summary>
    public ICollection<Randevu> Randevular { get; set; } = new List<Randevu>();
}
