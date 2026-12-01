using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MaviIz.Tests;

/// <summary>
/// Ana sayfa ve varsayılan MVC rotasının gerçek HTTP istek hattı üzerinden çalıştığını doğrulayan bütünleştirme testleri.
/// </summary>
public class AnaSayfaTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _uygulamaFabrikasi;

    /// <summary>
    /// Bellek içi test sunucusunu paylaşan <see cref="WebApplicationFactory{TEntryPoint}"/> örneğini alır.
    /// </summary>
    /// <param name="uygulamaFabrikasi">Test sınıfı boyunca paylaşılan web uygulaması fabrikası.</param>
    public AnaSayfaTests(WebApplicationFactory<Program> uygulamaFabrikasi)
    {
        _uygulamaFabrikasi = uygulamaFabrikasi;
    }

    /// <summary>
    /// Ziyaretçi kök adresi (<c>/</c>) istediğinde uygulamanın HTTP 200 döndürdüğünü ve
    /// ortak düzen ile ana sayfa görünümü üzerinden klinik adını gösterdiğini doğrular.
    /// </summary>
    [Fact]
    public async Task Ziyaretci_AnaSayfayiIstediginde_Http200VeKlinikAdiniGorur()
    {
        // Düzenle (Arrange):
        // Doğrudan HomeController.Index() metodunu çağırmak yerine gerçek HTTP istemcisi kullanılır;
        // böylece Program.cs içindeki rota şablonu, Razor görünümü veya _Layout.cshtml bozulursa test hatayı yakalar.
        using var istemci = _uygulamaFabrikasi.CreateClient();

        // Çalıştır (Act):
        using var yanit = await istemci.GetAsync("/");
        var htmlGovde = await yanit.Content.ReadAsStringAsync();

        // Doğrula (Assert):
        // Kök adres HTTP 200 dönmeli ve Türkçe karakter kaçışına takılmadan klinik adını içermelidir.
        Assert.Equal(HttpStatusCode.OK, yanit.StatusCode);
        Assert.Equal("text/html", yanit.Content.Headers.ContentType?.MediaType);
        Assert.Contains("Mavi İz Veteriner Kliniği", htmlGovde);
    }

    /// <summary>
    /// Varsayılan MVC rotasında karşılığı bulunmayan bir adres istendiğinde HTTP 404 döndüğünü doğrular.
    /// </summary>
    [Fact]
    public async Task Ziyaretci_TanimsizRotayiIstediginde_Http404Alir()
    {
        // Düzenle (Arrange):
        // Rota sınır koşulunu sınamak için hiçbir denetleyiciyle eşleşmeyen yapay bir yol seçilir.
        using var istemci = _uygulamaFabrikasi.CreateClient();

        // Çalıştır (Act):
        using var yanit = await istemci.GetAsync("/TanimsizBolum/OlmayanSayfa");

        // Doğrula (Assert):
        Assert.Equal(HttpStatusCode.NotFound, yanit.StatusCode);
    }
}
