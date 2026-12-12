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
/// Tamamlanan bir randevu için hekimin muayene bulgularını ve tedavi önerisini kaydetme/düzenleme isteği.
/// </summary>
/// <param name="RandevuId">Notun bağlanacağı tamamlanmış randevunun kimliği.</param>
/// <param name="Icerik">Muayene bulguları ve klinik gözlem metni.</param>
/// <param name="TedaviOnerisi">Varsa ilaç, beslenme veya kontrol önerisi.</param>
public sealed record MuayeneNotuKaydetIstegi(
    int RandevuId,
    string Icerik,
    string? TedaviOnerisi);

/// <summary>
/// Admin ve veteriner hekim yönetim ekranlarında randevu satırlarını listeleyen özet modeli.
/// </summary>
public sealed record YonetimRandevuOzetBilgisi(
    int Id,
    int EvcilHayvanId,
    string EvcilHayvanAdi,
    string SahipAdSoyad,
    string SahipEposta,
    int HizmetId,
    string HizmetAdi,
    int VeterinerId,
    string VeterinerAdSoyad,
    DateOnly KlinikYerelTarihi,
    TimeOnly BaslangicSaati,
    TimeOnly BitisSaati,
    int GecerliSureDakika,
    long GecerliUcretKurus,
    RandevuDurumu Durum,
    bool MuayeneNotuVarMi);

/// <summary>
/// Hayvan sahibinin evcil hayvan detay sayfasında gördüğü randevu ve varsa muayene notu geçmiş satırı.
/// </summary>
public sealed record HayvanMuayeneGecmisiSatiri(
    int RandevuId,
    DateOnly KlinikYerelTarihi,
    TimeOnly BaslangicSaati,
    TimeOnly BitisSaati,
    string HizmetAdi,
    string VeterinerAdSoyad,
    string? VeterinerUnvan,
    int GecerliSureDakika,
    long GecerliUcretKurus,
    RandevuDurumu Durum,
    string? MuayeneNotuIcerik,
    string? TedaviOnerisi,
    DateTime? NotGuncellemeUtc);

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
    /// REST API üzerinden randevunun hayvan sahibi, randevuya atanmış veteriner hekim ya da
    /// Admin rolü tarafından okunmasını denetler; yabancı üye veya eksik kayıtta
    /// <see cref="IslemDurumu.Bulunamadi"/>, atanmamış hekim/yetersiz rolde <see cref="IslemDurumu.Yetkisiz"/> döner.
    /// </summary>
    Task<IslemSonucu<RandevuDetayBilgisi>> YetkiliRandevuDetayiniGetirAsync(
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

    /// <summary>
    /// Admin rolü için klinikteki tüm randevuları isteğe bağlı durum filtresiyle listeler.
    /// </summary>
    Task<IslemSonucu<IReadOnlyList<YonetimRandevuOzetBilgisi>>> TumRandevulariListeleAsync(
        RandevuDurumu? durumFiltresi = null,
        CancellationToken iptal = default);

    /// <summary>
    /// Veteriner rolündeki oturum için yalnızca o hekime atanmış randevuları listeler.
    /// </summary>
    Task<IslemSonucu<IReadOnlyList<YonetimRandevuOzetBilgisi>>> VeterinerinRandevulariniListeleAsync(
        RandevuDurumu? durumFiltresi = null,
        CancellationToken iptal = default);

    /// <summary>
    /// Oturumdaki veteriner hekime atanmış tek bir randevunun ayrıntısını ve muayene notunu getirir;
    /// başka hekime atanmış kayıtlarda <see cref="IslemDurumu.Yetkisiz"/> döner.
    /// </summary>
    Task<IslemSonucu<RandevuDetayBilgisi>> VeterinerinRandevuDetayiniGetirAsync(
        int randevuId,
        CancellationToken iptal = default);

    /// <summary>
    /// <see cref="RandevuDurumu.Bekliyor"/> durumundaki randevuyu yalnızca Admin veya randevuya atanmış
    /// veteriner hekim yetkisiyle <see cref="RandevuDurumu.Onaylandi"/> durumuna geçirir.
    /// </summary>
    Task<IslemSonucu<RandevuDetayBilgisi>> RandevuOnaylaAsync(
        int randevuId,
        CancellationToken iptal = default);

    /// <summary>
    /// <see cref="RandevuDurumu.Bekliyor"/> durumundaki randevuyu yalnızca Admin veya randevuya atanmış
    /// veteriner hekim yetkisiyle <see cref="RandevuDurumu.Reddedildi"/> durumuna geçirir ve saati serbest bırakır.
    /// </summary>
    Task<IslemSonucu<RandevuDetayBilgisi>> RandevuReddetAsync(
        int randevuId,
        CancellationToken iptal = default);

    /// <summary>
    /// <see cref="RandevuDurumu.Onaylandi"/> durumundaki randevuyu yalnızca randevuya atanmış
    /// veteriner hekim yetkisiyle <see cref="RandevuDurumu.Tamamlandi"/> durumuna geçirir.
    /// </summary>
    Task<IslemSonucu<RandevuDetayBilgisi>> RandevuTamamlaAsync(
        int randevuId,
        CancellationToken iptal = default);

    /// <summary>
    /// <see cref="RandevuDurumu.Tamamlandi"/> durumundaki randevuya yalnızca atanmış veteriner
    /// hekim yetkisiyle muayene notu ekler veya mevcut notu günceller.
    /// </summary>
    Task<IslemSonucu<RandevuDetayBilgisi>> MuayeneNotuKaydetAsync(
        MuayeneNotuKaydetIstegi istek,
        CancellationToken iptal = default);

    /// <summary>
    /// Oturumdaki üyenin sahip olduğu evcil hayvanın tüm randevularını ve varsa muayene notlarını
    /// en yeni tarihten eskiye sıralı döndürür.
    /// </summary>
    Task<IslemSonucu<IReadOnlyList<HayvanMuayeneGecmisiSatiri>>> UyeninHayvanRandevuGecmisiniGetirAsync(
        int evcilHayvanId,
        CancellationToken iptal = default);
}
