namespace MaviIz.Web.Data.Entities;

/// <summary>
/// Bir evcil hayvan için seçilen hizmet ve veteriner hekimle belirli bir zaman aralığında oluşturulan
/// randevu kaydını temsil eder.
/// </summary>
/// <remarks>
/// Her randevu bir <see cref="EvcilHayvan"/>, bir <see cref="Hizmet"/> ve bir <see cref="Veteriner"/> ile
/// bire-çok (1:N) ilişkilidir; tamamlandığında ise en fazla bir <see cref="MuayeneNotu"/> ile bire-bir (1:0..1) bağlanır.
/// Tüm tarih ve saat alanları saat dilimi belirsizliğini önlemek için veritabanında UTC olarak saklanır.
/// </remarks>
public class Randevu
{
    /// <summary>Randevunun benzersiz birincil anahtarı.</summary>
    public int Id { get; set; }

    /// <summary>Randevunun alındığı evcil hayvanın yabancı anahtarı.</summary>
    public int EvcilHayvanId { get; set; }

    /// <summary>Randevunun alındığı evcil hayvan.</summary>
    public EvcilHayvan EvcilHayvan { get; set; } = null!;

    /// <summary>Randevuda uygulanacak hizmetin yabancı anahtarı.</summary>
    public int HizmetId { get; set; }

    /// <summary>Randevuda seçilen güncel hizmet tanımı.</summary>
    public Hizmet Hizmet { get; set; } = null!;

    /// <summary>Randevuyu gerçekleştirecek veteriner hekimin yabancı anahtarı.</summary>
    public int VeterinerId { get; set; }

    /// <summary>Randevuya atanan veteriner hekim.</summary>
    public Veteriner Veteriner { get; set; } = null!;

    /// <summary>Randevunun UTC cinsinden başlangıç tarih ve saati.</summary>
    public DateTime BaslangicUtc { get; set; }

    /// <summary>Randevunun UTC cinsinden bitiş tarih ve saati (<see cref="BaslangicUtc"/> + <see cref="GecerliSureDakika"/>).</summary>
    public DateTime BitisUtc { get; set; }

    /// <summary>Randevunun güncel yaşam döngüsü durumu (varsayılan <see cref="RandevuDurumu.Bekliyor"/>).</summary>
    public RandevuDurumu Durum { get; set; } = RandevuDurumu.Bekliyor;

    // Hizmet tablosundaki süre ve ücret güncel tarife listesidir; randevu oluşturulduğu anda
    // o an geçerli süre ve ücret bu iki alana kopyalanarak sabitlenir (anlık fiyat/süre anlık görüntüsü).
    // Örnek: Çakıl için bugün 30 dakika ve 600 TL (60.000 kuruş) üzerinden alınan Genel Muayene
    // randevusundan sonra yarın Genel Muayene ücreti 750 TL (75.000 kuruş) ve süresi 40 dakika
    // yapılsa bile geçmiş randevunun bitiş saati ve ciro raporu eski 30 dk / 60.000 kuruş değerini korur.

    /// <summary>Randevu oluşturulduğu anda hizmetten kopyalanan geçerli süre (dakika).</summary>
    public int GecerliSureDakika { get; set; }

    /// <summary>Randevu oluşturulduğu anda hizmetten kopyalanan tam sayı kuruş cinsinden geçerli ücret.</summary>
    public long GecerliUcretKurus { get; set; }

    /// <summary>Randevu kaydının oluşturulduğu UTC zaman damgası.</summary>
    public DateTime OlusturmaTarihiUtc { get; set; }

    /// <summary>Tamamlanan randevu için hekimin girdiği muayene notu (1:0..1).</summary>
    public MuayeneNotu? MuayeneNotu { get; set; }
}
