namespace MaviIz.Web.Data.Entities;

/// <summary>
/// Bir veteriner hekimin haftanın belirli bir günündeki çalışma/müsaitlik zaman aralığını temsil eder
/// (<see cref="Veteriner"/> ile 1:N).
/// </summary>
/// <remarks>
/// Klinik genel çalışma saatleri açık olsa bile, bir hekime yalnızca kendi
/// <see cref="VeterinerMusaitlik"/> aralıkları ile klinik aralıklarının kesiştiği saatlere randevu verilir.
/// </remarks>
public class VeterinerMusaitlik
{
    /// <summary>Müsaitlik kaydının birincil anahtarı.</summary>
    public int Id { get; set; }

    /// <summary>Müsaitlik aralığının ait olduğu veteriner hekimin yabancı anahtarı.</summary>
    public int VeterinerId { get; set; }

    /// <summary>İlişkilendirilen veteriner hekim.</summary>
    public Veteriner Veteriner { get; set; } = null!;

    /// <summary>Müsaitliğin geçerli olduğu haftanın günü.</summary>
    public DayOfWeek Gun { get; set; }

    /// <summary>Hekimin ilgili günde hasta kabulüne başladığı yerel saat.</summary>
    public TimeOnly BaslangicSaati { get; set; }

    /// <summary>Hekimin ilgili günde hasta kabulünü bitirdiği yerel saat; başlangıç saatinden büyük olmalıdır.</summary>
    public TimeOnly BitisSaati { get; set; }
}
