using System.ComponentModel.DataAnnotations;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Services;

namespace MaviIz.Web.Models.Randevularim;

/// <summary>
/// Üyenin yeni randevu oluşturma ve bekleyen randevuyu düzenleme ekranları için form görünüm modeli.
/// </summary>
/// <remarks>
/// Güvenlik ve iş kuralı kararı: Bu modelde bilerek <c>SahipId</c>, <c>GecerliSureDakika</c>,
/// <c>GecerliUcretKurus</c> ve <c>Durum</c> alanları yer almaz. Kullanıcı yalnızca kendi hayvanını,
/// hizmeti, tarihi, yetkin hekimi ve uygun başlangıç saatini seçer; süre, bitiş saati, ücret ve
/// başlangıç durumu (<see cref="RandevuDurumu.Bekliyor"/>) sunucu katmanında hesaplanır.
/// </remarks>
public class RandevuFormViewModel
{
    /// <summary>Düzenleme akışında hedef randevunun kimliği; yeni randevuda <c>null</c> olur.</summary>
    public int? Id { get; set; }

    /// <summary>Randevu alınacak, oturumdaki üyeye ait evcil hayvanın kimliği.</summary>
    [Required(ErrorMessage = "Lütfen bir evcil hayvan seçin.")]
    [Display(Name = "Evcil Hayvan")]
    public int? EvcilHayvanId { get; set; }

    /// <summary>Seçilen klinik hizmetinin kimliği.</summary>
    [Required(ErrorMessage = "Lütfen bir hizmet seçin.")]
    [Display(Name = "Hizmet")]
    public int? HizmetId { get; set; }

    /// <summary>İstanbul saat dilimine (<c>Europe/Istanbul</c>) göre randevu takvim tarihi.</summary>
    [Required(ErrorMessage = "Lütfen randevu tarihini seçin.")]
    [DataType(DataType.Date)]
    [Display(Name = "Randevu Tarihi")]
    public DateOnly? KlinikYerelTarihi { get; set; }

    /// <summary>Seçilen hizmeti verebilen veteriner hekimin kimliği.</summary>
    [Required(ErrorMessage = "Lütfen uygun bir veteriner hekim seçin.")]
    [Display(Name = "Veteriner Hekim")]
    public int? VeterinerId { get; set; }

    /// <summary>15 dakikalık adıma uyan seçili yerel başlangıç saati (<c>HH:mm</c> biçiminde).</summary>
    [Required(ErrorMessage = "Lütfen uygun bir başlangıç saati seçin.")]
    [Display(Name = "Başlangıç Saati")]
    public string? BaslangicSaati { get; set; }

    /// <summary>Sunucuda oturumdaki üye için yüklenen evcil hayvan seçenekleri.</summary>
    public IReadOnlyList<EvcilHayvan> UyeHayvanlari { get; set; } = [];

    /// <summary>Klinikte randevu alınabilen aktif hizmet seçenekleri.</summary>
    public IReadOnlyList<Hizmet> AktifHizmetler { get; set; } = [];

    /// <summary>Seçili hizmet ve tarih için P08 uygunluk servisinden hesaplanan güncel saat seçenekleri.</summary>
    public GunlukUygunlukSonucu? Uygunluk { get; set; }

    /// <summary>Seçili hizmetin okunaklı özeti (ör. <c>Genel Muayene · 30 dakika · 600,00 TL</c>).</summary>
    public string? SeciliHizmetOzeti { get; set; }

    /// <summary>Form açıkken seçili saatin başka bir oturum tarafından doldurulması hâlinde gösterilen uyarı.</summary>
    public string? DolulukUyarisi { get; set; }

    /// <summary>Tarayıcı tarih girişinin alt sınırı olarak kullanılan ISO klinik bugünü.</summary>
    public string BugunKlinikTarihiIso { get; set; } = string.Empty;
}
