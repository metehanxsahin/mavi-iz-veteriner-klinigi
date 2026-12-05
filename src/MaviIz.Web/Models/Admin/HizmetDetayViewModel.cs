using MaviIz.Web.Data.Entities;

namespace MaviIz.Web.Models.Admin;

/// <summary>
/// Hizmet detay ve silme onayı ekranlarında hizmet bilgilerini, TL karşılığını ve
/// ilişkili randevu/hekim kullanım sayılarını göstermek için kullanılan görünüm modeli.
/// </summary>
public sealed class HizmetDetayViewModel
{
    /// <summary>Görüntülenen veya silinmek istenen hizmet varlığı.</summary>
    public required Hizmet Hizmet { get; init; }

    /// <summary>Kuruş tutarının biçimlendirilmiş Türkçe TL karşılığı (ör. 600,00 TL).</summary>
    public required string UcretTlMetni { get; init; }

    /// <summary>Bu hizmete bağlı toplam randevu sayısı (0'dan büyükse silme engellenir).</summary>
    public int IliskiliRandevuSayisi { get; init; }

    /// <summary>Bu hizmeti verebilen veteriner sayısı.</summary>
    public int AtanmisVeterinerSayisi { get; init; }
}
