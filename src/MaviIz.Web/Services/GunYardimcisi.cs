namespace MaviIz.Web.Services;

/// <summary>
/// Haftanın günlerini Türkiye takvim sırasına (Pazartesi–Pazar) göre sıralayan ve
/// Türkçe gün adlarını üreten yardımcı sınıf.
/// </summary>
public static class GunYardimcisi
{
    /// <summary>Pazartesi’den Pazar’a sıralanmış haftanın günleri.</summary>
    public static readonly IReadOnlyList<DayOfWeek> HaftaninGunleri =
    [
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday,
        DayOfWeek.Saturday,
        DayOfWeek.Sunday
    ];

    /// <summary>
    /// <see cref="DayOfWeek"/> değerini Türkçe gün adına çevirir.
    /// </summary>
    /// <param name="gun">Haftanın günü.</param>
    /// <returns>Türkçe gün adı.</returns>
    public static string TurkceGunAdi(DayOfWeek gun) => gun switch
    {
        DayOfWeek.Monday => "Pazartesi",
        DayOfWeek.Tuesday => "Salı",
        DayOfWeek.Wednesday => "Çarşamba",
        DayOfWeek.Thursday => "Perşembe",
        DayOfWeek.Friday => "Cuma",
        DayOfWeek.Saturday => "Cumartesi",
        DayOfWeek.Sunday => "Pazar",
        _ => gun.ToString()
    };

    /// <summary>
    /// Pazar gününü haftanın sonuna koyarak sıralama anahtarı üretir (Pazartesi = 0, Pazar = 6).
    /// </summary>
    /// <param name="gun">Haftanın günü.</param>
    /// <returns>0 ile 6 arasında sıralama değeri.</returns>
    public static int HaftaSiraNo(DayOfWeek gun) => gun == DayOfWeek.Sunday ? 6 : (int)gun - 1;
}
