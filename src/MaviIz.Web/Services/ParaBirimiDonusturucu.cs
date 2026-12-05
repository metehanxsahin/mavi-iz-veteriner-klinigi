using System.Globalization;
using System.Text.RegularExpressions;

namespace MaviIz.Web.Services;

/// <summary>
/// Formlarda TL olarak gösterilip girilen hizmet ücretleri ile veritabanında tam sayı kuruş
/// (<see cref="long"/>) olarak saklanan parasal tutarlar arasındaki dönüşümleri tek noktada yönetir.
/// </summary>
/// <remarks>
/// KRİTİK TASARIM KARARI — Para birimi dönüşümünün tek yerde toplanması:
/// Parasal tutarlar <c>double</c> veya <c>float</c> olarak tutulsaydı ikili kayan nokta yuvarlama
/// farkları ciro toplamlarında kuruş sapmasına yol açabilirdi. Bu nedenle veritabanı her zaman tam
/// sayı kuruş (<c>long</c>) saklar; kullanıcı arayüzü ise TL cinsinden okunur değer gösterir.
/// Dönüşüm mantığı yalnızca bu sınıfta yazılarak denetleyiciler, servisler ve raporlar arasında
/// farklı yuvarlama kuralları oluşması engellenir.
/// Sınır örnekleri:
/// <list type="bullet">
/// <item><description><c>600</c> TL → <c>60000</c> kuruş (Genel Muayene).</description></item>
/// <item><description><c>350</c> TL → <c>35000</c> kuruş (Aşı Uygulaması).</description></item>
/// <item><description><c>0</c> TL → <c>0</c> kuruş (ücretsiz kontrol hizmeti kabul edilir; negatif değer reddedilir).</description></item>
/// </list>
/// </remarks>
public static partial class ParaBirimiDonusturucu
{
    /// <summary>1 Türk Lirası içindeki kuruş sayısı.</summary>
    public const long KurusCarpani = 100;

    /// <summary>Türkçe para biçimlendirmesinde kullanılan kültür bilgisi.</summary>
    public static readonly CultureInfo TurkceKultur = CultureInfo.GetCultureInfo("tr-TR");

    [GeneratedRegex(@"^\d+([.,]\d{1,2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex GecerliTlDeseni();

    /// <summary>
    /// Sıfır veya pozitif bir TL tutarını tam sayı kuruşa çevirir.
    /// </summary>
    /// <param name="tlTutari">TL cinsinden tutar.</param>
    /// <returns>Tam sayı kuruş karşılığı.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tlTutari"/> sıfırdan küçükse fırlatılır.</exception>
    public static long TlDenKurusaCevir(decimal tlTutari)
    {
        if (tlTutari < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(tlTutari), "Hizmet ücreti sıfırdan küçük olamaz.");
        }

        return (long)decimal.Round(tlTutari * KurusCarpani, 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Tam sayı kuruş tutarını ondalıklı TL değerine çevirir.
    /// </summary>
    /// <param name="kurusTutari">Veritabanındaki kuruş tutarı.</param>
    /// <returns>TL karşılığı.</returns>
    public static decimal KurustanTlYeCevir(long kurusTutari) => kurusTutari / (decimal)KurusCarpani;

    /// <summary>
    /// Kullanıcı formundan metin olarak gelen TL değerini (virgül veya nokta ondalık ayırıcılı)
    /// doğrular ve tam sayı kuruşa çevirir.
    /// </summary>
    /// <param name="tlMetni">Kullanıcının girdiği ücret metni (ör. <c>"600"</c>, <c>"350,50"</c> veya <c>"350.50"</c>).</param>
    /// <param name="kurusTutari">Başarılıysa hesaplanan tam sayı kuruş değeri.</param>
    /// <param name="hataMesaji">Geçersizse Türkçe hata açıklaması.</param>
    /// <returns>Dönüşüm geçerliyse <c>true</c>, aksi hâlde <c>false</c>.</returns>
    public static bool TryTlMetnindenKurusaCevir(string? tlMetni, out long kurusTutari, out string? hataMesaji)
    {
        kurusTutari = 0;

        if (string.IsNullOrWhiteSpace(tlMetni))
        {
            hataMesaji = "Hizmet ücreti zorunludur.";
            return false;
        }

        var temizMetin = tlMetni.Trim();
        if (!GecerliTlDeseni().IsMatch(temizMetin))
        {
            hataMesaji = "Ücret sıfır veya daha büyük, en fazla iki ondalık basamaklı geçerli bir TL tutarı olmalıdır (ör. 600 veya 350,50).";
            return false;
        }

        // Hem Türkçe virgül hem de nokta girişini kabul etmek için InvariantCulture öncesinde
        // virgülü noktaya çeviririz; böylece tarayıcı klavye düzeni farklılıkları hata üretmez.
        var standartMetin = temizMetin.Replace(',', '.');
        if (!decimal.TryParse(standartMetin, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var tlTutari)
            || tlTutari < 0m)
        {
            hataMesaji = "Ücret sıfır veya daha büyük geçerli bir TL tutarı olmalıdır.";
            return false;
        }

        // Mantıksız taşmaları önlemek için üst sınır denetimi yapılır.
        if (tlTutari > 10_000_000m)
        {
            hataMesaji = "Girilen hizmet ücreti izin verilen üst sınırı aşıyor.";
            return false;
        }

        kurusTutari = TlDenKurusaCevir(tlTutari);
        hataMesaji = null;
        return true;
    }

    /// <summary>
    /// Tam sayı kuruş tutarını ekranda gösterilecek Türkçe TL metnine dönüştürür (ör. <c>600,00 TL</c>).
    /// </summary>
    /// <param name="kurusTutari">Kuruş cinsinden tutar.</param>
    /// <returns>Türkçe biçimlendirilmiş TL metni.</returns>
    public static string KurustanTlMetnine(long kurusTutari) =>
        $"{KurustanTlYeCevir(kurusTutari).ToString("N2", TurkceKultur)} TL";

    /// <summary>
    /// Tam sayı kuruş tutarını düzenleme formundaki girdi kutusuna uygun TL metnine çevirir
    /// (ör. <c>60000</c> → <c>"600"</c>, <c>35050</c> → <c>"350,5"</c>).
    /// </summary>
    /// <param name="kurusTutari">Kuruş cinsinden tutar.</param>
    /// <returns>Form giriş alanına yazılacak TL metni.</returns>
    public static string KurustanFormDegerine(long kurusTutari) =>
        KurustanTlYeCevir(kurusTutari).ToString("0.##", TurkceKultur);
}
