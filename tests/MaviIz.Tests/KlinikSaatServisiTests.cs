using MaviIz.Web.Services;

namespace MaviIz.Tests;

/// <summary>
/// Windows ve diğer ortamlarda İstanbul saat diliminin çözümlemesini, yerel–UTC dönüşümlerini,
/// gece yarısı gün değişimi sınırını ve hatalı tür ret koşullarını doğrulayan birim testleri.
/// </summary>
public class KlinikSaatServisiTests
{
    /// <summary>
    /// Testlerde sistem saatinden bağımsız olarak sabit ve yinelenebilir bir UTC anı sunan sahte zaman sağlayıcı.
    /// </summary>
    private sealed class SabitZamanSaglayici : TimeProvider
    {
        private readonly DateTimeOffset _sabitUtcAn;

        public SabitZamanSaglayici(DateTimeOffset sabitUtcAn)
        {
            _sabitUtcAn = sabitUtcAn;
        }

        public override DateTimeOffset GetUtcNow() => _sabitUtcAn;
    }

    /// <summary>
    /// Windows üzerinde İstanbul saat diliminin çözümlendiğini, 2026-12-07 10:00 yerel saatinin
    /// 07:00:00Z UTC'ye çevrildiğini ve ters dönüşümün yeniden 10:00 verdiğini doğrular.
    /// </summary>
    [Fact]
    public void IstanbulSaati_YerelVeUtcDonusumleri_DogruCalisir()
    {
        // Düzenle (Arrange):
        // Türkiye sabit UTC+03:00 ofsetindedir; 10:00 randevusunun UTC karşılığının 07:00Z olması gerekir.
        var saatServisi = new KlinikSaatServisi();
        var yerelTarih = new DateOnly(2026, 12, 7);
        var yerelSaat = new TimeOnly(10, 0);

        // Çalıştır (Act):
        var utcAn = saatServisi.YereldenUtcYeCevir(yerelTarih, yerelSaat);
        var geriDonenYerel = saatServisi.UtcDenYereleCevir(utcAn);
        var ofsetliYerel = saatServisi.UtcDenYerelOffseteCevir(utcAn);

        // Doğrula (Assert):
        // Bu test, saat dilimi çözümlemesi bozulursa veya sunucu yerel saatine kayarsa hatayı hemen yakalar.
        Assert.Equal("Europe/Istanbul", saatServisi.SaatDilimiKimligi);
        Assert.Equal(DateTimeKind.Utc, utcAn.Kind);
        Assert.Equal(new DateTime(2026, 12, 7, 7, 0, 0, DateTimeKind.Utc), utcAn);
        Assert.Equal(new DateTime(2026, 12, 7, 10, 0, 0), geriDonenYerel);
        Assert.Equal(TimeSpan.FromHours(3), ofsetliYerel.Offset);
        Assert.Equal(10, ofsetliYerel.Hour);
    }

    /// <summary>
    /// UTC saati 21:30Z iken İstanbul saatinde yeni güne (00:30) geçildiğini ve
    /// <see cref="IKlinikSaatServisi.BugunKlinikTarihi"/> değerinin İstanbul gününü döndürdüğünü doğrular.
    /// </summary>
    [Fact]
    public void BugunKlinikTarihi_GeceYarisiSinirinda_IstanbulGununuVerir()
    {
        // Düzenle (Arrange):
        // 2026-12-06 21:30 UTC anı İstanbul'da 2026-12-07 00:30'dur. Yaklaşan aşı dozu ve günlük uygunluk
        // sorguları UTC tarihine baksaydı klinik 00:00–02:59 arasında bir önceki günde kalırdı.
        var sabitSaglayici = new SabitZamanSaglayici(new DateTimeOffset(2026, 12, 6, 21, 30, 0, TimeSpan.Zero));
        var saatServisi = new KlinikSaatServisi(sabitSaglayici);

        // Çalıştır (Act):
        var klinikBugunu = saatServisi.BugunKlinikTarihi;

        // Doğrula (Assert):
        Assert.Equal(new DateOnly(2026, 12, 7), klinikBugunu);
    }

    /// <summary>
    /// <see cref="KlinikSaatServisi.UtcDenYereleCevir"/> metoduna <see cref="DateTimeKind.Unspecified"/>
    /// verildiğinde sessiz 3 saatlik kayma yerine <see cref="ArgumentException"/> fırlatıldığını doğrular.
    /// </summary>
    [Fact]
    public void UtcDenYereleCevir_UtcOlmayanDegerde_ArgumentExceptionFirlatir()
    {
        // Düzenle (Arrange):
        // Kind=Unspecified verilmesi, örneğin EF dönüştürücüsünün unutulduğu bir senaryoyu simüle eder.
        var saatServisi = new KlinikSaatServisi();
        var belirsizZaman = new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Unspecified);

        // Çalıştır & Doğrula (Act & Assert):
        Assert.Throws<ArgumentException>(() => saatServisi.UtcDenYereleCevir(belirsizZaman));
        Assert.Throws<ArgumentException>(() => saatServisi.UtcDenYerelOffseteCevir(belirsizZaman));
    }
}
