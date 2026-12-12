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

/// <summary>
/// <c>POST /api/randevular</c> ucuna gönderilen randevu oluşturma istek DTO'su.
/// </summary>
/// <remarks>
/// İstek DTO'su tasarım kararı (Güvenilir kaynaklar):
/// - Bu DTO bilerek yalnızca üyenin seçebileceği dört girdi alanını taşır: hangi hayvan için
///   (<see cref="HayvanId"/>), hangi hizmetin (<see cref="HizmetId"/>), hangi hekimden
///   (<see cref="HekimId"/>) ve saat dilimi ofsetiyle birlikte hangi başlangıç anında
///   (<see cref="Baslangic"/>, ör. <c>2026-12-14T10:30:00+03:00</c>) randevu istendiği.
/// - Hayvan sahibi kimliği (<c>SahipId</c>) bu modelde yer almaz; sunucu oturumdaki/bearer
///   belirtecindeki doğrulanmış kullanıcı taleplerinden (<c>ClaimTypes.NameIdentifier</c>) okur.
/// - Randevu ücreti (<c>GecerliUcretKurus</c>), süresi (<c>GecerliSureDakika</c>) ve başlangıç durumu
///   (<c>Bekliyor</c>) istemciden kesinlikle kabul edilmez; ortak P09 servisi bunları sunucudaki
///   güncel hizmet kaydından hesaplayıp randevuya kilitler.
/// </remarks>
/// <param name="HayvanId">Oturumdaki üyeye ait evcil hayvan kimliği.</param>
/// <param name="HizmetId">Talep edilen klinik hizmetinin kimliği.</param>
/// <param name="HekimId">Seçilen yetkin veteriner hekim kimliği.</param>
/// <param name="Baslangic">Saat dilimi içeren ISO 8601 başlangıç zamanı (<c>2026-12-14T10:30:00+03:00</c>).</param>
public sealed record RandevuOlusturApiIstegiDto(
    int? HayvanId,
    int? HizmetId,
    int? HekimId,
    string? Baslangic);

/// <summary>
/// <c>POST /api/randevular</c> (201) ve <c>GET /api/randevular/{id}</c> (200) uçlarının döndürdüğü
/// randevu detay DTO'su.
/// </summary>
/// <remarks>
/// Cevap DTO'su tasarım kararı (Yalnız görünür alanlar):
/// - Randevuyu oluşturan veya yetkili olarak inceleyen (hayvan sahibi, atanmış veteriner ya da Admin)
///   kullanıcının randevu detay ekranında görebildiği hayvan, hizmet, hekim, tarih/saat, süre,
///   kilitli ücret ve varsa muayene notu alanlarını içerir.
/// - Sahip kullanıcı ID'si, e-posta adresi, parola özeti, güvenlik damgası veya veritabanı
///   iç denetim sütunları bu sözleşmeye kesinlikle konulmaz.
/// - Ücret (<see cref="UcretKurus"/>, <see cref="UcretTlMetni"/>) ve süre (<see cref="SureDakika"/>)
///   alanları istemci girdisinden değil sunucunun hizmet kaydından sabitlediği değerlerden gelir.
/// </remarks>
public sealed record RandevuDetayApiDto(
    int Id,
    int HayvanId,
    string HayvanAdi,
    string HayvanTur,
    string HayvanIrk,
    int HizmetId,
    string HizmetAdi,
    int HekimId,
    string HekimAdSoyad,
    string? HekimUnvan,
    string Tarih,
    string Baslangic,
    string Bitis,
    string SaatAraligi,
    string SaatDilimi,
    int SureDakika,
    long UcretKurus,
    string UcretTlMetni,
    string Durum,
    string? MuayeneNotu,
    string? TedaviOnerisi);
