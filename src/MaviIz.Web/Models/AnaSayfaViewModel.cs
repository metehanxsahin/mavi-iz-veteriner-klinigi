namespace MaviIz.Web.Models;

/// <summary>
/// Ana sayfada gösterilen klinik kimliği, çalışma düzeni özeti ve öne çıkan hizmet başlıklarını
/// <see cref="Controllers.HomeController.Index"/> aksiyonundan Razor görünümüne taşıyan görünüm modeli.
/// </summary>
public sealed class AnaSayfaViewModel
{
    /// <summary>Kliniğin arayüzde ve tarayıcı başlığında görünen resmî adı.</summary>
    public required string KlinikAdi { get; init; }

    /// <summary>Uygulamanın çözdüğü temel problemi özetleyen alt başlık.</summary>
    public required string SistemBasligi { get; init; }

    /// <summary>Ziyaretçiye kliniğin randevu ve hasta takip yaklaşımını anlatan tanıtım metni.</summary>
    public required string KisaAciklama { get; init; }

    /// <summary>Kliniğin yerel çalışma saatlerini özetleyen bilgi satırı.</summary>
    public required string CalismaSaatleriOzeti { get; init; }

    /// <summary>Ana sayfada tanıtım amacıyla listelenen temel klinik hizmetleri.</summary>
    public required IReadOnlyList<HizmetTanitimOgesi> OneCikanHizmetler { get; init; }

    /// <summary>İsteği yapan kullanıcının kimliği doğrulanmış bir oturuma sahip olup olmadığını belirtir.</summary>
    public bool OturumAcikMi { get; init; }

    /// <summary>Oturum açıkken ana ekranda karşılanan kullanıcının görünen adı veya e-postası.</summary>
    public string? KullaniciAdi { get; init; }

    /// <summary>Oturumdaki kullanıcının birincil rol etiketi (Admin, Veteriner veya Üye).</summary>
    public string? AktifRolEtiketi { get; init; }

    /// <summary>Giriş yapmış rolün en sık kullandığı işlemlere doğrudan ulaşmasını sağlayan hızlı erişim kartları.</summary>
    public IReadOnlyList<HizliIslemOgesi> HizliIslemler { get; init; } = [];
}

/// <summary>
/// Ana sayfadaki hizmet tanıtım kartlarında yer alan tek bir hizmetin özet bilgisini temsil eder.
/// </summary>
/// <param name="Ad">Hizmetin Türkçe adı (ör. Genel Muayene).</param>
/// <param name="TahminiSureDakika">Hizmetin planlanan süresi (dakika).</param>
/// <param name="Aciklama">Hizmetin kapsamını özetleyen kısa açıklama.</param>
public sealed record HizmetTanitimOgesi(string Ad, int TahminiSureDakika, string Aciklama);

/// <summary>
/// Admin, Veteriner veya Üye girişinden sonra ana ekranda gösterilen tek bir hızlı erişim kartını tanımlar.
/// </summary>
/// <param name="Baslik">Kart başlığı.</param>
/// <param name="Aciklama">İşlemin amacını özetleyen kısa Türkçe açıklama.</param>
/// <param name="Controller">Hedef MVC denetleyici adı.</param>
/// <param name="Action">Hedef aksiyon adı.</param>
/// <param name="DugmeMetni">Kart üzerindeki eylem düğmesi metni.</param>
/// <param name="BirincilMi">Rolün birincil önerilen işlemi için vurgulu düğme stili uygular.</param>
/// <param name="DurumParametresi">Varsa liste filtreleme için rota <c>durum</c> sorgu parametresi.</param>
public sealed record HizliIslemOgesi(
    string Baslik,
    string Aciklama,
    string Controller,
    string Action,
    string DugmeMetni,
    bool BirincilMi = false,
    string? DurumParametresi = null);
