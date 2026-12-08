using System.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Security;

namespace MaviIz.Web.Services;

/// <summary>
/// Randevu oluşturma, üyeye göre okuma, bekleyen randevuyu güncelleme ve silme işlemlerini;
/// hayvan sahipliği denetimi, anlık hizmet süresi/ücret kopyalaması ve SQLite yazma kilidiyle
/// (<c>BEGIN IMMEDIATE</c>) tek ortak iş servisinde yönetir.
/// </summary>
public sealed class RandevuServisi : IRandevuServisi
{
    private readonly ApplicationDbContext _baglam;
    private readonly IOturumKullaniciServisi _oturumServisi;
    private readonly IKlinikSaatServisi _saatServisi;
    private readonly IRandevuUygunlukServisi _uygunlukServisi;

    /// <summary>
    /// Veritabanı bağlamını, oturum servisini, İstanbul saat servisini ve uygunluk servisini alır.
    /// </summary>
    public RandevuServisi(
        ApplicationDbContext baglam,
        IOturumKullaniciServisi oturumServisi,
        IKlinikSaatServisi saatServisi,
        IRandevuUygunlukServisi uygunlukServisi)
    {
        _baglam = baglam;
        _oturumServisi = oturumServisi;
        _saatServisi = saatServisi;
        _uygunlukServisi = uygunlukServisi;
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<IReadOnlyList<RandevuOzetBilgisi>>> UyeninRandevulariniListeleAsync(
        CancellationToken iptal = default)
    {
        if (!UyeYetkisiVarMi())
        {
            return IslemSonucu<IReadOnlyList<RandevuOzetBilgisi>>.YetkisizIslem(
                "Randevuları görüntülemek için Üye rolüyle oturum açmanız gerekir.");
        }

        var sahipId = _oturumServisi.ZorunluKullaniciIdGetir();

        var hamKayitlar = await _baglam.Randevular
            .AsNoTracking()
            .Where(r => r.EvcilHayvan.SahipId == sahipId)
            .OrderByDescending(r => r.BaslangicUtc)
            .ThenByDescending(r => r.Id)
            .Select(r => new
            {
                r.Id,
                r.EvcilHayvanId,
                EvcilHayvanAdi = r.EvcilHayvan.Ad,
                r.HizmetId,
                HizmetAdi = r.Hizmet.Ad,
                r.VeterinerId,
                VeterinerAdSoyad = r.Veteriner.AdSoyad,
                VeterinerUnvan = r.Veteriner.Unvan,
                r.BaslangicUtc,
                r.BitisUtc,
                r.GecerliSureDakika,
                r.GecerliUcretKurus,
                r.Durum,
                r.OlusturmaTarihiUtc,
                MuayeneNotuVarMi = r.MuayeneNotu != null
            })
            .ToListAsync(iptal);

        var ozetler = hamKayitlar
            .Select(r =>
            {
                var yerelBaslangic = _saatServisi.UtcDenYereleCevir(r.BaslangicUtc);
                var yerelBitis = _saatServisi.UtcDenYereleCevir(r.BitisUtc);

                return new RandevuOzetBilgisi(
                    r.Id,
                    r.EvcilHayvanId,
                    r.EvcilHayvanAdi,
                    r.HizmetId,
                    r.HizmetAdi,
                    r.VeterinerId,
                    r.VeterinerAdSoyad,
                    r.VeterinerUnvan,
                    DateOnly.FromDateTime(yerelBaslangic),
                    TimeOnly.FromDateTime(yerelBaslangic),
                    TimeOnly.FromDateTime(yerelBitis),
                    r.BaslangicUtc,
                    r.BitisUtc,
                    r.GecerliSureDakika,
                    r.GecerliUcretKurus,
                    r.Durum,
                    r.OlusturmaTarihiUtc,
                    r.MuayeneNotuVarMi);
            })
            .ToList();

        return IslemSonucu<IReadOnlyList<RandevuOzetBilgisi>>.Tamam(ozetler);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<RandevuDetayBilgisi>> UyeninRandevuDetayiniGetirAsync(
        int randevuId,
        CancellationToken iptal = default)
    {
        if (!UyeYetkisiVarMi())
        {
            return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                "Randevu ayrıntısını görüntülemek için Üye rolüyle oturum açmanız gerekir.");
        }

        var sahipId = _oturumServisi.ZorunluKullaniciIdGetir();
        var detay = await UyeRandevuDetayiniYukleAsync(randevuId, sahipId, iptal);

        return detay is null
            ? IslemSonucu<RandevuDetayBilgisi>.BulunamadiIslem("İstenen randevu kaydı bulunamadı.")
            : IslemSonucu<RandevuDetayBilgisi>.Tamam(detay);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<RandevuDetayBilgisi>> RandevuOlusturAsync(
        RandevuOlusturmaIstegi istek,
        CancellationToken iptal = default)
    {
        if (!UyeYetkisiVarMi())
        {
            return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                "Randevu oluşturmak için Üye rolüyle oturum açmanız gerekir.");
        }

        var sahipId = _oturumServisi.ZorunluKullaniciIdGetir();

        return await YazmaKilitliIslemCalistirAsync(async ct =>
        {
            // Önce seçilen hayvanın gerçekten oturumdaki üyeye ait olduğunu doğrularız.
            var sahipOlunanHayvanMi = await _baglam.EvcilHayvanlar
                .AsNoTracking()
                .AnyAsync(h => h.Id == istek.EvcilHayvanId && h.SahipId == sahipId, ct);

            if (!sahipOlunanHayvanMi)
            {
                return IslemSonucu<RandevuDetayBilgisi>.BulunamadiIslem(
                    "Seçilen evcil hayvan hesabınızda bulunamadı.");
            }

            // Yazma kilidi tutulurken P08 uygunluk servisiyle aynı sınırlar yeniden denetlenir;
            // hizmetin varlığı, hekim-hizmet eşleşmesi, çalışma saati kesişimi, geçmiş saat ve doluluk kontrol edilir.
            var uygunlukSonucu = await _uygunlukServisi.RandevuZamaniUygunMuAsync(
                istek.HizmetId,
                istek.VeterinerId,
                istek.KlinikYerelTarihi,
                istek.BaslangicSaati,
                haricTutulacakRandevuId: null,
                ct);

            if (!uygunlukSonucu.BasariliMi)
            {
                return new IslemSonucu<RandevuDetayBilgisi>(
                    uygunlukSonucu.Durum,
                    default,
                    uygunlukSonucu.HataMesaji,
                    uygunlukSonucu.AlanAdi);
            }

            var zaman = uygunlukSonucu.Veri!;

            // BEKLEYEN RANDEVU NEDEN SAATİ TUTAR?
            // Yeni oluşturulan randevu henüz Admin/Veteriner tarafından onaylanmamış "Bekliyor" durumunda başlar.
            // Bekleyen kayıt saati tutmasaydı, hekim onaylayana kadar başka bir üye aynı boşluğa ikinci bir randevu
            // yazabilirdi. Bu nedenle "Bekliyor" durumundaki randevu reddedilene veya silinene dek zaman aralığını rezerve eder.
            var yeniRandevu = new Randevu
            {
                EvcilHayvanId = istek.EvcilHayvanId,
                HizmetId = zaman.HizmetId,
                VeterinerId = zaman.VeterinerId,
                BaslangicUtc = zaman.BaslangicUtc,
                BitisUtc = zaman.BitisUtc,
                Durum = RandevuDurumu.Bekliyor,
                // Süre, bitiş ve ücret her zaman sunucudaki güncel hizmetten anlık kopyalanır;
                // hizmet fiyatı sonradan değişse bile bu randevunun ücreti sabit kalır.
                GecerliSureDakika = zaman.GecerliSureDakika,
                GecerliUcretKurus = zaman.GecerliUcretKurus,
                OlusturmaTarihiUtc = _saatServisi.SimdiUtc
            };

            _baglam.Randevular.Add(yeniRandevu);
            await _baglam.SaveChangesAsync(ct);

            var detay = await UyeRandevuDetayiniYukleAsync(yeniRandevu.Id, sahipId, ct);
            return detay is null
                ? IslemSonucu<RandevuDetayBilgisi>.BulunamadiIslem("Oluşturulan randevu kaydı okunamadı.")
                : IslemSonucu<RandevuDetayBilgisi>.Tamam(detay);
        }, iptal);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<RandevuDetayBilgisi>> BekleyenRandevuyuGuncelleAsync(
        RandevuGuncellemeIstegi istek,
        CancellationToken iptal = default)
    {
        if (!UyeYetkisiVarMi())
        {
            return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                "Randevu güncellemek için Üye rolüyle oturum açmanız gerekir.");
        }

        var sahipId = _oturumServisi.ZorunluKullaniciIdGetir();

        return await YazmaKilitliIslemCalistirAsync(async ct =>
        {
            var randevu = await _baglam.Randevular
                .Include(r => r.EvcilHayvan)
                .FirstOrDefaultAsync(r => r.Id == istek.RandevuId && r.EvcilHayvan.SahipId == sahipId, ct);

            if (randevu is null)
            {
                return IslemSonucu<RandevuDetayBilgisi>.BulunamadiIslem(
                    "Güncellenecek randevu kaydı bulunamadı.");
            }

            if (randevu.Durum != RandevuDurumu.Bekliyor)
            {
                return IslemSonucu<RandevuDetayBilgisi>.Gecersiz(
                    "Yalnızca Bekliyor durumundaki randevular düzenlenebilir.");
            }

            var hedefHayvanSahibinMi = await _baglam.EvcilHayvanlar
                .AsNoTracking()
                .AnyAsync(h => h.Id == istek.EvcilHayvanId && h.SahipId == sahipId, ct);

            if (!hedefHayvanSahibinMi)
            {
                return IslemSonucu<RandevuDetayBilgisi>.BulunamadiIslem(
                    "Seçilen evcil hayvan hesabınızda bulunamadı.");
            }

            // GÜNCELLEMEDE KAYDIN KENDİSİ NEDEN ÇAKIŞMA SORGUSUNDAN ÇIKARILIR?
            // Bekleyen bir randevu kendi tuttuğu zaman aralığında (ör. yalnız hayvan veya hizmeti güncelleyerek
            // 10.00'da) ya da eski aralığıyla örtüşen yeni bir saate (ör. 10.00–10.30'dan 10.15–10.45'e)
            // taşınmak istenebilir. haricTutulacakRandevuId verilmeseydi randevu veritabanında kendi satırıyla
            // çakışmış sayılır ve geçerli düzenleme engellenirdi.
            var uygunlukSonucu = await _uygunlukServisi.RandevuZamaniUygunMuAsync(
                istek.HizmetId,
                istek.VeterinerId,
                istek.KlinikYerelTarihi,
                istek.BaslangicSaati,
                haricTutulacakRandevuId: randevu.Id,
                ct);

            if (!uygunlukSonucu.BasariliMi)
            {
                return new IslemSonucu<RandevuDetayBilgisi>(
                    uygunlukSonucu.Durum,
                    default,
                    uygunlukSonucu.HataMesaji,
                    uygunlukSonucu.AlanAdi);
            }

            var zaman = uygunlukSonucu.Veri!;
            randevu.EvcilHayvanId = istek.EvcilHayvanId;
            randevu.HizmetId = zaman.HizmetId;
            randevu.VeterinerId = zaman.VeterinerId;
            randevu.BaslangicUtc = zaman.BaslangicUtc;
            randevu.BitisUtc = zaman.BitisUtc;
            randevu.GecerliSureDakika = zaman.GecerliSureDakika;
            randevu.GecerliUcretKurus = zaman.GecerliUcretKurus;

            await _baglam.SaveChangesAsync(ct);

            var detay = await UyeRandevuDetayiniYukleAsync(randevu.Id, sahipId, ct);
            return detay is null
                ? IslemSonucu<RandevuDetayBilgisi>.BulunamadiIslem("Güncellenen randevu kaydı okunamadı.")
                : IslemSonucu<RandevuDetayBilgisi>.Tamam(detay);
        }, iptal);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu> BekleyenRandevuyuSilAsync(
        int randevuId,
        CancellationToken iptal = default)
    {
        if (!UyeYetkisiVarMi())
        {
            return IslemSonucu.YetkisizIslem(
                "Randevu silmek için Üye rolüyle oturum açmanız gerekir.");
        }

        var sahipId = _oturumServisi.ZorunluKullaniciIdGetir();

        return await YazmaKilitliIslemCalistirAsync(async ct =>
        {
            var randevu = await _baglam.Randevular
                .FirstOrDefaultAsync(r => r.Id == randevuId && r.EvcilHayvan.SahipId == sahipId, ct);

            if (randevu is null)
            {
                return IslemSonucu.BulunamadiIslem("Silinecek randevu kaydı bulunamadı.");
            }

            if (randevu.Durum != RandevuDurumu.Bekliyor)
            {
                return IslemSonucu.Gecersiz(
                    "Yalnızca Bekliyor durumundaki randevular silinebilir.");
            }

            _baglam.Randevular.Remove(randevu);
            await _baglam.SaveChangesAsync(ct);

            return IslemSonucu.Tamam();
        }, iptal);
    }

    private bool UyeYetkisiVarMi() =>
        _oturumServisi.OturumAcikMi
        && _oturumServisi.RolundeMi(Roller.Uye)
        && !string.IsNullOrWhiteSpace(_oturumServisi.KullaniciId);

    private async Task<RandevuDetayBilgisi?> UyeRandevuDetayiniYukleAsync(
        int randevuId,
        string sahipId,
        CancellationToken iptal)
    {
        var kayit = await _baglam.Randevular
            .AsNoTracking()
            .Where(r => r.Id == randevuId && r.EvcilHayvan.SahipId == sahipId)
            .Select(r => new
            {
                r.Id,
                r.EvcilHayvanId,
                EvcilHayvanAdi = r.EvcilHayvan.Ad,
                EvcilHayvanTur = r.EvcilHayvan.Tur,
                EvcilHayvanIrk = r.EvcilHayvan.Irk,
                r.HizmetId,
                HizmetAdi = r.Hizmet.Ad,
                r.VeterinerId,
                VeterinerAdSoyad = r.Veteriner.AdSoyad,
                VeterinerUnvan = r.Veteriner.Unvan,
                r.BaslangicUtc,
                r.BitisUtc,
                r.GecerliSureDakika,
                r.GecerliUcretKurus,
                r.Durum,
                r.OlusturmaTarihiUtc,
                MuayeneNotuIcerik = r.MuayeneNotu != null ? r.MuayeneNotu.Icerik : null,
                TedaviOnerisi = r.MuayeneNotu != null ? r.MuayeneNotu.TedaviOnerisi : null
            })
            .FirstOrDefaultAsync(iptal);

        if (kayit is null)
        {
            return null;
        }

        var yerelBaslangic = _saatServisi.UtcDenYereleCevir(kayit.BaslangicUtc);
        var yerelBitis = _saatServisi.UtcDenYereleCevir(kayit.BitisUtc);

        return new RandevuDetayBilgisi(
            kayit.Id,
            kayit.EvcilHayvanId,
            kayit.EvcilHayvanAdi,
            kayit.EvcilHayvanTur,
            kayit.EvcilHayvanIrk,
            kayit.HizmetId,
            kayit.HizmetAdi,
            kayit.VeterinerId,
            kayit.VeterinerAdSoyad,
            kayit.VeterinerUnvan,
            DateOnly.FromDateTime(yerelBaslangic),
            TimeOnly.FromDateTime(yerelBaslangic),
            TimeOnly.FromDateTime(yerelBitis),
            kayit.BaslangicUtc,
            kayit.BitisUtc,
            kayit.GecerliSureDakika,
            kayit.GecerliUcretKurus,
            kayit.Durum,
            kayit.OlusturmaTarihiUtc,
            kayit.MuayeneNotuIcerik,
            kayit.TedaviOnerisi);
    }

    private async Task<T> YazmaKilitliIslemCalistirAsync<T>(
        Func<CancellationToken, Task<T>> islem,
        CancellationToken iptal)
    {
        if (_baglam.Database.CurrentTransaction is not null)
        {
            return await islem(iptal);
        }

        // ==================== TRANSACTION BAŞLANGICI (UYGUNLUK OKUMA + YAZMA) ====================
        // Aynı DbContext ve transaction içinde önce uygunluk okunur, hemen ardından SaveChanges ile satır yazılır.
        var baglanti = _baglam.Database.GetDbConnection();
        var baglantiAcikMiydi = baglanti.State == ConnectionState.Open;

        if (!baglantiAcikMiydi)
        {
            await _baglam.Database.OpenConnectionAsync(iptal);
        }

        try
        {
            if (baglanti is SqliteConnection sqliteBaglanti)
            {
                await using (var komut = sqliteBaglanti.CreateCommand())
                {
                    komut.CommandText = "PRAGMA busy_timeout = 5000;";
                    await komut.ExecuteNonQueryAsync(iptal);
                }

                // ÇAKIŞMA OKUNMADAN ÖNCE YAZMA KİLİDİ NEDEN ALINIR (BEGIN IMMEDIATE)?
                // SQLite'ta varsayılan ertelenmiş (deferred) transaction kullanılırsa aynı boş saati (ör. 10.00)
                // gören iki eşzamanlı istek (10.00–10.30 ve 10.15–10.45) çakışma sorgusunu aynı anda "boş" okur;
                // ardından ikisi de yazma kilidine geçerken ya çift randevu yazar ya da SQLITE_BUSY hatası alır.
                // deferred: false parametresi "BEGIN IMMEDIATE" göndererek çakışma sorgusundan ÖNCE yazma kilidini
                // alır; böylece ikinci istek birinci istek commit edene kadar bekler, ardından birinci isteğin
                // yeni yazdığı satırı veritabanında görerek kullanıcıya anlaşılır Çakışma sonucu döner.
                await using var sqliteIslem = await Task.Run(
                    () => sqliteBaglanti.BeginTransaction(IsolationLevel.Serializable, deferred: false),
                    iptal);

                await _baglam.Database.UseTransactionAsync(sqliteIslem, iptal);
                try
                {
                    var sonuc = await islem(iptal);

                    var basariliMi = sonuc switch
                    {
                        IslemSonucu s => s.BasariliMi,
                        _ when sonuc?.GetType().GetProperty(nameof(IslemSonucu.BasariliMi))?.GetValue(sonuc) is bool b => b,
                        _ => true
                    };

                    if (basariliMi)
                    {
                        await sqliteIslem.CommitAsync(iptal);
                    }
                    else
                    {
                        await sqliteIslem.RollbackAsync(CancellationToken.None);
                    }

                    return sonuc;
                }
                catch
                {
                    await sqliteIslem.RollbackAsync(CancellationToken.None);
                    throw;
                }
                finally
                {
                    await _baglam.Database.UseTransactionAsync(null, CancellationToken.None);
                }
            }

            await using var iliskiselIslem = await _baglam.Database.BeginTransactionAsync(IsolationLevel.Serializable, iptal);
            var genelSonuc = await islem(iptal);

            var genelBasariliMi = genelSonuc switch
            {
                IslemSonucu s => s.BasariliMi,
                _ when genelSonuc?.GetType().GetProperty(nameof(IslemSonucu.BasariliMi))?.GetValue(genelSonuc) is bool b => b,
                _ => true
            };

            if (genelBasariliMi)
            {
                await iliskiselIslem.CommitAsync(iptal);
            }
            else
            {
                await iliskiselIslem.RollbackAsync(CancellationToken.None);
            }

            return genelSonuc;
        }
        finally
        {
            if (!baglantiAcikMiydi)
            {
                await _baglam.Database.CloseConnectionAsync();
            }
        }
        // ==================== TRANSACTION BİTİŞİ (COMMIT / ROLLBACK) ====================
    }
}
