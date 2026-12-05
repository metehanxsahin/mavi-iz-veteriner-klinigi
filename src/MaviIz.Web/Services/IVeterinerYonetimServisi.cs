using MaviIz.Web.Data.Entities;

namespace MaviIz.Web.Services;

/// <summary>
/// Bir veteriner hekimin detay ekranında gösterilecek profil bilgilerini ve
/// geçmiş kayıt sayılarını taşıyan kayıt.
/// </summary>
/// <param name="Veteriner">Uzmanlık, hizmet, müsaitlik ve kullanıcı hesabı yüklenmiş hekim varlığı.</param>
/// <param name="IliskiliRandevuSayisi">Bu hekime ait toplam randevu sayısı.</param>
/// <param name="IliskiliAsiSayisi">Bu hekim tarafından kaydedilmiş toplam aşı sayısı.</param>
public sealed record VeterinerDetayBilgisi(
    Veteriner Veteriner,
    int IliskiliRandevuSayisi,
    int IliskiliAsiSayisi);

/// <summary>
/// Yeni veteriner hekim profili oluşturma ve tekil bir Identity hesabına bağlama isteği.
/// </summary>
public sealed record VeterinerOlusturmaIstegi(
    string AdSoyad,
    string? Unvan,
    string? Biyografi,
    string? MevcutKullaniciId,
    string? YeniHesapEposta,
    string? YeniHesapParola,
    IReadOnlyList<int> SeciliUzmanlikIdleri,
    string? YeniUzmanliklar,
    IReadOnlyList<int> SeciliHizmetIdleri);

/// <summary>
/// Mevcut bir veteriner hekim profilini, uzmanlık alanlarını ve verebildiği hizmetleri güncelleme isteği.
/// </summary>
public sealed record VeterinerGuncellemeIstegi(
    int Id,
    string AdSoyad,
    string? Unvan,
    string? Biyografi,
    IReadOnlyList<int> SeciliUzmanlikIdleri,
    string? YeniUzmanliklar,
    IReadOnlyList<int> SeciliHizmetIdleri);

/// <summary>
/// Admin panelinde veteriner hekimlerin CRUD işlemlerini, uzmanlık ve hizmet eşleşmelerini,
/// Identity hesabı bire-bir bağlantısını ve haftalık müsaitlik aralıklarını yöneten servis sözleşmesi.
/// </summary>
public interface IVeterinerYonetimServisi
{
    /// <summary>
    /// Sistemdeki veteriner hekimleri (isteğe bağlı olarak seçilen bir hizmeti verebilenlerle sınırlayıp)
    /// uzmanlık, hizmet ve müsaitlik bilgileriyle birlikte listeler.
    /// </summary>
    Task<IReadOnlyList<Veteriner>> TumVeterinerleriListeleAsync(
        int? hizmetId = null,
        CancellationToken iptal = default);

    /// <summary>
    /// Belirtilen hizmeti verebilen veteriner hekimleri veritabanı LINQ filtresiyle döndürür.
    /// </summary>
    Task<IReadOnlyList<Veteriner>> HizmeteGoreVeterinerleriGetirAsync(
        int hizmetId,
        CancellationToken iptal = default);

    /// <summary>
    /// Seçilen veteriner hekimin profilini, bağlı hesabını, uzmanlıklarını, hizmetlerini,
    /// sıralı müsaitlik aralıklarını ve ilişkili kayıt sayılarını döndürür.
    /// </summary>
    Task<VeterinerDetayBilgisi?> VeterinerDetayGetirAsync(int id, CancellationToken iptal = default);

    /// <summary>Sistemdeki tüm uzmanlık alanlarını ad sırasıyla döndürür.</summary>
    Task<IReadOnlyList<Uzmanlik>> TumUzmanliklariListeleAsync(CancellationToken iptal = default);

    /// <summary>
    /// Henüz hiçbir veteriner profiline bağlanmamış Identity kullanıcı hesaplarını döndürür (1:0..1 adayları).
    /// </summary>
    Task<IReadOnlyList<UygulamaKullanicisi>> BagimsizKullanicilariListeleAsync(CancellationToken iptal = default);

    /// <summary>
    /// Yeni bir veteriner hekim profili oluşturur, benzersiz Identity hesabına bağlar ve hesaba
    /// <c>Veteriner</c> rolünü verir. Yalnızca <c>Admin</c> rolündeki oturumlara açıktır.
    /// </summary>
    Task<IslemSonucu<Veteriner>> VeterinerOlusturAsync(
        VeterinerOlusturmaIstegi istek,
        CancellationToken iptal = default);

    /// <summary>
    /// Mevcut veteriner hekimin bilgilerini, uzmanlıklarını ve verebildiği hizmetleri günceller.
    /// Yalnızca <c>Admin</c> rolündeki oturumlara açıktır.
    /// </summary>
    Task<IslemSonucu<Veteriner>> VeterinerGuncelleAsync(
        VeterinerGuncellemeIstegi istek,
        CancellationToken iptal = default);

    /// <summary>
    /// Randevu veya aşı geçmişi bulunmayan bağımsız hekim profilini siler ve bağlı Identity
    /// hesabındaki <c>Veteriner</c> rolünü tutarlı biçimde kaldırır. Yalnızca <c>Admin</c> oturumuna açıktır.
    /// </summary>
    Task<IslemSonucu> VeterinerSilAsync(int id, CancellationToken iptal = default);

    /// <summary>
    /// Hekimin haftalık takvimine yeni bir müsaitlik aralığı ekler; aynı hekimde örtüşen veya
    /// ters girilen aralıkları alana özgü hatayla reddeder. Yalnızca <c>Admin</c> oturumuna açıktır.
    /// </summary>
    Task<IslemSonucu<VeterinerMusaitlik>> MusaitlikEkleAsync(
        int veterinerId,
        DayOfWeek gun,
        TimeOnly baslangicSaati,
        TimeOnly bitisSaati,
        CancellationToken iptal = default);

    /// <summary>
    /// Hekime ait belirtilen müsaitlik aralığını kaldırır. Yalnızca <c>Admin</c> oturumuna açıktır.
    /// </summary>
    Task<IslemSonucu> MusaitlikSilAsync(
        int veterinerId,
        int aralikId,
        CancellationToken iptal = default);
}
