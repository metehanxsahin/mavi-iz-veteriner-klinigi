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
    public async Task<IslemSonucu<RandevuDetayBilgisi>> YetkiliRandevuDetayiniGetirAsync(
        int randevuId,
        CancellationToken iptal = default)
    {
        if (!_oturumServisi.OturumAcikMi)
        {
            return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                "Randevu ayrıntısını görüntülemek için oturum açmanız gerekir.");
        }

        if (randevuId <= 0)
        {
            return IslemSonucu<RandevuDetayBilgisi>.BulunamadiIslem("İstenen randevu kaydı bulunamadı.");
        }

        // 1. Admin rolündeki yönetici klinikteki herhangi bir randevunun ayrıntısını okuyabilir.
        if (_oturumServisi.RolundeMi(Roller.Admin))
        {
            var adminDetay = await DetayYukleAsync(randevuId, sahipIdFiltresi: null, iptal);
            return adminDetay is null
                ? IslemSonucu<RandevuDetayBilgisi>.BulunamadiIslem("İstenen randevu kaydı bulunamadı.")
                : IslemSonucu<RandevuDetayBilgisi>.Tamam(adminDetay);
        }

        // 2. Veteriner hekim yalnızca kendisine atanmış randevuyu (veya aynı anda Üye ise kendi hayvanını)
        // okuyabilir; başka hekimin randevusunda 403 Yetkisiz döndürülür.
        if (_oturumServisi.RolundeMi(Roller.Veteriner))
        {
            var genelDetay = await DetayYukleAsync(randevuId, sahipIdFiltresi: null, iptal);
            if (genelDetay is null)
            {
                return IslemSonucu<RandevuDetayBilgisi>.BulunamadiIslem("İstenen randevu kaydı bulunamadı.");
            }

            var oturumVetId = await OturumVeterinerProfilIdGetirAsync(iptal);
            if (oturumVetId.HasValue && genelDetay.VeterinerId == oturumVetId.Value)
            {
                return IslemSonucu<RandevuDetayBilgisi>.Tamam(genelDetay);
            }

            if (_oturumServisi.RolundeMi(Roller.Uye))
            {
                var sahipDetay = await UyeRandevuDetayiniYukleAsync(
                    randevuId,
                    _oturumServisi.ZorunluKullaniciIdGetir(),
                    iptal);
                if (sahipDetay is not null)
                {
                    return IslemSonucu<RandevuDetayBilgisi>.Tamam(sahipDetay);
                }
            }

            return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                "Bu randevu başka bir veteriner hekime atanmıştır; yalnızca atanmış hekim, hayvan sahibi veya Admin görüntüleyebilir.");
        }

        // 3. Üye rolündeki hayvan sahibi yalnızca kendi evcil hayvanının randevusunu görebilir;
        // başka üyenin kaydında varlık sızdırmamak için 404 Bulunamadi döndürülür.
        if (_oturumServisi.RolundeMi(Roller.Uye))
        {
            var sahipId = _oturumServisi.ZorunluKullaniciIdGetir();
            var uyeDetay = await UyeRandevuDetayiniYukleAsync(randevuId, sahipId, iptal);

            return uyeDetay is null
                ? IslemSonucu<RandevuDetayBilgisi>.BulunamadiIslem("İstenen randevu kaydı bulunamadı.")
                : IslemSonucu<RandevuDetayBilgisi>.Tamam(uyeDetay);
        }

        return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
            "Bu randevu ayrıntısını görüntülemek için yetkiniz bulunmuyor.");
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

    /// <inheritdoc />
    public async Task<IslemSonucu<IReadOnlyList<YonetimRandevuOzetBilgisi>>> TumRandevulariListeleAsync(
        RandevuDurumu? durumFiltresi = null,
        CancellationToken iptal = default)
    {
        if (!_oturumServisi.OturumAcikMi || !_oturumServisi.RolundeMi(Roller.Admin))
        {
            return IslemSonucu<IReadOnlyList<YonetimRandevuOzetBilgisi>>.YetkisizIslem(
                "Tüm klinik randevularını yalnızca Admin rolündeki kullanıcılar listeleyebilir.");
        }

        var liste = await YonetimRandevuListesiniYukleAsync(veterinerIdFiltresi: null, durumFiltresi, iptal);
        return IslemSonucu<IReadOnlyList<YonetimRandevuOzetBilgisi>>.Tamam(liste);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<IReadOnlyList<YonetimRandevuOzetBilgisi>>> VeterinerinRandevulariniListeleAsync(
        RandevuDurumu? durumFiltresi = null,
        CancellationToken iptal = default)
    {
        if (!VeterinerYetkisiVarMi())
        {
            return IslemSonucu<IReadOnlyList<YonetimRandevuOzetBilgisi>>.YetkisizIslem(
                "Veteriner randevu paneline erişmek için Veteriner rolüyle oturum açmanız gerekir.");
        }

        var veterinerId = await OturumVeterinerProfilIdGetirAsync(iptal);
        if (!veterinerId.HasValue)
        {
            return IslemSonucu<IReadOnlyList<YonetimRandevuOzetBilgisi>>.YetkisizIslem(
                "Oturumdaki kullanıcıya bağlı etkin bir veteriner hekim profili bulunamadı.");
        }

        var liste = await YonetimRandevuListesiniYukleAsync(veterinerId.Value, durumFiltresi, iptal);
        return IslemSonucu<IReadOnlyList<YonetimRandevuOzetBilgisi>>.Tamam(liste);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<RandevuDetayBilgisi>> VeterinerinRandevuDetayiniGetirAsync(
        int randevuId,
        CancellationToken iptal = default)
    {
        if (!VeterinerYetkisiVarMi())
        {
            return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                "Bu ekran için Veteriner rolüyle oturum açmanız gerekir.");
        }

        var oturumVetId = await OturumVeterinerProfilIdGetirAsync(iptal);
        if (!oturumVetId.HasValue)
        {
            return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                "Oturumdaki kullanıcıya bağlı bir veteriner hekim profili bulunamadı.");
        }

        var detay = await DetayYukleAsync(randevuId, sahipIdFiltresi: null, iptal);
        if (detay is null)
        {
            return IslemSonucu<RandevuDetayBilgisi>.BulunamadiIslem("İstenen randevu kaydı bulunamadı.");
        }

        if (detay.VeterinerId != oturumVetId.Value)
        {
            return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                "Bu randevu başka bir veteriner hekime atanmıştır; yalnızca randevunun atanmış hekimi görüntüleyebilir.");
        }

        return IslemSonucu<RandevuDetayBilgisi>.Tamam(detay);
    }

    /// <inheritdoc />
    public Task<IslemSonucu<RandevuDetayBilgisi>> RandevuOnaylaAsync(
        int randevuId,
        CancellationToken iptal = default) =>
        BekleyenDurumGecisiUygulaAsync(randevuId, RandevuDurumu.Onaylandi, iptal);

    /// <inheritdoc />
    public Task<IslemSonucu<RandevuDetayBilgisi>> RandevuReddetAsync(
        int randevuId,
        CancellationToken iptal = default) =>
        BekleyenDurumGecisiUygulaAsync(randevuId, RandevuDurumu.Reddedildi, iptal);

    /// <inheritdoc />
    public async Task<IslemSonucu<RandevuDetayBilgisi>> RandevuTamamlaAsync(
        int randevuId,
        CancellationToken iptal = default)
    {
        if (!VeterinerYetkisiVarMi())
        {
            return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                "Muayeneyi yalnızca randevuya atanmış Veteriner hekim tamamlayabilir.");
        }

        var oturumVetId = await OturumVeterinerProfilIdGetirAsync(iptal);
        if (!oturumVetId.HasValue)
        {
            return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                "Oturumdaki kullanıcıya bağlı etkin bir veteriner profili bulunamadı.");
        }

        return await YazmaKilitliIslemCalistirAsync(async ct =>
        {
            var randevu = await _baglam.Randevular.FirstOrDefaultAsync(r => r.Id == randevuId, ct);
            if (randevu is null)
            {
                return IslemSonucu<RandevuDetayBilgisi>.BulunamadiIslem("Tamamlanacak randevu kaydı bulunamadı.");
            }

            if (randevu.VeterinerId != oturumVetId.Value)
            {
                return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                    "Bu randevu başka bir veteriner hekime atanmıştır; muayeneyi yalnız ilgili hekim tamamlayabilir.");
            }

            if (randevu.Durum != RandevuDurumu.Onaylandi)
            {
                var sebep = randevu.Durum switch
                {
                    RandevuDurumu.Bekliyor => "Bekliyor durumundaki randevu doğrudan tamamlanamaz; önce onaylanması gerekir.",
                    RandevuDurumu.Reddedildi => "Reddedilmiş bir randevu tamamlanamaz.",
                    RandevuDurumu.Tamamlandi => "Bu randevu zaten tamamlanmıştır.",
                    _ => "Randevu durumu tamamlamaya uygun değil."
                };
                return IslemSonucu<RandevuDetayBilgisi>.CakismaHatasi(sebep);
            }

            randevu.Durum = RandevuDurumu.Tamamlandi;
            await _baglam.SaveChangesAsync(ct);

            var detay = await DetayYukleAsync(randevuId, sahipIdFiltresi: null, ct);
            return detay is null
                ? IslemSonucu<RandevuDetayBilgisi>.BulunamadiIslem("Tamamlanan randevu okunamadı.")
                : IslemSonucu<RandevuDetayBilgisi>.Tamam(detay);
        }, iptal);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<RandevuDetayBilgisi>> MuayeneNotuKaydetAsync(
        MuayeneNotuKaydetIstegi istek,
        CancellationToken iptal = default)
    {
        if (!VeterinerYetkisiVarMi())
        {
            return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                "Muayene notunu yalnızca randevuya atanmış Veteriner hekim kaydedebilir.");
        }

        var temizIcerik = (istek.Icerik ?? string.Empty).Trim();
        if (temizIcerik.Length < 3 || temizIcerik.Length > 2000)
        {
            return IslemSonucu<RandevuDetayBilgisi>.Gecersiz(
                "Muayene notu içeriği 3 ile 2000 karakter arasında olmalıdır.",
                nameof(MuayeneNotuKaydetIstegi.Icerik));
        }

        var temizOneri = string.IsNullOrWhiteSpace(istek.TedaviOnerisi)
            ? null
            : istek.TedaviOnerisi.Trim();
        if (temizOneri is not null && temizOneri.Length > 1000)
        {
            return IslemSonucu<RandevuDetayBilgisi>.Gecersiz(
                "Tedavi önerisi en fazla 1000 karakter olabilir.",
                nameof(MuayeneNotuKaydetIstegi.TedaviOnerisi));
        }

        var oturumVetId = await OturumVeterinerProfilIdGetirAsync(iptal);
        if (!oturumVetId.HasValue)
        {
            return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                "Oturumdaki kullanıcıya bağlı etkin bir veteriner profili bulunamadı.");
        }

        return await YazmaKilitliIslemCalistirAsync(async ct =>
        {
            var randevu = await _baglam.Randevular
                .Include(r => r.MuayeneNotu)
                .FirstOrDefaultAsync(r => r.Id == istek.RandevuId, ct);

            if (randevu is null)
            {
                return IslemSonucu<RandevuDetayBilgisi>.BulunamadiIslem("Muayene notu yazılacak randevu bulunamadı.");
            }

            if (randevu.VeterinerId != oturumVetId.Value)
            {
                return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                    "Bu randevu başka bir veteriner hekime atanmıştır; yalnızca ilgili hekim muayene notu yazabilir.");
            }

            if (randevu.Durum != RandevuDurumu.Tamamlandi)
            {
                return IslemSonucu<RandevuDetayBilgisi>.Gecersiz(
                    "Muayene notu yalnızca Tamamlandı durumundaki randevular için eklenebilir veya düzenlenebilir.");
            }

            // MUAYENE NOTUNUN TAMAMLANAN RANDEVUYA BAĞLANMASI (1:0..1):
            // Her muayene notu yalnızca yukarıda durumu Tamamlandi ve hekimi oturumdaki veteriner olarak
            // doğrulanan randevuya (RandevuId = randevu.Id) benzersiz anahtarla bağlanır. İlk kez yazılıyorsa
            // yeni MuayeneNotu eklenir, hekim notu düzenliyorsa aynı kaydın Icerik/TedaviOnerisi alanları
            // GuncellemeTarihiUtc damgasıyla güncellenir ve hayvan sahibinin geçmiş ekranına yansır.
            var simdiUtc = _saatServisi.SimdiUtc;
            if (randevu.MuayeneNotu is null)
            {
                _baglam.MuayeneNotlari.Add(new MuayeneNotu
                {
                    RandevuId = randevu.Id,
                    Icerik = temizIcerik,
                    TedaviOnerisi = temizOneri,
                    OlusturmaTarihiUtc = simdiUtc
                });
            }
            else
            {
                randevu.MuayeneNotu.Icerik = temizIcerik;
                randevu.MuayeneNotu.TedaviOnerisi = temizOneri;
                randevu.MuayeneNotu.GuncellemeTarihiUtc = simdiUtc;
            }

            await _baglam.SaveChangesAsync(ct);

            var detay = await DetayYukleAsync(randevu.Id, sahipIdFiltresi: null, ct);
            return detay is null
                ? IslemSonucu<RandevuDetayBilgisi>.BulunamadiIslem("Güncellenen muayene notu okunamadı.")
                : IslemSonucu<RandevuDetayBilgisi>.Tamam(detay);
        }, iptal);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<IReadOnlyList<HayvanMuayeneGecmisiSatiri>>> UyeninHayvanRandevuGecmisiniGetirAsync(
        int evcilHayvanId,
        CancellationToken iptal = default)
    {
        if (!UyeYetkisiVarMi())
        {
            return IslemSonucu<IReadOnlyList<HayvanMuayeneGecmisiSatiri>>.YetkisizIslem(
                "Hayvan geçmişini görüntülemek için Üye rolüyle oturum açmanız gerekir.");
        }

        var sahipId = _oturumServisi.ZorunluKullaniciIdGetir();
        var sahipOlunanHayvanMi = await _baglam.EvcilHayvanlar
            .AsNoTracking()
            .AnyAsync(h => h.Id == evcilHayvanId && h.SahipId == sahipId, iptal);

        if (!sahipOlunanHayvanMi)
        {
            return IslemSonucu<IReadOnlyList<HayvanMuayeneGecmisiSatiri>>.BulunamadiIslem(
                "İstenen evcil hayvan kaydı bulunamadı.");
        }

        var hamSatirlar = await _baglam.Randevular
            .AsNoTracking()
            .Where(r => r.EvcilHayvanId == evcilHayvanId && r.EvcilHayvan.SahipId == sahipId)
            .OrderByDescending(r => r.BaslangicUtc)
            .ThenByDescending(r => r.Id)
            .Select(r => new
            {
                r.Id,
                r.BaslangicUtc,
                r.BitisUtc,
                HizmetAdi = r.Hizmet.Ad,
                VeterinerAdSoyad = r.Veteriner.AdSoyad,
                VeterinerUnvan = r.Veteriner.Unvan,
                r.GecerliSureDakika,
                r.GecerliUcretKurus,
                r.Durum,
                MuayeneNotuIcerik = r.MuayeneNotu != null ? r.MuayeneNotu.Icerik : null,
                TedaviOnerisi = r.MuayeneNotu != null ? r.MuayeneNotu.TedaviOnerisi : null,
                NotGuncellemeUtc = r.MuayeneNotu != null
                    ? (r.MuayeneNotu.GuncellemeTarihiUtc ?? r.MuayeneNotu.OlusturmaTarihiUtc)
                    : (DateTime?)null
            })
            .ToListAsync(iptal);

        var satirlar = hamSatirlar
            .Select(r =>
            {
                var yerelBaslangic = _saatServisi.UtcDenYereleCevir(r.BaslangicUtc);
                var yerelBitis = _saatServisi.UtcDenYereleCevir(r.BitisUtc);

                return new HayvanMuayeneGecmisiSatiri(
                    r.Id,
                    DateOnly.FromDateTime(yerelBaslangic),
                    TimeOnly.FromDateTime(yerelBaslangic),
                    TimeOnly.FromDateTime(yerelBitis),
                    r.HizmetAdi,
                    r.VeterinerAdSoyad,
                    r.VeterinerUnvan,
                    r.GecerliSureDakika,
                    r.GecerliUcretKurus,
                    r.Durum,
                    r.MuayeneNotuIcerik,
                    r.TedaviOnerisi,
                    r.NotGuncellemeUtc);
            })
            .ToList();

        return IslemSonucu<IReadOnlyList<HayvanMuayeneGecmisiSatiri>>.Tamam(satirlar);
    }

    // ==================== DURUM GEÇİŞ MATRİSİ VE ROL KURALLARI ====================
    // 1) Bekliyor -> Onaylandi  : Yalnızca Admin veya randevunun atanmış Veteriner hekimi.
    // 2) Bekliyor -> Reddedildi : Yalnızca Admin veya randevunun atanmış Veteriner hekimi
    //                             (P08 uygunluk servisi Reddedildi kayıtları dolu saymadığı için saat serbest kalır).
    // 3) Onaylandi -> Tamamlandi: Yalnızca randevunun atanmış Veteriner hekimi.
    // 4) Tamamlandi (Not)       : Yalnızca randevunun atanmış Veteriner hekimi MuayeneNotu ekleyip düzenleyebilir;
    //                             hayvan sahibi bu notu kendi hayvanının geçmişinde okuyabilir.
    // Eşzamanlı onay ve ret yarışı aynı BEGIN IMMEDIATE yazma kilidiyle sıraya konur; ilk geçerli geçiş
    // durumu günceller, ardından işlenen ikinci istek Bekliyor dışı durumu görüp Cakisma hatası döner.
    private async Task<IslemSonucu<RandevuDetayBilgisi>> BekleyenDurumGecisiUygulaAsync(
        int randevuId,
        RandevuDurumu hedefDurum,
        CancellationToken iptal)
    {
        if (!_oturumServisi.OturumAcikMi)
        {
            return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                "Durum güncellemesi için oturum açmanız gerekir.");
        }

        var adminMi = _oturumServisi.RolundeMi(Roller.Admin);
        var veterinerMi = _oturumServisi.RolundeMi(Roller.Veteriner);

        if (!adminMi && !veterinerMi)
        {
            return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                "Randevuyu yalnızca Admin veya randevuya atanmış Veteriner hekim onaylayabilir ya da reddedebilir.");
        }

        int? oturumVetId = null;
        if (!adminMi)
        {
            oturumVetId = await OturumVeterinerProfilIdGetirAsync(iptal);
            if (!oturumVetId.HasValue)
            {
                return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                    "Oturumdaki kullanıcıya bağlı etkin bir veteriner hekim profili bulunamadı.");
            }
        }

        return await YazmaKilitliIslemCalistirAsync(async ct =>
        {
            var randevu = await _baglam.Randevular.FirstOrDefaultAsync(r => r.Id == randevuId, ct);
            if (randevu is null)
            {
                return IslemSonucu<RandevuDetayBilgisi>.BulunamadiIslem("İşlem yapılacak randevu kaydı bulunamadı.");
            }

            if (!adminMi && randevu.VeterinerId != oturumVetId!.Value)
            {
                return IslemSonucu<RandevuDetayBilgisi>.YetkisizIslem(
                    "Bu randevu başka bir veteriner hekime atanmıştır; yalnızca randevunun ilgili veterineri veya Admin işlem yapabilir.");
            }

            if (randevu.Durum != RandevuDurumu.Bekliyor)
            {
                var durumMetni = randevu.Durum switch
                {
                    RandevuDurumu.Onaylandi => "Onaylandı",
                    RandevuDurumu.Reddedildi => "Reddedildi",
                    RandevuDurumu.Tamamlandi => "Tamamlandı",
                    _ => "farklı bir"
                };

                return IslemSonucu<RandevuDetayBilgisi>.CakismaHatasi(
                    $"Bu randevu şu anda '{durumMetni}' durumunda olduğundan durumu yeniden değiştirilemez; yalnızca Bekliyor durumundaki randevular onaylanabilir veya reddedilebilir.");
            }

            randevu.Durum = hedefDurum;
            await _baglam.SaveChangesAsync(ct);

            var detay = await DetayYukleAsync(randevuId, sahipIdFiltresi: null, ct);
            return detay is null
                ? IslemSonucu<RandevuDetayBilgisi>.BulunamadiIslem("Güncellenen randevu okunamadı.")
                : IslemSonucu<RandevuDetayBilgisi>.Tamam(detay);
        }, iptal);
    }

    private bool UyeYetkisiVarMi() =>
        _oturumServisi.OturumAcikMi
        && _oturumServisi.RolundeMi(Roller.Uye)
        && !string.IsNullOrWhiteSpace(_oturumServisi.KullaniciId);

    private bool VeterinerYetkisiVarMi() =>
        _oturumServisi.OturumAcikMi
        && _oturumServisi.RolundeMi(Roller.Veteriner)
        && !string.IsNullOrWhiteSpace(_oturumServisi.KullaniciId);

    // ROL KONTROLÜNE EK OLARAK VETERİNER KİMLİĞİ KONTROLÜ NEDEN GEREKİR?
    // [Authorize(Roles = Roller.Veteriner)] yalnızca kullanıcının "herhangi bir veteriner hekim" olduğunu
    // doğrular. İki farklı hekimin çalıştığı klinikte 2. hekimin (Mert Yılmaz) 1. hekime (Elif Demir) ait
    // randevuyu görüntülemesini, onaylamasını veya muayene notu yazmasını engellemek için oturumdaki
    // Identity kullanıcı kimliği üzerinden hekimin kendi Veteriner.Id profili çözülür ve randevunun
    // VeterinerId alanıyla birebir karşılaştırılır.
    private async Task<int?> OturumVeterinerProfilIdGetirAsync(CancellationToken iptal)
    {
        var kullaniciId = _oturumServisi.KullaniciId;
        if (string.IsNullOrWhiteSpace(kullaniciId))
        {
            return null;
        }

        return await _baglam.Veterinerler
            .AsNoTracking()
            .Where(v => v.KullaniciId == kullaniciId)
            .Select(v => (int?)v.Id)
            .FirstOrDefaultAsync(iptal);
    }

    private async Task<IReadOnlyList<YonetimRandevuOzetBilgisi>> YonetimRandevuListesiniYukleAsync(
        int? veterinerIdFiltresi,
        RandevuDurumu? durumFiltresi,
        CancellationToken iptal)
    {
        var sorgu = _baglam.Randevular.AsNoTracking().AsQueryable();

        if (veterinerIdFiltresi.HasValue)
        {
            sorgu = sorgu.Where(r => r.VeterinerId == veterinerIdFiltresi.Value);
        }

        if (durumFiltresi.HasValue)
        {
            sorgu = sorgu.Where(r => r.Durum == durumFiltresi.Value);
        }

        var hamListe = await sorgu
            .OrderByDescending(r => r.BaslangicUtc)
            .ThenByDescending(r => r.Id)
            .Select(r => new
            {
                r.Id,
                r.EvcilHayvanId,
                EvcilHayvanAdi = r.EvcilHayvan.Ad,
                SahipAdSoyad = r.EvcilHayvan.Sahip.AdSoyad,
                SahipEposta = r.EvcilHayvan.Sahip.Email ?? string.Empty,
                r.HizmetId,
                HizmetAdi = r.Hizmet.Ad,
                r.VeterinerId,
                VeterinerAdSoyad = r.Veteriner.AdSoyad,
                r.BaslangicUtc,
                r.BitisUtc,
                r.GecerliSureDakika,
                r.GecerliUcretKurus,
                r.Durum,
                MuayeneNotuVarMi = r.MuayeneNotu != null
            })
            .ToListAsync(iptal);

        return hamListe
            .Select(r =>
            {
                var yerelBaslangic = _saatServisi.UtcDenYereleCevir(r.BaslangicUtc);
                var yerelBitis = _saatServisi.UtcDenYereleCevir(r.BitisUtc);

                return new YonetimRandevuOzetBilgisi(
                    r.Id,
                    r.EvcilHayvanId,
                    r.EvcilHayvanAdi,
                    r.SahipAdSoyad,
                    r.SahipEposta,
                    r.HizmetId,
                    r.HizmetAdi,
                    r.VeterinerId,
                    r.VeterinerAdSoyad,
                    DateOnly.FromDateTime(yerelBaslangic),
                    TimeOnly.FromDateTime(yerelBaslangic),
                    TimeOnly.FromDateTime(yerelBitis),
                    r.GecerliSureDakika,
                    r.GecerliUcretKurus,
                    r.Durum,
                    r.MuayeneNotuVarMi);
            })
            .ToList();
    }

    private Task<RandevuDetayBilgisi?> UyeRandevuDetayiniYukleAsync(
        int randevuId,
        string sahipId,
        CancellationToken iptal) =>
        DetayYukleAsync(randevuId, sahipId, iptal);

    private async Task<RandevuDetayBilgisi?> DetayYukleAsync(
        int randevuId,
        string? sahipIdFiltresi,
        CancellationToken iptal)
    {
        var sorgu = _baglam.Randevular
            .AsNoTracking()
            .Where(r => r.Id == randevuId);

        if (!string.IsNullOrWhiteSpace(sahipIdFiltresi))
        {
            sorgu = sorgu.Where(r => r.EvcilHayvan.SahipId == sahipIdFiltresi);
        }

        var kayit = await sorgu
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
