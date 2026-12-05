using MaviIz.Web.Data.Entities;

namespace MaviIz.Web.Services;

/// <summary>
/// Tek klinik kaydını başlatma, klinik bilgilerini güncelleme ve haftalık çalışma
/// aralıklarını (öğle arası ve kapalı günler dahil) yönetme sözleşmesi.
/// </summary>
public interface IKlinikYonetimServisi
{
    /// <summary>
    /// Veritabanındaki tek kliniği haftalık çalışma aralıklarıyla birlikte döndürür;
    /// boş veritabanında henüz klinik başlatılmamışsa <c>null</c> döner.
    /// </summary>
    /// <param name="iptal">İptal belirteci.</param>
    /// <returns>Klinik kaydı veya <c>null</c>.</returns>
    Task<Klinik?> TekKlinigiGetirAsync(CancellationToken iptal = default);

    /// <summary>
    /// Tek kliniği ilk kez başlatır veya mevcut kliniğin ad, adres ve telefon bilgilerini günceller.
    /// Yalnızca <c>Admin</c> rolündeki oturumlara açıktır.
    /// </summary>
    /// <param name="ad">Kliniğin adı (ör. Mavi İz Veteriner Kliniği).</param>
    /// <param name="adres">Kliniğin adresi (isteğe bağlı).</param>
    /// <param name="telefon">Kliniğin telefonu (isteğe bağlı).</param>
    /// <param name="iptal">İptal belirteci.</param>
    /// <returns>Güncellenmiş klinik kaydını içeren işlem sonucu.</returns>
    Task<IslemSonucu<Klinik>> KlinikBilgileriniKaydetAsync(
        string ad,
        string? adres,
        string? telefon,
        CancellationToken iptal = default);

    /// <summary>
    /// Kliniğin haftanın seçilen gününe yeni bir açık çalışma aralığı ekler.
    /// Bitişin başlangıçtan erken olması veya aynı gündeki başka bir aralıkla örtüşmesi reddedilir.
    /// Yalnızca <c>Admin</c> rolündeki oturumlara açıktır.
    /// </summary>
    /// <param name="gun">Haftanın günü.</param>
    /// <param name="baslangicSaati">Açılış saati.</param>
    /// <param name="bitisSaati">Kapanış saati.</param>
    /// <param name="iptal">İptal belirteci.</param>
    /// <returns>Oluşturulan aralığı içeren işlem sonucu.</returns>
    Task<IslemSonucu<KlinikCalismaAraligi>> CalismaAraligiEkleAsync(
        DayOfWeek gun,
        TimeOnly baslangicSaati,
        TimeOnly bitisSaati,
        CancellationToken iptal = default);

    /// <summary>
    /// Belirtilen çalışma aralığını siler (ör. bir günü kapatmak veya öğle arası saatlerini yenilemek için).
    /// Yalnızca <c>Admin</c> rolündeki oturumlara açıktır.
    /// </summary>
    /// <param name="aralikId">Silinecek çalışma aralığının kimliği.</param>
    /// <param name="iptal">İptal belirteci.</param>
    /// <returns>İşlem sonucu.</returns>
    Task<IslemSonucu> CalismaAraligiSilAsync(int aralikId, CancellationToken iptal = default);
}
