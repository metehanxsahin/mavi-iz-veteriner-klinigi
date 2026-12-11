using MaviIz.Web.Data.Entities;
using MaviIz.Web.Services;

namespace MaviIz.Web.Models.Hayvanlarim;

/// <summary>
/// Üyenin evcil hayvan detay ve silme onayı ekranlarında kullanılan görünüm modeli.
/// </summary>
public class EvcilHayvanDetayViewModel
{
    /// <summary>Oturumdaki üyeye ait evcil hayvan varlığı.</summary>
    public required EvcilHayvan Hayvan { get; init; }

    /// <summary>Türkçe biçimlendirilmiş kilo metni (ör. <c>4,5 kg</c>).</summary>
    public required string KiloMetni { get; init; }

    /// <summary>Hayvana bağlı toplam randevu sayısı.</summary>
    public int IliskiliRandevuSayisi { get; init; }

    /// <summary>Hayvana bağlı toplam aşı kaydı sayısı.</summary>
    public int IliskiliAsiSayisi { get; init; }

    /// <summary>Hayvana ait randevu ve varsa muayene notu geçmişi satırları.</summary>
    public IReadOnlyList<HayvanMuayeneGecmisiSatiri> MuayeneGecmisi { get; init; } = [];

    /// <summary>Hayvana ait aşı geçmişi ve bugünden itibaren yaklaşan doz takvimi.</summary>
    public HayvanAsiTakvimiSonucu? AsiTakvimi { get; init; }

    /// <summary>Hayvanın randevu veya aşı geçmişi varsa <c>true</c> döner.</summary>
    public bool KlinikGecmisiVarMi => IliskiliRandevuSayisi > 0 || IliskiliAsiSayisi > 0;
}
