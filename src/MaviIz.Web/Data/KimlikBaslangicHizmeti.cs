namespace MaviIz.Web.Data;

/// <summary>
/// Uygulama HTTP isteklerini kabul etmeye başlamadan önce
/// <see cref="KimlikBaslangicVerisi.UygulaAsync"/> kurulumunu çalıştıran barındırılan hizmet.
/// </summary>
/// <remarks>
/// Tasarım zamanı EF Core araçları (<c>dotnet ef</c>) bu barındırılan hizmeti tetiklemez;
/// uygulama normal çalıştırıldığında veya test sunucusu ayağa kalktığında otomatik devreye girer.
/// </remarks>
public sealed class KimlikBaslangicHizmeti : IHostedService
{
    private readonly IServiceProvider _hizmetler;
    private readonly IHostEnvironment _ortam;
    private readonly IConfiguration _yapilandirma;

    /// <summary>
    /// Başlangıç kurulumu için gereken kök servis sağlayıcı, ortam ve yapılandırma bağımlılıklarını alır.
    /// </summary>
    /// <param name="hizmetler">Kök bağımlılık sağlayıcısı.</param>
    /// <param name="ortam">Etkin barındırma ortamı.</param>
    /// <param name="yapilandirma">Yapılandırma kaynağı.</param>
    public KimlikBaslangicHizmeti(
        IServiceProvider hizmetler,
        IHostEnvironment ortam,
        IConfiguration yapilandirma)
    {
        _hizmetler = hizmetler;
        _ortam = ortam;
        _yapilandirma = yapilandirma;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        return KimlikBaslangicVerisi.UygulaAsync(_hizmetler, _ortam, _yapilandirma, cancellationToken);
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
