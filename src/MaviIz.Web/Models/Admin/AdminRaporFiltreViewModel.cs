namespace MaviIz.Web.Models.Admin;

/// <summary>
/// Admin hizmet ve ciro raporları ekranı açıldığında varsayılan tarih aralığını ve
/// kliniğin yerel saat dilimi bilgisini taşıyan görünüm modeli.
/// </summary>
public sealed class AdminRaporFiltreViewModel
{
    /// <summary>Ekran açılışında başlangıç tarihi alanına yazılacak klinik yerel tarihi.</summary>
    public DateOnly VarsayilanBaslangicTarihi { get; init; }

    /// <summary>Ekran açılışında bitiş tarihi alanına yazılacak klinik yerel tarihi.</summary>
    public DateOnly VarsayilanBitisTarihi { get; init; }

    /// <summary>Tarih sınırlarının yorumlandığı klinik saat dilimi kimliği (<c>Europe/Istanbul</c>).</summary>
    public string SaatDilimi { get; init; } = string.Empty;
}
