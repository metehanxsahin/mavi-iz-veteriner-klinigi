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
}

/// <summary>
/// Ana sayfadaki hizmet tanıtım kartlarında yer alan tek bir hizmetin özet bilgisini temsil eder.
/// </summary>
/// <param name="Ad">Hizmetin Türkçe adı (ör. Genel Muayene).</param>
/// <param name="TahminiSureDakika">Hizmetin planlanan süresi (dakika).</param>
/// <param name="Aciklama">Hizmetin kapsamını özetleyen kısa açıklama.</param>
public sealed record HizmetTanitimOgesi(string Ad, int TahminiSureDakika, string Aciklama);
