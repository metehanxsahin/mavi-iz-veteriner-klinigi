using MaviIz.Web.Data.Entities;

namespace MaviIz.Web.Models.Admin;

/// <summary>
/// Veteriner detay ve silme ekranlarında profili, ilişkili randevu/aşı sayılarını ve
/// haftalık müsaitlik ekleme formunu taşıyan model.
/// </summary>
public sealed class VeterinerDetayViewModel
{
    /// <summary>Görüntülenen veya silinmek istenen veteriner varlığı.</summary>
    public required Veteriner Veteriner { get; init; }

    /// <summary>Hekime ait geçmiş veya aktif toplam randevu sayısı.</summary>
    public int IliskiliRandevuSayisi { get; init; }

    /// <summary>Hekim tarafından kaydedilmiş toplam aşı sayısı.</summary>
    public int IliskiliAsiSayisi { get; init; }

    /// <summary>Detay sayfasındaki yeni müsaitlik aralığı ekleme formu.</summary>
    public required VeterinerMusaitlikFormViewModel YeniMusaitlik { get; init; }
}
