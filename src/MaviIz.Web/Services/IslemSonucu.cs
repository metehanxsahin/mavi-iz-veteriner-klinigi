namespace MaviIz.Web.Services;

/// <summary>
/// İş katmanı servislerinin denetleyicilere, REST API uçlarına ve MCP araçlarına döndürdüğü
/// standart sonuç durumlarını tanımlar.
/// </summary>
public enum IslemDurumu
{
    /// <summary>İşlem tüm doğrulama ve yetki kurallarından geçerek başarıyla tamamlandı.</summary>
    Basarili = 0,

    /// <summary>Alan doğrulaması veya iş kuralı girdisi geçersiz olduğu için işlem reddedildi.</summary>
    GecersizGirdi = 1,

    /// <summary>Çağrıyı yapan oturum gerekli role veya sahiplik hakkına sahip olmadığı için işlem reddedildi.</summary>
    Yetkisiz = 2,

    /// <summary>Hedeflenen kayıt veritabanında bulunamadı.</summary>
    Bulunamadi = 3,

    /// <summary>Örtüşen zaman aralığı, yinelenen ad veya geçmiş kayda bağlı silme engeli gibi bir çakışma oluştu.</summary>
    Cakisma = 4
}

/// <summary>
/// Veri döndürmeyen iş katmanı işlemlerinin sonucunu ve varsa Türkçe hata iletisini taşır.
/// </summary>
/// <param name="Durum">İşlemin sonuç durumu.</param>
/// <param name="HataMesaji">Başarısız durumda kullanıcıya gösterilecek Türkçe açıklama.</param>
/// <param name="AlanAdi">Varsa hatanın bağlanacağı form veya DTO alanı adı.</param>
public sealed record IslemSonucu(IslemDurumu Durum, string? HataMesaji = null, string? AlanAdi = null)
{
    /// <summary>İşlemin başarıyla tamamlanıp tamamlanmadığını belirtir.</summary>
    public bool BasariliMi => Durum == IslemDurumu.Basarili;

    /// <summary>Başarılı bir işlem sonucu oluşturur.</summary>
    public static IslemSonucu Tamam() => new(IslemDurumu.Basarili);

    /// <summary>Geçersiz girdi hatası sonucu oluşturur.</summary>
    public static IslemSonucu Gecersiz(string hataMesaji, string? alanAdi = null) =>
        new(IslemDurumu.GecersizGirdi, hataMesaji, alanAdi);

    /// <summary>Rol veya sahiplik yetkisi yetersiz olduğunda kullanılan sonuç.</summary>
    public static IslemSonucu YetkisizIslem(string hataMesaji) =>
        new(IslemDurumu.Yetkisiz, hataMesaji);

    /// <summary>İstenen kayıt bulunamadığında kullanılan sonuç.</summary>
    public static IslemSonucu BulunamadiIslem(string hataMesaji) =>
        new(IslemDurumu.Bulunamadi, hataMesaji);

    /// <summary>İş kuralı çakışması veya ilişkisel koruma engeli durumunda kullanılan sonuç.</summary>
    public static IslemSonucu CakismaHatasi(string hataMesaji, string? alanAdi = null) =>
        new(IslemDurumu.Cakisma, hataMesaji, alanAdi);
}

/// <summary>
/// Başarılı durumda sonuç verisi döndüren iş katmanı işlemlerinin ortak dönüş zarfı.
/// </summary>
/// <typeparam name="T">Başarılı işlemde döndürülen değer türü.</typeparam>
/// <param name="Durum">İşlemin sonuç durumu.</param>
/// <param name="Veri">Başarılı işlemde üretilen veri.</param>
/// <param name="HataMesaji">Başarısız durumda kullanıcıya gösterilecek Türkçe açıklama.</param>
/// <param name="AlanAdi">Varsa hatanın bağlanacağı form veya DTO alanı adı.</param>
public sealed record IslemSonucu<T>(
    IslemDurumu Durum,
    T? Veri = default,
    string? HataMesaji = null,
    string? AlanAdi = null)
{
    /// <summary>İşlemin başarıyla tamamlanıp tamamlanmadığını belirtir.</summary>
    public bool BasariliMi => Durum == IslemDurumu.Basarili;

    /// <summary>Veri taşıyan başarılı bir işlem sonucu oluşturur.</summary>
    public static IslemSonucu<T> Tamam(T veri) => new(IslemDurumu.Basarili, veri);

    /// <summary>Geçersiz girdi hatası sonucu oluşturur.</summary>
    public static IslemSonucu<T> Gecersiz(string hataMesaji, string? alanAdi = null) =>
        new(IslemDurumu.GecersizGirdi, default, hataMesaji, alanAdi);

    /// <summary>Rol veya sahiplik yetkisi yetersiz olduğunda kullanılan sonuç.</summary>
    public static IslemSonucu<T> YetkisizIslem(string hataMesaji) =>
        new(IslemDurumu.Yetkisiz, default, hataMesaji);

    /// <summary>İstenen kayıt bulunamadığında kullanılan sonuç.</summary>
    public static IslemSonucu<T> BulunamadiIslem(string hataMesaji) =>
        new(IslemDurumu.Bulunamadi, default, hataMesaji);

    /// <summary>İş kuralı çakışması durumunda kullanılan sonuç.</summary>
    public static IslemSonucu<T> CakismaHatasi(string hataMesaji, string? alanAdi = null) =>
        new(IslemDurumu.Cakisma, default, hataMesaji, alanAdi);
}
