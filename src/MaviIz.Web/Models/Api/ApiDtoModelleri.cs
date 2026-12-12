namespace MaviIz.Web.Models.Api;

/// <summary>
/// REST API uçlarından HTTP 400/404 hata durumlarında döndürülen Türkçe hata iletisi zarfı.
/// </summary>
/// <param name="Hata">İstemciye ve kullanıcı arayüzüne gösterilecek açıklama.</param>
public sealed record ApiHataDto(string Hata);

/// <summary>
/// Tek bir 15 dakikalık uygun randevu başlangıç seçeneğini yerel saat ve ISO 8601 ofsetli
/// zaman damgasıyla taşıyan veri aktarım nesnesi. Kişisel hasta verisi içermez.
/// </summary>
/// <param name="Baslangic">Yerel saat metni (<c>HH:mm</c>, ör. <c>10:30</c>).</param>
/// <param name="Bitis">Hizmet süresi eklenmiş yerel bitiş saati (<c>HH:mm</c>, ör. <c>11:00</c>).</param>
/// <param name="Etiket">Arayüzde gösterilecek aralık etiketi (ör. <c>10:30–11:00</c>).</param>
/// <param name="BaslangicIso">Klinik saat dilimi ofsetli (<c>+03:00</c>) ISO 8601 başlangıç zamanı.</param>
/// <param name="BitisIso">Klinik saat dilimi ofsetli (<c>+03:00</c>) ISO 8601 bitiş zamanı.</param>
public sealed record UygunSaatSlotApiDto(
    string Baslangic,
    string Bitis,
    string Etiket,
    string BaslangicIso,
    string BitisIso);

/// <summary>
/// Seçilen hizmeti verebilen bir veteriner hekimin kimlik ve o güne ait uygun saat listesi DTO'su.
/// </summary>
/// <param name="VeterinerId">Hekim profilinin kimliği.</param>
/// <param name="AdSoyad">Hekimin görünen adı ve soyadı.</param>
/// <param name="Unvan">Hekimin varsa mesleki unvanı.</param>
/// <param name="UygunSaatler">Hizmet süresine göre süzülmüş boş başlangıç saatleri.</param>
public sealed record UygunHekimApiDto(
    int VeterinerId,
    string AdSoyad,
    string? Unvan,
    IReadOnlyList<UygunSaatSlotApiDto> UygunSaatler);

/// <summary>
/// <c>GET /api/uygun-saatler</c> ucunun döndürdüğü günlük uygunluk DTO'su.
/// Evcil hayvan veya hayvan sahibi hakkında hiçbir kişisel bilgi barındırmaz.
/// </summary>
/// <param name="HizmetId">Seçilen hizmet kimliği.</param>
/// <param name="HizmetAdi">Hizmetin adı.</param>
/// <param name="SureDakika">Hizmetin dakika cinsinden süresi.</param>
/// <param name="UcretKurus">Hizmetin tam sayı kuruş cinsinden güncel ücreti.</param>
/// <param name="UcretTlMetni">Türk Lirası biçimlendirilmiş ücret metni.</param>
/// <param name="HizmetOzeti">Form üst bilgi kutusunda gösterilecek özet.</param>
/// <param name="KlinikYerelTarihi"><c>yyyy-MM-dd</c> biçiminde klinik yerel tarihi.</param>
/// <param name="SaatDilimi">Klinik IANA saat dilimi kimliği (<c>Europe/Istanbul</c>).</param>
/// <param name="Hekimler">Yetkin hekimler ve kalan uygun saat aralıkları.</param>
public sealed record UygunSaatlerApiDto(
    int HizmetId,
    string HizmetAdi,
    int SureDakika,
    long UcretKurus,
    string UcretTlMetni,
    string HizmetOzeti,
    string KlinikYerelTarihi,
    string SaatDilimi,
    IReadOnlyList<UygunHekimApiDto> Hekimler);

/// <summary>
/// <c>GET /api/raporlar/hizmetler</c> ucunun hizmet bazında döndürdüğü özet ciro DTO'su.
/// Kişisel hasta verisi içermez.
/// </summary>
/// <param name="HizmetId">Hizmet kaydının kimliği.</param>
/// <param name="HizmetAdi">Hizmetin adı.</param>
/// <param name="TamamlananAdet">Tarih aralığında tamamlanan randevu sayısı.</param>
/// <param name="CiroKurus">Randevu kayıtlarında saklanan ücretlerden toplanan kuruş cirosu.</param>
/// <param name="CiroTlMetni">Arayüz tablosunda gösterilecek biçimlendirilmiş TL metni.</param>
public sealed record HizmetCiroRaporApiDto(
    int HizmetId,
    string HizmetAdi,
    int TamamlananAdet,
    long CiroKurus,
    string CiroTlMetni);
