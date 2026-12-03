namespace MaviIz.Web.Services;

/// <summary>
/// Mavi İz Veteriner Kliniği için yerel İstanbul saat dilimi çözümlemesini,
/// bugünün klinik tarihini ve yerel–UTC zaman dönüşümlerini tek noktada sağlayan sözleşme.
/// </summary>
public interface IKlinikSaatServisi
{
    /// <summary>Kliniğin IANA saat dilimi kimliği (<c>Europe/Istanbul</c>).</summary>
    string SaatDilimiKimligi { get; }

    /// <summary>İşletim sisteminde çözümlenmiş İstanbul <see cref="TimeZoneInfo"/> nesnesi.</summary>
    TimeZoneInfo KlinikSaatDilimi { get; }

    /// <summary>İç enjekte edilen <see cref="TimeProvider"/> üzerinden o anki UTC tarih/saati verir.</summary>
    DateTime SimdiUtc { get; }

    /// <summary>Klinik saat dilimine göre bugünün yerel takvim tarihini verir.</summary>
    DateOnly BugunKlinikTarihi { get; }

    /// <summary>
    /// Verilen yerel klinik tarih ve saatini veritabanında saklanacak UTC <see cref="DateTime"/> değerine çevirir.
    /// </summary>
    /// <param name="tarih">Klinik yerel tarihi (ör. 2026-12-07).</param>
    /// <param name="saat">Klinik yerel saati (ör. 10:00).</param>
    /// <returns><see cref="DateTimeKind.Utc"/> işaretli karşılık gelen an.</returns>
    DateTime YereldenUtcYeCevir(DateOnly tarih, TimeOnly saat);

    /// <summary>
    /// Verilen yerel veya belirsiz türdeki <see cref="DateTime"/> değerini UTC <see cref="DateTime"/> değerine çevirir.
    /// </summary>
    /// <param name="yerelTarihSaat">Yerel klinik saati veya zaten UTC olan tarih/saat değeri.</param>
    /// <returns><see cref="DateTimeKind.Utc"/> işaretli tarih/saat.</returns>
    DateTime YereldenUtcYeCevir(DateTime yerelTarihSaat);

    /// <summary>
    /// Veritabanından okunan UTC tarih/saat değerini klinik yerel saatine çevirir.
    /// </summary>
    /// <param name="utcTarihSaat"><see cref="DateTimeKind.Utc"/> işaretli tarih/saat.</param>
    /// <returns>Klinik yerel saatine dönüştürülmüş <see cref="DateTime"/>.</returns>
    DateTime UtcDenYereleCevir(DateTime utcTarihSaat);

    /// <summary>
    /// Veritabanından okunan UTC tarih/saat değerini klinik yerel ofsetiyle (<c>+03:00</c>) birlikte döndürür.
    /// </summary>
    /// <param name="utcTarihSaat"><see cref="DateTimeKind.Utc"/> işaretli tarih/saat.</param>
    /// <returns>Klinik saat dilimi ofsetini taşıyan <see cref="DateTimeOffset"/>.</returns>
    DateTimeOffset UtcDenYerelOffseteCevir(DateTime utcTarihSaat);
}
