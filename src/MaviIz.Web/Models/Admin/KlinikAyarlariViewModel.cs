using MaviIz.Web.Data.Entities;

namespace MaviIz.Web.Models.Admin;

/// <summary>
/// Yönetim panelindeki Klinik Saatleri sayfasının tüm durumunu (tek klinik bilgisi,
/// haftalık çalışma aralıkları ve yeni aralık ekleme formu) taşıyan model.
/// </summary>
public sealed class KlinikAyarlariViewModel
{
    /// <summary>Veritabanında tek klinik kaydının henüz oluşturulup oluşturulmadığını gösterir.</summary>
    public bool KlinikBaslatildiMi { get; init; }

    /// <summary>Kliniğin yapılandırılmış saat dilimi kimliği.</summary>
    public required string SaatDilimi { get; init; }

    /// <summary>Klinik adı, adresi ve telefonunu düzenleyen form modeli.</summary>
    public required KlinikBilgiFormViewModel KlinikBilgi { get; init; }

    /// <summary>Yeni bir çalışma aralığı ekleyen form modeli.</summary>
    public required CalismaAraligiFormViewModel YeniAralik { get; init; }

    /// <summary>Kayıtlı çalışma aralıklarının listesi.</summary>
    public IReadOnlyList<KlinikCalismaAraligi> CalismaAraliklari { get; init; } = [];
}
