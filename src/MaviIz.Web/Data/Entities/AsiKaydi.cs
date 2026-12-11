using System.ComponentModel.DataAnnotations;

namespace MaviIz.Web.Data.Entities;

/// <summary>
/// Bir evcil hayvana uygulanan aşının adını, yapılma tarihini ve varsa bir sonraki doz tarihini
/// saklayan sağlık kaydını temsil eder (<see cref="EvcilHayvan"/> ile 1:N).
/// </summary>
/// <remarks>
/// Geçmiş uygulama tarihi ile gelecekteki doz tarihinin domain anlamı birbirinden farklıdır:
/// <list type="bullet">
/// <item><description><see cref="UygulamaTarihi"/> geçmişte veya en geç bugün yapılmış fiili klinik işlemi ifade eder; gelecekte olamaz ve aşı geçmişini oluşturur.</description></item>
/// <item><description><see cref="SonrakiDozTarihi"/> ise uygulanan dozdan sonra planlanan ileri tarihli tekrar randevu/doz hedefidir. Tek dozluk veya tekrarı bulunmayan aşılarda <c>null</c> bırakılır; yalnızca bugüne veya ileri tarihe denk gelen kayıtlar yaklaşan doz takvimine girer.</description></item>
/// </list>
/// </remarks>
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

    /// <summary>
    /// Aşının fiilen uygulandığı yerel klinik tarihi. Gerçekleşmiş bir tıbbi işlem olduğundan
    /// klinik saat dilimine göre bugünden ileri bir tarih olamaz.
    /// </summary>
    public DateOnly UygulamaTarihi { get; set; }

    /// <summary>
    /// Bir sonraki dozun planlandığı yerel klinik tarihi. Tek dozluk veya tekrarı olmayan
    /// aşılarda <c>null</c> kalır ve yalnızca aşı geçmişinde listelenir; girildiğinde
    /// <see cref="UygulamaTarihi"/> tarihinden kesinlikle sonra olmalıdır.
    /// </summary>
    public DateOnly? SonrakiDozTarihi { get; set; }

    /// <summary>Aşı uygulamasına ilişkin ek klinik açıklama (isteğe bağlı).</summary>
    [MaxLength(500)]
    public string? Notlar { get; set; }
}
