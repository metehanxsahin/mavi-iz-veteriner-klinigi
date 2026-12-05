using MaviIz.Web.Services;

namespace MaviIz.Tests;

/// <summary>
/// Tek noktadaki TL–kuruş dönüştürücünün (<see cref="ParaBirimiDonusturucu"/>) geçerli Türkçe/İngilizce
/// ondalık biçimleri tam sayı kuruşa çevirdiğini, sıfır TL’yi kabul ettiğini ve negatif/hatalı
/// girişleri reddettiğini doğrulayan birim testleri.
/// </summary>
public class ParaBirimiDonusturucuTests
{
    /// <summary>
    /// Genel Muayene (600 TL), Aşı Uygulaması (350 TL), virgüllü/noktalı ondalık (350,50 / 350.50)
    /// ve sıfır TL sınır değerlerinin doğru tam sayı kuruş karşılığına çevrildiğini doğrular.
    /// </summary>
    [Theory]
    [InlineData("600", 60_000)]
    [InlineData("350", 35_000)]
    [InlineData("0", 0)]
    [InlineData("350,50", 35_050)]
    [InlineData("350.50", 35_050)]
    [InlineData("125,5", 12_550)]
    public void GecerliTlMetinleri_TamSayiKurusaDogruCevrilir(string tlMetni, long beklenenKurus)
    {
        // Düzenle & Çalıştır (Arrange & Act):
        var basarili = ParaBirimiDonusturucu.TryTlMetnindenKurusaCevir(tlMetni, out var kurus, out var hata);

        // Doğrula (Assert):
        Assert.True(basarili, hata);
        Assert.Null(hata);
        Assert.Equal(beklenenKurus, kurus);
    }

    /// <summary>
    /// Negatif tutar, harf içeren metin, boş değer ve iki ondalıktan fazla basamak taşıyan
    /// girdilerin reddedildiğini doğrular.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("-50")]
    [InlineData("10,125")]
    [InlineData("alti yuz")]
    public void GecersizTlMetinleri_HataMesajiIleReddedilir(string tlMetni)
    {
        // Düzenle & Çalıştır (Arrange & Act):
        var basarili = ParaBirimiDonusturucu.TryTlMetnindenKurusaCevir(tlMetni, out _, out var hata);

        // Doğrula (Assert):
        Assert.False(basarili);
        Assert.False(string.IsNullOrWhiteSpace(hata));
    }

    /// <summary>
    /// Veritabanından okunan kuruş tutarının arayüzde Türkçe biçimde gösterildiğini ve
    /// düzenleme formuna doğru değerle taşındığını doğrular.
    /// </summary>
    [Fact]
    public void KurustanTlCevrimleri_TurkceGorunumVeFormDegeriniUretir()
    {
        Assert.Equal("600,00 TL", ParaBirimiDonusturucu.KurustanTlMetnine(60_000));
        Assert.Equal("350,50 TL", ParaBirimiDonusturucu.KurustanTlMetnine(35_050));
        Assert.Equal("600", ParaBirimiDonusturucu.KurustanFormDegerine(60_000));
        Assert.Equal("350,5", ParaBirimiDonusturucu.KurustanFormDegerine(35_050));
        Assert.Throws<ArgumentOutOfRangeException>(() => ParaBirimiDonusturucu.TlDenKurusaCevir(-1m));
    }
}
