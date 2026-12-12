namespace MaviIz.Web.Services;

/// <summary>
/// Admin hizmet ciro raporunda veritabanı sorgusundan doğrudan döndürülen özet satırını temsil eder.
/// Kişisel hasta (evcil hayvan adı, sahip adı/e-postası) veya randevu ayrıntısı içermez.
/// </summary>
public sealed record HizmetCiroRaporSatiri
{
    /// <summary>Hizmet kaydının birincil anahtarı.</summary>
    public int HizmetId { get; init; }

    /// <summary>Hizmetin görünen adı.</summary>
    public string HizmetAdi { get; init; } = string.Empty;

    /// <summary>Seçilen tarih aralığında tamamlanan randevu sayısı.</summary>
    public int TamamlananAdet { get; init; }

    /// <summary>Randevu kayıtlarında saklanan geçerli ücretlerden hesaplanan toplam kuruş cirosu.</summary>
    public long CiroKurus { get; init; }
}

/// <summary>
/// Seçilen iki yerel klinik tarihi arasındaki tamamlanmış randevuları hizmet bazında gruplayarak
/// adet ve kuruş cirosu üreten ortak rapor servisi sözleşmesi.
/// </summary>
public interface IHizmetRaporServisi
{
    /// <summary>
    /// Verilen iki dahil <c>Europe/Istanbul</c> yerel tarihini UTC yarı açık aralığına çevirir ve
    /// <see cref="Data.Entities.RandevuDurumu.Tamamlandi"/> kayıtlarını SQLite tarafında
    /// <c>Where</c>, <c>GroupBy</c> ve <c>Select</c> adımlarıyla toplayan sorguyu döndürür.
    /// </summary>
    /// <param name="baslangicTarihi">Dahil başlangıç yerel klinik tarihi.</param>
    /// <param name="bitisTarihi">Dahil bitiş yerel klinik tarihi.</param>
    /// <returns>EF Core tarafından veritabanında çalıştırılmaya hazır sorgulanabilir sonuç kümesi.</returns>
    IQueryable<HizmetCiroRaporSatiri> HizmetCiroRaporSorgusuOlustur(
        DateOnly baslangicTarihi,
        DateOnly bitisTarihi);

    /// <summary>
    /// Yalnız Admin rolündeki oturum için tarih sırasını doğrulayarak hizmet ciro raporunu getirir.
    /// </summary>
    /// <param name="baslangicTarihi">Dahil başlangıç yerel klinik tarihi.</param>
    /// <param name="bitisTarihi">Dahil bitiş yerel klinik tarihi.</param>
    /// <param name="iptal">İptal belirteci.</param>
    /// <returns>
    /// Yetkisizse <see cref="IslemDurumu.Yetkisiz"/>, başlangıç bitişten sonraysa
    /// <see cref="IslemDurumu.GecersizGirdi"/>, geçerliyse ciroya göre sıralı rapor satırları.
    /// </returns>
    Task<IslemSonucu<IReadOnlyList<HizmetCiroRaporSatiri>>> HizmetCiroRaporuGetirAsync(
        DateOnly baslangicTarihi,
        DateOnly bitisTarihi,
        CancellationToken iptal = default);
}
