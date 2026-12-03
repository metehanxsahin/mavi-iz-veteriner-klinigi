namespace MaviIz.Web.Data.Entities;

/// <summary>
/// Kliniğin haftanın belirli bir günündeki tek bir açık çalışma zaman dilimini temsil eder (Klinik ile 1:N).
/// </summary>
/// <remarks>
/// Kapalı günler ve öğle arası kuralları ayrı bayraklar yerine kayıtların varlığıyla temsil edilir:
/// <list type="bullet">
/// <item><description>Bir gün için hiç kayıt yoksa klinik o gün kapalıdır.</description></item>
/// <item><description>Öğle arası bulunan bir günde aynı <see cref="Gun"/> için örneğin <c>09.00–12.00</c> ve <c>13.00–17.00</c> şeklinde iki ayrı aralık kaydı tutulur; böylece 12.00–13.00 arası otomatik olarak randevuya kapanır.</description></item>
/// </list>
/// </remarks>
public class KlinikCalismaAraligi
{
    /// <summary>Çalışma aralığının birincil anahtarı.</summary>
    public int Id { get; set; }

    /// <summary>Aralığın ait olduğu kliniğin yabancı anahtarı.</summary>
    public int KlinikId { get; set; }

    /// <summary>Aralığın geçerli olduğu haftanın günü.</summary>
    public DayOfWeek Gun { get; set; }

    /// <summary>Kliniğin bu zaman diliminde açıldığı yerel saat (ör. 09:00).</summary>
    public TimeOnly BaslangicSaati { get; set; }

    /// <summary>Kliniğin bu zaman diliminde kapandığı yerel saat (ör. 12:00); başlangıç saatinden büyük olmalıdır.</summary>
    public TimeOnly BitisSaati { get; set; }

    /// <summary>Aralığın bağlı olduğu klinik gezinme özelliği.</summary>
    public Klinik Klinik { get; set; } = null!;
}
