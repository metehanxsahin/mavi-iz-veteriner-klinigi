namespace MaviIz.Web.Services;

/// <summary>
/// Yeni aşı kaydı oluşturma isteği. Veteriner hekim oturumunda <c>VeterinerId</c>
/// otomatik olarak oturumdaki hekim profilinden atanır.
/// </summary>
public sealed record AsiKaydiOlusturmaIstegi(
    int EvcilHayvanId,
    string AsiAdi,
    DateOnly UygulamaTarihi,
    DateOnly? SonrakiDozTarihi,
    string? Notlar);

/// <summary>
/// Mevcut bir aşı kaydını güncelleme isteği.
/// </summary>
public sealed record AsiKaydiGuncellemeIstegi(
    int Id,
    string AsiAdi,
    DateOnly UygulamaTarihi,
    DateOnly? SonrakiDozTarihi,
    string? Notlar);

/// <summary>
/// Aşı kayıtlarının yönetim listesinde, detayında ve üyenin geçmiş/takvim ekranlarında
/// ortak kullanılan okuma modeli.
/// </summary>
public sealed record AsiKaydiSatiri(
    int Id,
    int EvcilHayvanId,
    string EvcilHayvanAdi,
    string SahipAdSoyad,
    int? VeterinerId,
    string? VeterinerAdSoyad,
    string AsiAdi,
    DateOnly UygulamaTarihi,
    DateOnly? SonrakiDozTarihi,
    string? Notlar);

/// <summary>
/// Hem MVC hayvan detay sayfasının hem de P15 MCP <c>asi_takvimi</c> aracının doğrudan
/// değişiklik gerektirmeden kullanacağı; geçmiş aşıları ve bugünden itibaren en yakın tarihe göre
/// sıralanmış yaklaşan dozları ayıran sonuç modeli.
/// </summary>
public sealed record HayvanAsiTakvimiSonucu(
    int EvcilHayvanId,
    string EvcilHayvanAdi,
    string Tur,
    string Irk,
    DateOnly KlinikBugunu,
    string SaatDilimi,
    IReadOnlyList<AsiKaydiSatiri> GecmisAsilar,
    IReadOnlyList<AsiKaydiSatiri> YaklasanDozlar);

/// <summary>
/// Aynı üyede aynı adlı birden fazla hayvan varsa veya yönetim formunda seçim kutusu doldurulacaksa
/// döndürülen evcil hayvan adayı.
/// </summary>
public sealed record HayvanSecenekAdayi(
    int Id,
    string Ad,
    string Tur,
    string Irk,
    string SahipAdSoyad);

/// <summary>
/// Üye oturumu için ada göre (ve varsa kimlikle) aşı takvimi araması sonucu;
/// aynı adlı birden fazla hayvan eşleşirse <see cref="Takvim"/> yerine <see cref="EslesenAdaylar"/> döner.
/// </summary>
public sealed record UyeAsiTakvimiAramaSonucu(
    HayvanAsiTakvimiSonucu? Takvim,
    IReadOnlyList<HayvanSecenekAdayi> EslesenAdaylar);

/// <summary>
/// Aşı kayıtları üzerinde liste, detay, oluşturma, düzenleme, silme (CRUD) işlemlerini
/// Admin ve hayvanla tamamlanmış randevusu olan yetkili veteriner hekim için yöneten;
/// ayrıca üyeler ve MCP araçları için aşı geçmişi ile yaklaşan doz takvimini sunan ortak servis.
/// </summary>
public interface IAsiKaydiServisi
{
    /// <summary>
    /// Admin tüm kayıtları, Veteriner hekim ise yalnız tamamlanmış randevusu bulunduğu hayvanların
    /// aşı kayıtlarını listeler.
    /// </summary>
    Task<IslemSonucu<IReadOnlyList<AsiKaydiSatiri>>> YonetimAsiKayitlariniListeleAsync(
        int? evcilHayvanId = null,
        CancellationToken iptal = default);

    /// <summary>
    /// Oturumdaki Admin veya Veterinerin aşı kaydı açabileceği uygun evcil hayvan adaylarını getirir.
    /// </summary>
    Task<IslemSonucu<IReadOnlyList<HayvanSecenekAdayi>>> YonetimIcinUygunHayvanlariListeleAsync(
        CancellationToken iptal = default);

    /// <summary>
    /// Yetkili Admin veya ilgili hayvanla tamamlanmış randevusu bulunan Veteriner için aşı kaydı detayını getirir.
    /// </summary>
    Task<IslemSonucu<AsiKaydiSatiri>> AsiKaydiDetayGetirAsync(
        int asiKaydiId,
        CancellationToken iptal = default);

    /// <summary>
    /// Yeni bir aşı kaydı oluşturur; uygulama tarihi gelecekte olamaz ve sonraki doz girildiyse
    /// uygulama tarihinden sonra olmalıdır.
    /// </summary>
    Task<IslemSonucu<AsiKaydiSatiri>> AsiKaydiOlusturAsync(
        AsiKaydiOlusturmaIstegi istek,
        CancellationToken iptal = default);

    /// <summary>
    /// Mevcut bir aşı kaydını günceller.
    /// </summary>
    Task<IslemSonucu<AsiKaydiSatiri>> AsiKaydiGuncelleAsync(
        AsiKaydiGuncellemeIstegi istek,
        CancellationToken iptal = default);

    /// <summary>
    /// Belirtilen aşı kaydını siler.
    /// </summary>
    Task<IslemSonucu> AsiKaydiSilAsync(
        int asiKaydiId,
        CancellationToken iptal = default);

    /// <summary>
    /// Oturumdaki üyenin sahip olduğu tek bir evcil hayvan için geçmiş aşıları ve bugünden
    /// itibaren yaklaşan doz takvimini döndürür.
    /// </summary>
    Task<IslemSonucu<HayvanAsiTakvimiSonucu>> UyeninHayvanAsiTakviminiGetirAsync(
        int evcilHayvanId,
        CancellationToken iptal = default);

    /// <summary>
    /// Oturumdaki üyenin hayvanını ada ve isteğe bağlı kimliğe göre bularak aşı takvimini döndürür;
    /// aynı üyede aynı adlı birden fazla hayvan varsa yalnız o üyenin adaylarını listeler.
    /// </summary>
    Task<IslemSonucu<UyeAsiTakvimiAramaSonucu>> UyeninHayvanAsiTakviminiAdaGoreGetirAsync(
        string? hayvanAdi,
        int? hayvanId = null,
        CancellationToken iptal = default);
}
