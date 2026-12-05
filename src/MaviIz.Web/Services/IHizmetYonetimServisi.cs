using MaviIz.Web.Data.Entities;

namespace MaviIz.Web.Services;

/// <summary>
/// Bir hizmetin detay ekranında gösterilecek temel varlık ve ilişkisel kullanım sayılarını taşır.
/// </summary>
/// <param name="Hizmet">Hizmet varlığı.</param>
/// <param name="IliskiliRandevuSayisi">Bu hizmete bağlı geçmiş veya bekleyen toplam randevu sayısı.</param>
/// <param name="AtanmisVeterinerSayisi">Bu hizmeti verebilen atanmış veteriner sayısı.</param>
public sealed record HizmetDetayBilgisi(
    Hizmet Hizmet,
    int IliskiliRandevuSayisi,
    int AtanmisVeterinerSayisi);

/// <summary>
/// Klinikte sunulan hizmetlerin CRUD (listeleme, detay, ekleme, güncelleme, silme) işlemlerini
/// para birimi dönüşümü ve geçmiş kayıt korumasıyla yöneten servis sözleşmesi.
/// </summary>
public interface IHizmetYonetimServisi
{
    /// <summary>Tüm hizmetleri ad sırasına göre listeler.</summary>
    Task<IReadOnlyList<Hizmet>> TumHizmetleriListeleAsync(CancellationToken iptal = default);

    /// <summary>Seçilen hizmetin detayını ve randevu/hekim kullanım sayılarını döndürür.</summary>
    Task<HizmetDetayBilgisi?> HizmetDetayGetirAsync(int id, CancellationToken iptal = default);

    /// <summary>
    /// Yeni bir klinik hizmeti oluşturur; TL metnini kuruşa çevirir, pozitif süreyi doğrular.
    /// Yalnızca <c>Admin</c> rolündeki oturumlara açıktır.
    /// </summary>
    Task<IslemSonucu<Hizmet>> HizmetOlusturAsync(
        string ad,
        string? aciklama,
        int sureDakika,
        string ucretTlMetni,
        bool aktifMi,
        CancellationToken iptal = default);

    /// <summary>
    /// Mevcut hizmetin bilgilerini günceller; geçmiş randevulara kopyalanmış tutar ve süre korunur.
    /// Yalnızca <c>Admin</c> rolündeki oturumlara açıktır.
    /// </summary>
    Task<IslemSonucu<Hizmet>> HizmetGuncelleAsync(
        int id,
        string ad,
        string? aciklama,
        int sureDakika,
        string ucretTlMetni,
        bool aktifMi,
        CancellationToken iptal = default);

    /// <summary>
    /// Bağımsız bir hizmeti siler; geçmiş veya etkin randevuda kullanılan hizmeti anlaşılır
    /// Türkçe açıklamayla reddeder. Yalnızca <c>Admin</c> rolündeki oturumlara açıktır.
    /// </summary>
    Task<IslemSonucu> HizmetSilAsync(int id, CancellationToken iptal = default);
}
