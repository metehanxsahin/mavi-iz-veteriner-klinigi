using MaviIz.Web.Data.Entities;

namespace MaviIz.Web.Services;

/// <summary>
/// Yeni randevu oluşturma isteği; sahip kimliği (<c>SahipId</c>) bilerek yer almaz çünkü
/// sahiplik daima sunucu tarafındaki güvenilir oturum taleplerinden okunur.
/// </summary>
/// <param name="EvcilHayvanId">Randevu alınacak evcil hayvanın kimliği.</param>
/// <param name="HizmetId">Uygulanacak klinik hizmetinin kimliği.</param>
/// <param name="VeterinerId">Seçilen yetkin veteriner hekimin kimliği.</param>
/// <param name="KlinikYerelTarihi">İstanbul saat diliminde (<c>Europe/Istanbul</c>) randevu günü.</param>
/// <param name="BaslangicSaati">15 dakikalık adıma uyan yerel başlangıç saati.</param>
public sealed record RandevuOlusturmaIstegi(
    int EvcilHayvanId,
    int HizmetId,
    int VeterinerId,
    DateOnly KlinikYerelTarihi,
    TimeOnly BaslangicSaati);

/// <summary>
/// Bekleyen bir randevuyu güncelleme isteği; yalnızca oturumdaki üyeye ait
/// <see cref="RandevuDurumu.Bekliyor"/> durumundaki kayıtlar değiştirilebilir.
/// </summary>
/// <param name="RandevuId">Güncellenecek randevunun kimliği.</param>
/// <param name="EvcilHayvanId">Üyeye ait hedef evcil hayvanın kimliği.</param>
/// <param name="HizmetId">Seçilen hizmet kimliği.</param>
/// <param name="VeterinerId">Seçilen hekim kimliği.</param>
/// <param name="KlinikYerelTarihi">İstanbul saat diliminde randevu günü.</param>
/// <param name="BaslangicSaati">15 dakikalık adıma uyan yeni yerel başlangıç saati.</param>
public sealed record RandevuGuncellemeIstegi(
    int RandevuId,
    int EvcilHayvanId,
    int HizmetId,
    int VeterinerId,
    DateOnly KlinikYerelTarihi,
    TimeOnly BaslangicSaati);

/// <summary>
/// Üyenin randevu listesinde gösterilecek özet randevu bilgisi.
/// </summary>
public sealed record RandevuOzetBilgisi(
    int Id,
    int EvcilHayvanId,
    string EvcilHayvanAdi,
    int HizmetId,
    string HizmetAdi,
    int VeterinerId,
    string VeterinerAdSoyad,
    string? VeterinerUnvan,
    DateOnly KlinikYerelTarihi,
    TimeOnly BaslangicSaati,
    TimeOnly BitisSaati,
    DateTime BaslangicUtc,
    DateTime BitisUtc,
    int GecerliSureDakika,
    long GecerliUcretKurus,
    RandevuDurumu Durum,
    DateTime OlusturmaTarihiUtc,
    bool MuayeneNotuVarMi);

/// <summary>
/// Tek bir randevunun hayvan, hekim, hizmet, sabitlenmiş süre/ücret ve varsa muayene notu
/// ayrıntılarını taşıyan görünüm ve API sözleşmesi modeli.
/// </summary>
public sealed record RandevuDetayBilgisi(
    int Id,
    int EvcilHayvanId,
    string EvcilHayvanAdi,
    string EvcilHayvanTur,
    string EvcilHayvanIrk,
    int HizmetId,
    string HizmetAdi,
    int VeterinerId,
    string VeterinerAdSoyad,
    string? VeterinerUnvan,
    DateOnly KlinikYerelTarihi,
    TimeOnly BaslangicSaati,
    TimeOnly BitisSaati,
    DateTime BaslangicUtc,
    DateTime BitisUtc,
    int GecerliSureDakika,
    long GecerliUcretKurus,
    RandevuDurumu Durum,
    DateTime OlusturmaTarihiUtc,
    string? MuayeneNotuIcerik,
    string? TedaviOnerisi);

/// <summary>
/// MVC randevu ekranları, REST API ve MCP araçları tarafından ortak çağrılan;
/// sahip doğrulamasını, uygunluk denetimini ve eşzamanlı yazma kilidini tek yerde toplayan randevu servisi.
/// </summary>
public interface IRandevuServisi
{
    /// <summary>Oturumdaki üyeye ait tüm randevuları en yeni tarihten eskiye sıralı döndürür.</summary>
    Task<IslemSonucu<IReadOnlyList<RandevuOzetBilgisi>>> UyeninRandevulariniListeleAsync(
        CancellationToken iptal = default);

    /// <summary>
    /// Belirtilen randevuyu yalnızca oturumdaki üyenin hayvanına aitse döndürür;
    /// yabancı veya bulunamayan kayıtta <see cref="IslemDurumu.Bulunamadi"/> verir.
    /// </summary>
    Task<IslemSonucu<RandevuDetayBilgisi>> UyeninRandevuDetayiniGetirAsync(
        int randevuId,
        CancellationToken iptal = default);

    /// <summary>
    /// Aynı SQLite yazma kilidi (<c>BEGIN IMMEDIATE</c>) içinde sahipliği ve P08 uygunluğunu
    /// yeniden doğrulayarak <see cref="RandevuDurumu.Bekliyor"/> durumunda yeni randevu oluşturur.
    /// </summary>
    Task<IslemSonucu<RandevuDetayBilgisi>> RandevuOlusturAsync(
        RandevuOlusturmaIstegi istek,
        CancellationToken iptal = default);

    /// <summary>
    /// Oturumdaki üyeye ait <see cref="RandevuDurumu.Bekliyor"/> durumundaki randevuyu,
    /// kendisini çakışma sorgusundan hariç tutarak aynı yazma kilidi içinde günceller.
    /// </summary>
    Task<IslemSonucu<RandevuDetayBilgisi>> BekleyenRandevuyuGuncelleAsync(
        RandevuGuncellemeIstegi istek,
        CancellationToken iptal = default);

    /// <summary>
    /// Oturumdaki üyeye ait <see cref="RandevuDurumu.Bekliyor"/> durumundaki randevuyu siler
    /// ve tuttuğu zaman aralığını serbest bırakır.
    /// </summary>
    Task<IslemSonucu> BekleyenRandevuyuSilAsync(
        int randevuId,
        CancellationToken iptal = default);
}
