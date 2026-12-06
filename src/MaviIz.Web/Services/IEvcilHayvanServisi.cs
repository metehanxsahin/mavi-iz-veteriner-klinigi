using MaviIz.Web.Data.Entities;

namespace MaviIz.Web.Services;

/// <summary>
/// Bir evcil hayvan kaydını, varsa geçmiş randevu ve aşı sayılarıyla birlikte
/// detay ve silme onayı ekranlarına aktaran veri taşıma nesnesi.
/// </summary>
/// <param name="Hayvan">Oturumdaki üyeye ait evcil hayvan varlığı.</param>
/// <param name="IliskiliRandevuSayisi">Bu hayvana bağlı randevu kaydı sayısı.</param>
/// <param name="IliskiliAsiSayisi">Bu hayvana bağlı aşı kaydı sayısı.</param>
public sealed record EvcilHayvanDetayBilgisi(
    EvcilHayvan Hayvan,
    int IliskiliRandevuSayisi,
    int IliskiliAsiSayisi)
{
    /// <summary>Hayvana bağlı randevu veya aşı geçmişi varsa <c>true</c> döner.</summary>
    public bool KlinikGecmisiVarMi => IliskiliRandevuSayisi > 0 || IliskiliAsiSayisi > 0;
}

/// <summary>
/// Üye rolündeki hayvan sahiplerinin kendi evcil hayvanlarını listeleme, görüntüleme,
/// ekleme, güncelleme ve silme iş kurallarını yöneten ortak servis sözleşmesi.
/// Hiçbir metot istemciden sahip kimliği (<c>SahipId</c>) parametresi almaz; sahiplik
/// daima sunucu tarafındaki oturum servisinden okunur.
/// </summary>
public interface IEvcilHayvanServisi
{
    /// <summary>Oturumdaki üyeye ait tüm evcil hayvanları Türkçe ad sırasıyla listeler.</summary>
    Task<IslemSonucu<IReadOnlyList<EvcilHayvan>>> UyeninHayvanlariniListeleAsync(CancellationToken iptal = default);

    /// <summary>
    /// Belirtilen hayvanı yalnızca oturumdaki üyeye aitse klinik geçmiş sayılarıyla döndürür;
    /// başkasının hayvanıysa varlığını sızdırmadan <see cref="IslemDurumu.Bulunamadi"/> döner.
    /// </summary>
    Task<IslemSonucu<EvcilHayvanDetayBilgisi>> UyeninHayvanDetayiniGetirAsync(
        int hayvanId,
        CancellationToken iptal = default);

    /// <summary>Oturumdaki üye adına tüm alanları doğrulayarak yeni bir evcil hayvan kaydı oluşturur.</summary>
    Task<IslemSonucu<EvcilHayvan>> HayvanOlusturAsync(
        string ad,
        string tur,
        string irk,
        DateOnly dogumTarihi,
        string kiloKgMetni,
        CancellationToken iptal = default);

    /// <summary>
    /// Oturumdaki üyeye ait mevcut evcil hayvanın bilgilerini günceller; sahip kimliği asla değiştirilmez.
    /// </summary>
    Task<IslemSonucu<EvcilHayvan>> HayvanGuncelleAsync(
        int hayvanId,
        string ad,
        string tur,
        string irk,
        DateOnly dogumTarihi,
        string kiloKgMetni,
        CancellationToken iptal = default);

    /// <summary>
    /// Bağımsız evcil hayvanı siler; randevu veya aşı geçmişi bulunan hayvanı koruyucu açıklamayla engeller.
    /// </summary>
    Task<IslemSonucu> HayvanSilAsync(int hayvanId, CancellationToken iptal = default);
}
