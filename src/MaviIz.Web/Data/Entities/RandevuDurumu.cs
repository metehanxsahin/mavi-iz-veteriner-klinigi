namespace MaviIz.Web.Data.Entities;

/// <summary>
/// Bir klinik randevusunun yaşam döngüsündeki onay ve tamamlanma durumlarını tanımlar.
/// </summary>
public enum RandevuDurumu
{
    /// <summary>Randevu üye veya MCP tarafından oluşturuldu; Admin ya da atanmış hekim onayı bekliyor ve zaman dilimini tutuyor.</summary>
    Bekliyor = 0,

    /// <summary>Admin veya atanmış veteriner randevuyu onayladı; muayene gerçekleşene kadar zaman dilimi doludur.</summary>
    Onaylandi = 1,

    /// <summary>Randevu reddedildi; tuttuğu zaman aralığı diğer randevular için yeniden serbest kalır.</summary>
    Reddedildi = 2,

    /// <summary>Muayene tamamlandı; hekim muayene notu girebilir ve randevu ciro raporlarına dahil edilir.</summary>
    Tamamlandi = 3
}
