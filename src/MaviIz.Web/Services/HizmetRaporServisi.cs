using Microsoft.EntityFrameworkCore;
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Security;

namespace MaviIz.Web.Services;

/// <summary>
/// Admin paneli ve REST API için tamamlanmış randevular üzerinden hizmet bazlı adet ve ciro
/// raporunu EF Core LINQ sorgusuyla doğrudan SQLite veritabanında hesaplayan ortak iş servisi.
/// </summary>
public sealed class HizmetRaporServisi : IHizmetRaporServisi
{
    private readonly ApplicationDbContext _baglam;
    private readonly IOturumKullaniciServisi _oturumServisi;
    private readonly IKlinikSaatServisi _saatServisi;

    /// <summary>
    /// Veritabanı bağlamını, oturum yetki servisini ve klinik saat dönüştürücüsünü alır.
    /// </summary>
    public HizmetRaporServisi(
        ApplicationDbContext baglam,
        IOturumKullaniciServisi oturumServisi,
        IKlinikSaatServisi saatServisi)
    {
        _baglam = baglam;
        _oturumServisi = oturumServisi;
        _saatServisi = saatServisi;
    }

    /// <inheritdoc />
    public IQueryable<HizmetCiroRaporSatiri> HizmetCiroRaporSorgusuOlustur(
        DateOnly baslangicTarihi,
        DateOnly bitisTarihi)
    {
        // İki dahil yerel günün UTC sınırlarına çevrilmesi (Europe/Istanbul, UTC+03:00):
        // Hem başlangıç hem bitiş günü klinik yerel takviminde tam gün olarak dahil sayılır.
        // Başlangıç günü 00:00:00 anı UTC'ye çevrilerek kapsayıcı alt sınır (>= baslangicUtc) kurulur;
        // örneğin 2026-12-01 00:00 İstanbul saati veritabanında 2026-11-30 21:00 UTC olarak karşılaştırılır.
        // Bitiş günü için 23:59:59 yazmak kesirli saniyeleri veya gece sonu geçişlerini kaçırabileceği için
        // bunun yerine bitisTarihi.AddDays(1) gününün 00:00:00 başlangıcı UTC'ye çevrilir ve hariç üst
        // sınır (< ustSinirUtc) olarak kullanılır. Böylece bitiş gününün 23:59:59.9999999 dahil tamamı
        // eksiksiz kapsanırken ertesi günün tam 00:00 anında başlayan randevusu kesin biçimde dışlanır.
        var baslangicUtc = _saatServisi.YereldenUtcYeCevir(baslangicTarihi, TimeOnly.MinValue);
        var ustSinirUtc = _saatServisi.YereldenUtcYeCevir(bitisTarihi.AddDays(1), TimeOnly.MinValue);

        // Aşağıdaki EF Core LINQ zinciri tamamen veritabanında çalıştırılmak üzere tasarlanmıştır;
        // belleğe ham randevu satırları çekilip istemci tarafında gruplama yapılmaz.
        return _baglam.Randevular
            .AsNoTracking()
            // 1. Where adımı (SQL WHERE):
            // Yalnızca durumu Tamamlandi olan ve UTC başlangıç zamanı [baslangicUtc, ustSinirUtc) yarı açık
            // aralığına düşen randevular süzülür. Bekliyor, Onaylandi ve Reddedildi kayıtları henüz ciro
            // gerçekleşmediği için bu aşamada elenir ve takip eden gruplamaya hiç girmez.
            .Where(r => r.Durum == RandevuDurumu.Tamamlandi
                && r.BaslangicUtc >= baslangicUtc
                && r.BaslangicUtc < ustSinirUtc)
            // 2. GroupBy adımı (SQL GROUP BY):
            // Süzülen tamamlanmış randevular SQLite veritabanında HizmetId ve hizmet adı (r.Hizmet.Ad)
            // anahtarına göre kümelenir; böylece tekil hasta/sahip satırları özet kümeye indirgenir.
            .GroupBy(r => new
            {
                r.HizmetId,
                HizmetAdi = r.Hizmet.Ad
            })
            // 3. Select adımı (SQL SELECT + COUNT + SUM):
            // Her hizmet grubu için yalnız hizmet kimliği, hizmet adı, tamamlanan randevu sayısı (SQL COUNT)
            // ve randevu kaydında saklanan sabitlenmiş GecerliUcretKurus toplamı (SQL SUM) projekte edilir.
            // Hizmet tarifesi sonradan değişse bile ciro geçmişteki randevularda kilitli ücretlerden toplanır
            // ve çıktıda kişisel hasta ya da hayvan sahibi verisi yer almaz.
            .Select(g => new HizmetCiroRaporSatiri
            {
                HizmetId = g.Key.HizmetId,
                HizmetAdi = g.Key.HizmetAdi,
                TamamlananAdet = g.Count(),
                CiroKurus = g.Sum(r => r.GecerliUcretKurus)
            })
            .OrderByDescending(x => x.CiroKurus)
            .ThenBy(x => x.HizmetAdi);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<IReadOnlyList<HizmetCiroRaporSatiri>>> HizmetCiroRaporuGetirAsync(
        DateOnly baslangicTarihi,
        DateOnly bitisTarihi,
        CancellationToken iptal = default)
    {
        if (!_oturumServisi.OturumAcikMi || !_oturumServisi.RolundeMi(Roller.Admin))
        {
            return IslemSonucu<IReadOnlyList<HizmetCiroRaporSatiri>>.YetkisizIslem(
                "Hizmet ciro raporlarını yalnızca Admin rolündeki yöneticiler görüntüleyebilir.");
        }

        if (baslangicTarihi > bitisTarihi)
        {
            return IslemSonucu<IReadOnlyList<HizmetCiroRaporSatiri>>.Gecersiz(
                "Başlangıç tarihi bitiş tarihinden sonra olamaz.",
                "baslangic");
        }

        var satirlar = await HizmetCiroRaporSorgusuOlustur(baslangicTarihi, bitisTarihi)
            .ToListAsync(iptal);

        return IslemSonucu<IReadOnlyList<HizmetCiroRaporSatiri>>.Tamam(satirlar);
    }
}
