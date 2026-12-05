using MaviIz.Web.Data.Entities;

namespace MaviIz.Web.Models.Admin;

/// <summary>
/// Admin panelindeki veteriner listesi ve hizmete göre filtreleme ekranının görünüm modeli.
/// </summary>
public sealed class VeterinerListeViewModel
{
    /// <summary>Tek klinik kaydının başlatılıp başlatılmadığını gösterir.</summary>
    public bool KlinikBaslatildiMi { get; init; }

    /// <summary>Liste filtrelemesinde seçili hizmet kimliği (tümü için <c>null</c>).</summary>
    public int? SeciliHizmetId { get; init; }

    /// <summary>Filtre açılır listesi için klinikte tanımlı hizmetler.</summary>
    public IReadOnlyList<Hizmet> Hizmetler { get; init; } = [];

    /// <summary>Filtreye göre döndürülen veteriner hekim profilleri.</summary>
    public IReadOnlyList<Veteriner> Veterinerler { get; init; } = [];
}
