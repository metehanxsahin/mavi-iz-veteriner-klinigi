namespace MaviIz.Web.Services;

/// <summary>
/// Klinik veya veteriner hekime ait tek bir yerel çalışma/kesişim zaman aralığını
/// (<c>BaslangicSaati</c> dahil, <c>BitisSaati</c> hariç) temsil eder.
/// </summary>
/// <param name="BaslangicSaati">Aralığın klinik yerel saatindeki başlangıcı.</param>
/// <param name="BitisSaati">Aralığın klinik yerel saatindeki bitişi.</param>
public sealed record SaatAraligi(TimeOnly BaslangicSaati, TimeOnly BitisSaati);

/// <summary>
/// Seçilen hizmetin tamamının sığdığı, 15 dakikalık adımlarla üretilmiş tek bir uygun başlangıç
/// seçeneğini hem klinik yerel saati (<c>Europe/Istanbul</c>) hem de veritabanı UTC karşılığıyla taşır.
/// </summary>
/// <param name="BaslangicSaati">Randevunun klinik yerel saatindeki başlangıcı (ör. <c>10:30</c>).</param>
/// <param name="BitisSaati">Hizmet süresi eklendikten sonraki klinik yerel bitiş saati (ör. <c>11:00</c>).</param>
/// <param name="BaslangicUtc">Randevu başlangıcının <see cref="DateTimeKind.Utc"/> karşılığı.</param>
/// <param name="BitisUtc">Randevu bitişinin <see cref="DateTimeKind.Utc"/> karşılığı.</param>
public sealed record UygunSaatSecenegi(
    TimeOnly BaslangicSaati,
    TimeOnly BitisSaati,
    DateTime BaslangicUtc,
    DateTime BitisUtc);

/// <summary>
/// İstenen hizmeti verebilen tek bir veteriner hekim için o güne ait tüm uygun randevu saatlerini taşır.
/// </summary>
/// <param name="VeterinerId">Hekim profilinin birincil anahtarı.</param>
/// <param name="AdSoyad">Hekimin görünen adı ve soyadı.</param>
/// <param name="Unvan">Hekimin varsa mesleki unvanı.</param>
/// <param name="UygunSaatler">15 dakikalık adımlarla hesaplanmış uygun başlangıç seçenekleri.</param>
public sealed record HekimUygunlukBilgisi(
    int VeterinerId,
    string AdSoyad,
    string? Unvan,
    IReadOnlyList<UygunSaatSecenegi> UygunSaatler);

/// <summary>
/// Belirli bir hizmet ve klinik yerel tarihi için yetkin tüm hekimlerin günlük uygunluk özetini taşır.
/// </summary>
/// <param name="HizmetId">Seçilen hizmetin birincil anahtarı.</param>
/// <param name="HizmetAdi">Hizmetin adı.</param>
/// <param name="SureDakika">Seçilen hizmetin dakika cinsinden süresi (ör. 30).</param>
/// <param name="UcretKurus">Hizmetin tam sayı kuruş cinsinden güncel ücreti.</param>
/// <param name="KlinikYerelTarihi">Hesaplama yapılan İstanbul yerel takvim tarihi.</param>
/// <param name="SaatDilimi">Klinik saat dilimi kimliği (<c>Europe/Istanbul</c>).</param>
/// <param name="Hekimler">Seçilen hizmeti verebilen hekimler ve her biri için uygun saat listesi.</param>
public sealed record GunlukUygunlukSonucu(
    int HizmetId,
    string HizmetAdi,
    int SureDakika,
    long UcretKurus,
    DateOnly KlinikYerelTarihi,
    string SaatDilimi,
    IReadOnlyList<HekimUygunlukBilgisi> Hekimler);

/// <summary>
/// Tek bir başlangıç saati için yapılan uygunluk denetimi geçtiğinde hem liste hem de kaydetme
/// işleminin aynı sınırlarla kullandığı doğrulanmış UTC/yerel zaman ve güncel tarife bilgisini döndürür.
/// </summary>
/// <param name="HizmetId">Hizmet birincil anahtarı.</param>
/// <param name="VeterinerId">Veteriner birincil anahtarı.</param>
/// <param name="KlinikYerelTarihi">Klinik yerel tarihi.</param>
/// <param name="BaslangicSaati">Doğrulanmış yerel başlangıç saati.</param>
/// <param name="BitisSaati">Hizmet süresine göre hesaplanmış yerel bitiş saati.</param>
/// <param name="BaslangicUtc">Veritabanına yazılacak <see cref="DateTimeKind.Utc"/> başlangıç zamanı.</param>
/// <param name="BitisUtc">Veritabanına yazılacak <see cref="DateTimeKind.Utc"/> bitiş zamanı.</param>
/// <param name="GecerliSureDakika">Kayıt anında hizmetten alınan süre (dakika).</param>
/// <param name="GecerliUcretKurus">Kayıt anında hizmetten alınan ücret (kuruş).</param>
public sealed record RandevuZamanAraligiBilgisi(
    int HizmetId,
    int VeterinerId,
    DateOnly KlinikYerelTarihi,
    TimeOnly BaslangicSaati,
    TimeOnly BitisSaati,
    DateTime BaslangicUtc,
    DateTime BitisUtc,
    int GecerliSureDakika,
    long GecerliUcretKurus);

/// <summary>
/// Seçilen hizmetin süresine, kliniğin çalışma saatlerine, hekimin yetkinlik ve müsaitlik
/// aralıklarına ve aktif randevu doluluğuna göre uygun randevu zamanlarını tek merkezden
/// hesaplayan ortak iş servisi sözleşmesi.
/// </summary>
/// <remarks>
/// MVC randevu ekranları, REST API uygunluk ucu, randevu oluşturma/güncelleme servisi ve MCP
/// araçları bu tek sözleşmeyi çağırarak liste ile kaydetme anındaki sınırların birebir aynı kalmasını sağlar.
/// </remarks>
public interface IRandevuUygunlukServisi
{
    /// <summary>
    /// Verilen hizmet ve klinik yerel tarihi için hizmeti verebilen tüm hekimlerin
    /// 15 dakikalık adımlarla uygun başlangıç saatlerini hesaplar.
    /// </summary>
    /// <param name="hizmetId">Uygunluğu hesaplanacak klinik hizmetinin kimliği.</param>
    /// <param name="klinikYerelTarihi">
    /// Sorgulanan günün <c>Europe/Istanbul</c> yerel takvim tarihi. Tüm aralıklar ve geçmiş saat
    /// sınırları klinik saat dilimine göre yorumlanıp <see cref="DateTimeKind.Utc"/> karşılığı üretilir.
    /// </param>
    /// <param name="haricTutulacakRandevuId">
    /// Düzenleme sırasında randevunun kendi tuttuğu aralığı çakışmadan hariç tutmak için isteğe bağlı randevu kimliği.
    /// </param>
    /// <param name="iptal">İptal belirteci.</param>
    /// <returns>
    /// Hizmet bulunamazsa <see cref="IslemDurumu.Bulunamadi"/>, pasifse <see cref="IslemDurumu.GecersizGirdi"/>,
    /// geçerliyse yetkin hekimler ve uygun saat seçeneklerini içeren <see cref="GunlukUygunlukSonucu"/>.
    /// </returns>
    Task<IslemSonucu<GunlukUygunlukSonucu>> UygunSaatleriHesaplaAsync(
        int hizmetId,
        DateOnly klinikYerelTarihi,
        int? haricTutulacakRandevuId = null,
        CancellationToken iptal = default);

    /// <summary>
    /// Belirli bir hizmet, hekim, klinik yerel tarihi ve başlangıç saati için randevu oluşturulabilirliğini
    /// <see cref="UygunSaatleriHesaplaAsync"/> ile aynı kesin sınırlarla doğrular.
    /// </summary>
    /// <param name="hizmetId">Hizmet kimliği.</param>
    /// <param name="veterinerId">Seçilen veteriner hekim kimliği.</param>
    /// <param name="klinikYerelTarihi"><c>Europe/Istanbul</c> yerel takvim tarihi.</param>
    /// <param name="baslangicSaati">15 dakikalık adıma uyan yerel başlangıç saati (ör. <c>10:30</c>).</param>
    /// <param name="haricTutulacakRandevuId">Düzenleme sırasında hariç tutulacak randevunun kimliği.</param>
    /// <param name="iptal">İptal belirteci.</param>
    /// <returns>
    /// Uygunsa UTC aralık ve güncel süre/ücret bilgisi; çakışma varsa <see cref="IslemDurumu.Cakisma"/>,
    /// kural dışıysa <see cref="IslemDurumu.GecersizGirdi"/> veya <see cref="IslemDurumu.Bulunamadi"/>.
    /// </returns>
    Task<IslemSonucu<RandevuZamanAraligiBilgisi>> RandevuZamaniUygunMuAsync(
        int hizmetId,
        int veterinerId,
        DateOnly klinikYerelTarihi,
        TimeOnly baslangicSaati,
        int? haricTutulacakRandevuId = null,
        CancellationToken iptal = default);
}
