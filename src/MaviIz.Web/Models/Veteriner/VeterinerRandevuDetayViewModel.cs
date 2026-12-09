using MaviIz.Web.Services;

namespace MaviIz.Web.Models.VeterinerPanel;

/// <summary>
/// Veteriner randevu detay ekranında randevu bilgisi ile varsa mevcut muayene notu formunu
/// bir arada taşıyan görünüm modeli.
/// </summary>
public class VeterinerRandevuDetayViewModel
{
    /// <summary>Hekime atanmış randevunun ayrıntılı bilgisi.</summary>
    public required RandevuDetayBilgisi Randevu { get; init; }

    /// <summary>Tamamlanmış randevu için muayene notu ekleme/düzenleme formu.</summary>
    public required MuayeneNotuFormViewModel MuayeneNotuFormu { get; init; }
}
