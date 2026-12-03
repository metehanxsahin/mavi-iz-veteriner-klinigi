namespace MaviIz.Web.Services;

/// <summary>
/// Windows ve Linux ortamlarda İstanbul saat dilimini tek bir yerden çözen, tüm randevu ve rapor
/// hesaplarında klinik yerel saati ile UTC arasında tutarlı dönüşüm yapan servis.
/// </summary>
/// <remarks>
/// Amaç: Randevular veritabanında UTC olarak saklanırken kullanıcı, hekim müsaitliği ve çalışma saatleri
/// İstanbul saatine (<c>UTC+03:00</c>) göre çalışır. Bu servis tüm dönüşümleri tek noktada toplar;
/// testlerde <see cref="TimeProvider"/> sabitlenerek gece yarısı ve geçmiş saat sınırları güvenle sınanır.
/// </remarks>
public sealed class KlinikSaatServisi : IKlinikSaatServisi
{
    private readonly TimeProvider _zamanSaglayici;

    /// <summary>
    /// Varsayılan sistem zamanını veya testler için sahte bir <see cref="TimeProvider"/> örneğini alarak
    /// İstanbul saat servisini başlatır.
    /// </summary>
    /// <param name="zamanSaglayici">İsteğe bağlı zaman sağlayıcısı; <c>null</c> ise <see cref="TimeProvider.System"/> kullanılır.</param>
    public KlinikSaatServisi(TimeProvider? zamanSaglayici = null)
    {
        _zamanSaglayici = zamanSaglayici ?? TimeProvider.System;
        KlinikSaatDilimi = IstanbulSaatDiliminiCoz();
    }

    /// <inheritdoc />
    public string SaatDilimiKimligi => "Europe/Istanbul";

    /// <inheritdoc />
    public TimeZoneInfo KlinikSaatDilimi { get; }

    /// <inheritdoc />
    public DateTime SimdiUtc => _zamanSaglayici.GetUtcNow().UtcDateTime;

    /// <inheritdoc />
    public DateOnly BugunKlinikTarihi
    {
        get
        {
            // Gece yarısı sınır örneği: UTC saati 2026-12-06 21:30Z iken İstanbul (+03:00)
            // 2026-12-07 00:30'dur. Bu nedenle yaklaşan doz ve randevu sorgularında UTC tarihi değil,
            // İstanbul saat dilimine çevrilmiş yerel gün esas alınır.
            var yerelSimdi = TimeZoneInfo.ConvertTimeFromUtc(SimdiUtc, KlinikSaatDilimi);
            return DateOnly.FromDateTime(yerelSimdi);
        }
    }

    /// <summary>
    /// İşletim sisteminde önce IANA <c>Europe/Istanbul</c>, Windows’ta bulunmazsa
    /// <c>Turkey Standard Time</c> saat dilimi kimliğini çözümler.
    /// </summary>
    /// <returns>Çözümlenmiş İstanbul <see cref="TimeZoneInfo"/> nesnesi.</returns>
    /// <exception cref="TimeZoneNotFoundException">Her iki saat dilimi kimliği de sistemde bulunamazsa fırlatılır.</exception>
    public static TimeZoneInfo IstanbulSaatDiliminiCoz()
    {
        // Veri akışı: Modern .NET sistemlerde IANA kimliği ("Europe/Istanbul") önceliklidir;
        // eski veya kısıtlı Windows saat dilimi veritabanlarında Windows kimliği ("Turkey Standard Time")
        // yedek olarak çözülür. İkisi de yoksa sessizce UTC'ye düşmek yerine hata fırlatılır.
        if (TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Istanbul", out var ianaSaatDilimi))
        {
            return ianaSaatDilimi;
        }

        if (TimeZoneInfo.TryFindSystemTimeZoneById("Turkey Standard Time", out var windowsSaatDilimi))
        {
            return windowsSaatDilimi;
        }

        throw new TimeZoneNotFoundException(
            "Sistem üzerinde 'Europe/Istanbul' veya 'Turkey Standard Time' saat dilimi bulunamadı.");
    }

    /// <summary>
    /// Klinik yerel tarih ve saatini veritabanına yazılmak üzere UTC zamana çevirir.
    /// </summary>
    /// <param name="tarih">Yerel tarih.</param>
    /// <param name="saat">Yerel saat.</param>
    /// <returns>UTC (<see cref="DateTimeKind.Utc"/>) karşılığı.</returns>
    /// <remarks>
    /// Sınır örneği: <c>2026-12-07 10:00</c> İstanbul yerel saati, UTC+3 farkı düşülerek
    /// <c>2026-12-07 07:00:00Z</c> olarak döndürülür.
    /// </remarks>
    public DateTime YereldenUtcYeCevir(DateOnly tarih, TimeOnly saat)
    {
        var yerelTarihSaat = tarih.ToDateTime(saat, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(yerelTarihSaat, KlinikSaatDilimi);
    }

    /// <summary>
    /// Verilen <see cref="DateTime"/> değerini türüne göre güvenli biçimde UTC'ye dönüştürür.
    /// </summary>
    /// <param name="yerelTarihSaat">Dönüştürülecek tarih/saat.</param>
    /// <returns><see cref="DateTimeKind.Utc"/> işaretli değer.</returns>
    public DateTime YereldenUtcYeCevir(DateTime yerelTarihSaat)
    {
        return yerelTarihSaat.Kind switch
        {
            DateTimeKind.Utc => yerelTarihSaat,
            DateTimeKind.Local => yerelTarihSaat.ToUniversalTime(),
            // Unspecified türü formdan veya kullanıcıdan gelen İstanbul yerel saatini temsil eder.
            _ => TimeZoneInfo.ConvertTimeToUtc(yerelTarihSaat, KlinikSaatDilimi)
        };
    }

    /// <summary>
    /// UTC saklanan randevu/rapor zamanını klinik yerel saatine çevirir.
    /// </summary>
    /// <param name="utcTarihSaat"><see cref="DateTimeKind.Utc"/> işaretli zaman.</param>
    /// <returns>İstanbul saat dilimindeki yerel <see cref="DateTime"/>.</returns>
    /// <exception cref="ArgumentException">
    /// Girdi <see cref="DateTimeKind.Utc"/> değilse çift saat kaymasını önlemek için fırlatılır.
    /// </exception>
    public DateTime UtcDenYereleCevir(DateTime utcTarihSaat)
    {
        // Önemli ret koşulu: Kind değeri Unspecified veya Local olan bir zamana yeniden UTC'den yerele
        // dönüşüm uygulamak 3 saatlik sessiz kaymaya yol açacağından açıkça reddedilir.
        if (utcTarihSaat.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "Klinik saatine çevrilecek tarih/saat değeri DateTimeKind.Utc türünde olmalıdır.",
                nameof(utcTarihSaat));
        }

        return TimeZoneInfo.ConvertTimeFromUtc(utcTarihSaat, KlinikSaatDilimi);
    }

    /// <summary>
    /// UTC saklanan zamanı İstanbul ofsetiyle (<c>+03:00</c>) birlikte <see cref="DateTimeOffset"/> olarak döndürür.
    /// </summary>
    /// <param name="utcTarihSaat"><see cref="DateTimeKind.Utc"/> işaretli zaman.</param>
    /// <returns>İstanbul ofsetini içeren <see cref="DateTimeOffset"/>.</returns>
    /// <exception cref="ArgumentException">Girdi <see cref="DateTimeKind.Utc"/> değilse fırlatılır.</exception>
    public DateTimeOffset UtcDenYerelOffseteCevir(DateTime utcTarihSaat)
    {
        if (utcTarihSaat.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "Ofsetli yerel zamana çevrilecek değer DateTimeKind.Utc türünde olmalıdır.",
                nameof(utcTarihSaat));
        }

        var utcOffset = new DateTimeOffset(utcTarihSaat, TimeSpan.Zero);
        return TimeZoneInfo.ConvertTime(utcOffset, KlinikSaatDilimi);
    }
}
