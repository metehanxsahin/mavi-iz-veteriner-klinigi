using MaviIz.Web.Data.Entities;

namespace MaviIz.Web.Models.Randevularim;

/// <summary>
/// <see cref="RandevuDurumu"/> değerlerini Türkçe etiketlere ve Bootstrap 5 rozet
/// sınıflarına dönüştüren yardımcı sınıf.
/// </summary>
public static class RandevuDurumuYardimcisi
{
    /// <summary>Randevu durumunun kullanıcıya gösterilecek Türkçe adını döndürür.</summary>
    public static string TurkceEtiket(RandevuDurumu durum) => durum switch
    {
        RandevuDurumu.Bekliyor => "Bekliyor",
        RandevuDurumu.Onaylandi => "Onaylandı",
        RandevuDurumu.Reddedildi => "Reddedildi",
        RandevuDurumu.Tamamlandi => "Tamamlandı",
        _ => "Bilinmiyor"
    };

    /// <summary>Randevu durumu rozeti için Bootstrap 5 arka plan sınıfını döndürür.</summary>
    public static string RozetSinifi(RandevuDurumu durum) => durum switch
    {
        RandevuDurumu.Bekliyor => "text-bg-warning text-dark",
        RandevuDurumu.Onaylandi => "text-bg-success",
        RandevuDurumu.Reddedildi => "text-bg-danger",
        RandevuDurumu.Tamamlandi => "text-bg-primary",
        _ => "text-bg-secondary"
    };
}
