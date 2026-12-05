namespace MaviIz.Web.Models.Admin;

/// <summary>
/// Yönetim paneli ana ekranında yöneticinin kimliğini ve klinik özet istatistiklerini gösteren model.
/// </summary>
public sealed class AdminPanelViewModel
{
    /// <summary>Oturumdaki yöneticinin güvenilir kimlik talebinden okunan kullanıcı kimliği.</summary>
    public required string YoneticiKullaniciId { get; init; }

    /// <summary>Oturumdaki yöneticinin e-posta adresi.</summary>
    public required string YoneticiEposta { get; init; }

    /// <summary>Tek klinik kaydının sistemde başlatılıp başlatılmadığını gösterir.</summary>
    public bool KlinikBaslatildiMi { get; init; }

    /// <summary>Başlatılmış kliniğin adı veya henüz başlatılmadığını belirten özet metin.</summary>
    public required string KlinikAdi { get; init; }

    /// <summary>Sistemde kayıtlı toplam kullanıcı sayısı.</summary>
    public int ToplamKullaniciSayisi { get; init; }

    /// <summary>Klinikte tanımlı toplam hizmet sayısı.</summary>
    public int ToplamHizmetSayisi { get; init; }

    /// <summary>Klinikte tanımlı toplam veteriner hekim sayısı.</summary>
    public int ToplamVeterinerSayisi { get; init; }

    /// <summary>Sistemde kayıtlı toplam evcil hayvan sayısı.</summary>
    public int ToplamHayvanSayisi { get; init; }
}
