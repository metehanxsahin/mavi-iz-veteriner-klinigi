using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Security;

namespace MaviIz.Web.Services;

/// <summary>
/// Admin panelinde veteriner hekim profillerinin, uzmanlık alanlarının, verebildikleri hizmetlerin,
/// bire-bir Identity hesabı bağlantılarının ve haftalık müsaitlik saatlerinin tüm iş kurallarını
/// tek merkezden yöneten servis.
/// </summary>
public sealed class VeterinerYonetimServisi : IVeterinerYonetimServisi
{
    private readonly ApplicationDbContext _baglam;
    private readonly UserManager<UygulamaKullanicisi> _kullaniciYoneticisi;
    private readonly IOturumKullaniciServisi _oturumServisi;

    /// <summary>
    /// Veritabanı bağlamını, Identity kullanıcı yöneticisini ve güvenilir oturum servisini alır.
    /// </summary>
    public VeterinerYonetimServisi(
        ApplicationDbContext baglam,
        UserManager<UygulamaKullanicisi> kullaniciYoneticisi,
        IOturumKullaniciServisi oturumServisi)
    {
        _baglam = baglam;
        _kullaniciYoneticisi = kullaniciYoneticisi;
        _oturumServisi = oturumServisi;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Veteriner>> TumVeterinerleriListeleAsync(
        int? hizmetId = null,
        CancellationToken iptal = default)
    {
        IQueryable<Veteriner> sorgu = _baglam.Veterinerler
            .AsNoTracking()
            .Include(v => v.Kullanici)
            .Include(v => v.VeterinerUzmanliklari)
                .ThenInclude(vu => vu.Uzmanlik)
            .Include(v => v.VeterinerHizmetleri)
                .ThenInclude(vh => vh.Hizmet)
            .Include(v => v.MusaitlikAraliklari);

        // Hekim–hizmet iki yönlü çokluk filtresi:
        // Yalnız seçilen hizmeti VeterinerHizmetleri ara tablosunda taşıyan hekimler veritabanında süzülür.
        if (hizmetId.HasValue)
        {
            sorgu = sorgu.Where(v => v.VeterinerHizmetleri.Any(vh => vh.HizmetId == hizmetId.Value));
        }

        var liste = await sorgu.ToListAsync(iptal);

        foreach (var hekim in liste)
        {
            hekim.MusaitlikAraliklari = hekim.MusaitlikAraliklari
                .OrderBy(m => GunYardimcisi.HaftaSiraNo(m.Gun))
                .ThenBy(m => m.BaslangicSaati)
                .ToList();
        }

        return liste
            .OrderBy(v => v.AdSoyad, StringComparer.Create(ParaBirimiDonusturucu.TurkceKultur, ignoreCase: true))
            .ToList();
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<Veteriner>> HizmeteGoreVeterinerleriGetirAsync(
        int hizmetId,
        CancellationToken iptal = default)
    {
        return TumVeterinerleriListeleAsync(hizmetId, iptal);
    }

    /// <inheritdoc />
    public async Task<VeterinerDetayBilgisi?> VeterinerDetayGetirAsync(int id, CancellationToken iptal = default)
    {
        var veteriner = await _baglam.Veterinerler
            .AsNoTracking()
            .Include(v => v.Klinik)
            .Include(v => v.Kullanici)
            .Include(v => v.VeterinerUzmanliklari)
                .ThenInclude(vu => vu.Uzmanlik)
            .Include(v => v.VeterinerHizmetleri)
                .ThenInclude(vh => vh.Hizmet)
            .Include(v => v.MusaitlikAraliklari)
            .FirstOrDefaultAsync(v => v.Id == id, iptal);

        if (veteriner is null)
        {
            return null;
        }

        veteriner.MusaitlikAraliklari = veteriner.MusaitlikAraliklari
            .OrderBy(m => GunYardimcisi.HaftaSiraNo(m.Gun))
            .ThenBy(m => m.BaslangicSaati)
            .ToList();

        var randevuSayisi = await _baglam.Randevular.CountAsync(r => r.VeterinerId == id, iptal);
        var asiSayisi = await _baglam.AsiKayitlari.CountAsync(a => a.VeterinerId == id, iptal);

        return new VeterinerDetayBilgisi(veteriner, randevuSayisi, asiSayisi);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Uzmanlik>> TumUzmanliklariListeleAsync(CancellationToken iptal = default)
    {
        var uzmanliklar = await _baglam.Uzmanliklar.AsNoTracking().ToListAsync(iptal);
        return uzmanliklar
            .OrderBy(u => u.Ad, StringComparer.Create(ParaBirimiDonusturucu.TurkceKultur, ignoreCase: true))
            .ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<UygulamaKullanicisi>> BagimsizKullanicilariListeleAsync(CancellationToken iptal = default)
    {
        var bagliKullaniciIdleri = await _baglam.Veterinerler
            .Select(v => v.KullaniciId)
            .ToListAsync(iptal);

        var bagimsizlar = await _baglam.Users
            .AsNoTracking()
            .Where(u => !bagliKullaniciIdleri.Contains(u.Id))
            .ToListAsync(iptal);

        return bagimsizlar
            .OrderBy(u => u.Email, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <inheritdoc />
    /// <remarks>
    /// Amaç: Tek kliniğe bağlı yeni bir veteriner profili oluşturur, benzersiz bir Identity
    /// hesabına 1:1 bağlar, uzmanlık ve hizmet eşleşmelerini kaydeder ve hesaba <see cref="Roller.Veteriner"/>
    /// rolünü atar.
    /// Önemli ret koşulları: Admin yetkisi yoksa <see cref="IslemDurumu.Yetkisiz"/>, seçilen Identity
    /// hesabı zaten başka bir hekim profiline bağlıysa <see cref="IslemDurumu.Cakisma"/> döner.
    /// </remarks>
    public async Task<IslemSonucu<Veteriner>> VeterinerOlusturAsync(
        VeterinerOlusturmaIstegi istek,
        CancellationToken iptal = default)
    {
        if (!_oturumServisi.OturumAcikMi || !_oturumServisi.RolundeMi(Roller.Admin))
        {
            return IslemSonucu<Veteriner>.YetkisizIslem("Veteriner ekleme işlemini yalnızca Admin rolündeki kullanıcılar yapabilir.");
        }

        var klinik = await _baglam.Klinikler.OrderBy(k => k.Id).FirstOrDefaultAsync(iptal);
        if (klinik is null)
        {
            return IslemSonucu<Veteriner>.Gecersiz(
                "Veteriner eklemeden önce Klinik Saatleri ekranından tek kliniği başlatmalısınız.");
        }

        var temizAdSoyad = istek.AdSoyad?.Trim() ?? string.Empty;
        if (temizAdSoyad.Length < 2 || temizAdSoyad.Length > 120)
        {
            return IslemSonucu<Veteriner>.Gecersiz("Hekim adı soyadı 2 ile 120 karakter arasında olmalıdır.", "AdSoyad");
        }

        var temizUnvan = string.IsNullOrWhiteSpace(istek.Unvan) ? null : istek.Unvan.Trim();
        if (temizUnvan is not null && temizUnvan.Length > 80)
        {
            return IslemSonucu<Veteriner>.Gecersiz("Unvan en fazla 80 karakter olabilir.", "Unvan");
        }

        var temizBiyografi = string.IsNullOrWhiteSpace(istek.Biyografi) ? null : istek.Biyografi.Trim();
        if (temizBiyografi is not null && temizBiyografi.Length > 500)
        {
            return IslemSonucu<Veteriner>.Gecersiz("Biyografi en fazla 500 karakter olabilir.", "Biyografi");
        }

        // IDENTITY KULLANICI KİMLİĞİ (KullaniciId) İLE VETERİNER PROFİL KİMLİĞİ (Veteriner.Id) FARKI:
        // - KullaniciId (AspNetUsers.Id): Oturum açma, parola doğrulama ve [Authorize(Roles = "Veteriner")]
        //   ekran erişimi için kullanılan kimlik anahtarıdır.
        // - Veteriner.Id (Veterinerler.Id): Hekimin klinikteki uzmanlık, hizmet yetkinliği, müsaitlik saatleri
        //   ve randevu/aşı kayıtlarıyla bağlandığı mesleki profil anahtarıdır.
        // İkisi arasında benzersiz 1:0..1 ilişki vardır: bir kullanıcı hesabına en fazla bir hekim profili
        // bağlanır ve bir hekim profili yalnız tek bir kullanıcı hesabıyla oturum açabilir.
        UygulamaKullanicisi? hedefKullanici;
        var yeniHesapAcildiMi = false;

        if (!string.IsNullOrWhiteSpace(istek.MevcutKullaniciId))
        {
            hedefKullanici = await _kullaniciYoneticisi.FindByIdAsync(istek.MevcutKullaniciId.Trim());
            if (hedefKullanici is null)
            {
                return IslemSonucu<Veteriner>.Gecersiz("Seçilen kullanıcı hesabı bulunamadı.", "MevcutKullaniciId");
            }

            var profilZatenVar = await _baglam.Veterinerler
                .AnyAsync(v => v.KullaniciId == hedefKullanici.Id, iptal);
            if (profilZatenVar)
            {
                return IslemSonucu<Veteriner>.CakismaHatasi(
                    "Bu kullanıcı hesabı zaten başka bir veteriner profiline bağlıdır. Bir hesaba yalnızca tek bir hekim profili bağlanabilir.",
                    "MevcutKullaniciId");
            }
        }
        else if (!string.IsNullOrWhiteSpace(istek.YeniHesapEposta))
        {
            var temizEposta = istek.YeniHesapEposta.Trim();
            if (string.IsNullOrWhiteSpace(istek.YeniHesapParola))
            {
                return IslemSonucu<Veteriner>.Gecersiz(
                    "Yeni hekim hesabı oluşturmak için parola zorunludur.",
                    "YeniHesapParola");
            }

            var yeniKullanici = new UygulamaKullanicisi
            {
                UserName = temizEposta,
                Email = temizEposta,
                AdSoyad = temizAdSoyad,
                EmailConfirmed = true
            };

            var olusturmaSonucu = await _kullaniciYoneticisi.CreateAsync(yeniKullanici, istek.YeniHesapParola);
            if (!olusturmaSonucu.Succeeded)
            {
                var ilkHata = olusturmaSonucu.Errors.FirstOrDefault()?.Description ?? "Hekim kullanıcı hesabı oluşturulamadı.";
                var alanAdi = ilkHata.Contains("Parola", StringComparison.OrdinalIgnoreCase)
                    ? "YeniHesapParola"
                    : "YeniHesapEposta";
                return IslemSonucu<Veteriner>.Gecersiz(ilkHata, alanAdi);
            }

            hedefKullanici = yeniKullanici;
            yeniHesapAcildiMi = true;
        }
        else
        {
            return IslemSonucu<Veteriner>.Gecersiz(
                "Hekim profili için mevcut bir kullanıcı hesabı seçin veya yeni hesap e-posta ve parolası girin.",
                "YeniHesapEposta");
        }

        try
        {
            var gecerliHizmetIdleri = await GecerliHizmetIdleriniCozAsync(klinik.Id, istek.SeciliHizmetIdleri, iptal);
            var gecerliUzmanlikIdleri = await UzmanlikIdleriniCozVeOlusturAsync(
                istek.SeciliUzmanlikIdleri,
                istek.YeniUzmanliklar,
                iptal);

            var yeniVeteriner = new Veteriner
            {
                KlinikId = klinik.Id,
                KullaniciId = hedefKullanici.Id,
                AdSoyad = temizAdSoyad,
                Unvan = temizUnvan,
                Biyografi = temizBiyografi
            };

            // HEKİM–HİZMET İKİ YÖNLÜ ÇOKLUK (M:N) MODELİ:
            // Bir hekim birden fazla hizmeti üstlenebilir (ör. Vet. Hek. Elif hem Genel Muayene hem
            // Aşı Uygulaması verir); aynı hizmet de birden fazla hekim tarafından sunulabilir (ör. Genel
            // Muayene hem Elif hem Mert tarafından verilir). Bu nedenle bağlantılar VeterinerHizmet ara
            // tablosunda (VeterinerId, HizmetId) bileşik anahtarıyla tutulur.
            foreach (var hizmetId in gecerliHizmetIdleri)
            {
                yeniVeteriner.VeterinerHizmetleri.Add(new VeterinerHizmet { HizmetId = hizmetId });
            }

            foreach (var uzmanlikId in gecerliUzmanlikIdleri)
            {
                yeniVeteriner.VeterinerUzmanliklari.Add(new VeterinerUzmanlik { UzmanlikId = uzmanlikId });
            }

            _baglam.Veterinerler.Add(yeniVeteriner);
            await _baglam.SaveChangesAsync(iptal);

            if (!await _kullaniciYoneticisi.IsInRoleAsync(hedefKullanici, Roller.Veteriner))
            {
                var rolSonucu = await _kullaniciYoneticisi.AddToRoleAsync(hedefKullanici, Roller.Veteriner);
                if (!rolSonucu.Succeeded)
                {
                    var hata = string.Join("; ", rolSonucu.Errors.Select(e => e.Description));
                    throw new InvalidOperationException($"Veteriner rolü atanamadı: {hata}");
                }

                await _kullaniciYoneticisi.UpdateSecurityStampAsync(hedefKullanici);
            }

            return IslemSonucu<Veteriner>.Tamam(yeniVeteriner);
        }
        catch (DbUpdateException)
        {
            if (yeniHesapAcildiMi)
            {
                await _kullaniciYoneticisi.DeleteAsync(hedefKullanici);
            }

            return IslemSonucu<Veteriner>.CakismaHatasi(
                "Hekim profili kaydedilirken benzersizlik çakışması oluştu. Kullanıcı hesabının tekilliğini kontrol edin.",
                "MevcutKullaniciId");
        }
        catch
        {
            if (yeniHesapAcildiMi)
            {
                await _kullaniciYoneticisi.DeleteAsync(hedefKullanici);
            }

            throw;
        }
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<Veteriner>> VeterinerGuncelleAsync(
        VeterinerGuncellemeIstegi istek,
        CancellationToken iptal = default)
    {
        if (!_oturumServisi.OturumAcikMi || !_oturumServisi.RolundeMi(Roller.Admin))
        {
            return IslemSonucu<Veteriner>.YetkisizIslem("Veteriner güncelleme işlemini yalnızca Admin rolündeki kullanıcılar yapabilir.");
        }

        var veteriner = await _baglam.Veterinerler
            .Include(v => v.VeterinerUzmanliklari)
            .Include(v => v.VeterinerHizmetleri)
            .FirstOrDefaultAsync(v => v.Id == istek.Id, iptal);

        if (veteriner is null)
        {
            return IslemSonucu<Veteriner>.BulunamadiIslem("Güncellenmek istenen veteriner profili bulunamadı.");
        }

        var temizAdSoyad = istek.AdSoyad?.Trim() ?? string.Empty;
        if (temizAdSoyad.Length < 2 || temizAdSoyad.Length > 120)
        {
            return IslemSonucu<Veteriner>.Gecersiz("Hekim adı soyadı 2 ile 120 karakter arasında olmalıdır.", "AdSoyad");
        }

        var temizUnvan = string.IsNullOrWhiteSpace(istek.Unvan) ? null : istek.Unvan.Trim();
        if (temizUnvan is not null && temizUnvan.Length > 80)
        {
            return IslemSonucu<Veteriner>.Gecersiz("Unvan en fazla 80 karakter olabilir.", "Unvan");
        }

        var temizBiyografi = string.IsNullOrWhiteSpace(istek.Biyografi) ? null : istek.Biyografi.Trim();
        if (temizBiyografi is not null && temizBiyografi.Length > 500)
        {
            return IslemSonucu<Veteriner>.Gecersiz("Biyografi en fazla 500 karakter olabilir.", "Biyografi");
        }

        veteriner.AdSoyad = temizAdSoyad;
        veteriner.Unvan = temizUnvan;
        veteriner.Biyografi = temizBiyografi;

        // Çoka-çok ilişkilerde fark bazlı güncelleme: kaldırılan eşleşmeler silinir, yenileri eklenir.
        var hedefHizmetIdleri = (await GecerliHizmetIdleriniCozAsync(veteriner.KlinikId, istek.SeciliHizmetIdleri, iptal)).ToHashSet();
        var silinecekHizmetler = veteriner.VeterinerHizmetleri
            .Where(vh => !hedefHizmetIdleri.Contains(vh.HizmetId))
            .ToList();
        foreach (var silinecek in silinecekHizmetler)
        {
            veteriner.VeterinerHizmetleri.Remove(silinecek);
        }

        var mevcutHizmetIdleri = veteriner.VeterinerHizmetleri.Select(vh => vh.HizmetId).ToHashSet();
        foreach (var eklenecekId in hedefHizmetIdleri.Where(id => !mevcutHizmetIdleri.Contains(id)))
        {
            veteriner.VeterinerHizmetleri.Add(new VeterinerHizmet { VeterinerId = veteriner.Id, HizmetId = eklenecekId });
        }

        var hedefUzmanlikIdleri = (await UzmanlikIdleriniCozVeOlusturAsync(
            istek.SeciliUzmanlikIdleri,
            istek.YeniUzmanliklar,
            iptal)).ToHashSet();
        var silinecekUzmanliklar = veteriner.VeterinerUzmanliklari
            .Where(vu => !hedefUzmanlikIdleri.Contains(vu.UzmanlikId))
            .ToList();
        foreach (var silinecek in silinecekUzmanliklar)
        {
            veteriner.VeterinerUzmanliklari.Remove(silinecek);
        }

        var mevcutUzmanlikIdleri = veteriner.VeterinerUzmanliklari.Select(vu => vu.UzmanlikId).ToHashSet();
        foreach (var eklenecekId in hedefUzmanlikIdleri.Where(id => !mevcutUzmanlikIdleri.Contains(id)))
        {
            veteriner.VeterinerUzmanliklari.Add(new VeterinerUzmanlik { VeterinerId = veteriner.Id, UzmanlikId = eklenecekId });
        }

        await _baglam.SaveChangesAsync(iptal);
        return IslemSonucu<Veteriner>.Tamam(veteriner);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu> VeterinerSilAsync(int id, CancellationToken iptal = default)
    {
        if (!_oturumServisi.OturumAcikMi || !_oturumServisi.RolundeMi(Roller.Admin))
        {
            return IslemSonucu.YetkisizIslem("Veteriner silme işlemini yalnızca Admin rolündeki kullanıcılar yapabilir.");
        }

        var veteriner = await _baglam.Veterinerler.FirstOrDefaultAsync(v => v.Id == id, iptal);
        if (veteriner is null)
        {
            return IslemSonucu.BulunamadiIslem("Silinmek istenen veteriner profili bulunamadı.");
        }

        // Randevu veya aşı geçmişi bulunan hekimin profili tıbbi kayıt bütünlüğü için silinmez.
        var gecmisiVarMi = await _baglam.Randevular.AnyAsync(r => r.VeterinerId == id, iptal)
                           || await _baglam.AsiKayitlari.AnyAsync(a => a.VeterinerId == id, iptal);

        if (gecmisiVarMi)
        {
            return IslemSonucu.CakismaHatasi(
                $"'{veteriner.AdSoyad}' hekiminin geçmiş veya aktif randevu/aşı kayıtları bulunduğu için profili silinemez. Klinik geçmişi korunmaktadır.");
        }

        var bagliKullaniciId = veteriner.KullaniciId;
        _baglam.Veterinerler.Remove(veteriner);
        await _baglam.SaveChangesAsync(iptal);

        // PROFİL SİLİNDİĞİNDE ERİŞİMİN GÜNCELLENMESİ KARARI:
        // Bağımsız bir veteriner profili kaldırıldığında, ilişkili Identity hesabı sistemde kalmaya devam etse
        // bile artık kliniğin bir hekimi değildir. Hesapta "Veteriner" rolü bırakılırsa kullanıcı hekim
        // yetkisi gerektiren ekranlara boş profille girmeye çalışır. Bu nedenle hesaptan Veteriner rolü
        // kaldırılır ve UpdateSecurityStampAsync çağrılarak mevcut oturum çerezlerinin bir sonraki doğrulamada
        // yetkisiz kalması sağlanır; hesap hiçbir rolsüz kalmasın diye en azından Üye rolüne sahip değilse
        // Üye rolü verilir (Admin değilse).
        var bagliKullanici = await _kullaniciYoneticisi.FindByIdAsync(bagliKullaniciId);
        if (bagliKullanici is not null)
        {
            if (await _kullaniciYoneticisi.IsInRoleAsync(bagliKullanici, Roller.Veteriner))
            {
                await _kullaniciYoneticisi.RemoveFromRoleAsync(bagliKullanici, Roller.Veteriner);
            }

            if (!await _kullaniciYoneticisi.IsInRoleAsync(bagliKullanici, Roller.Admin)
                && !await _kullaniciYoneticisi.IsInRoleAsync(bagliKullanici, Roller.Uye))
            {
                await _kullaniciYoneticisi.AddToRoleAsync(bagliKullanici, Roller.Uye);
            }

            await _kullaniciYoneticisi.UpdateSecurityStampAsync(bagliKullanici);
        }

        return IslemSonucu.Tamam();
    }

    /// <inheritdoc />
    public async Task<IslemSonucu<VeterinerMusaitlik>> MusaitlikEkleAsync(
        int veterinerId,
        DayOfWeek gun,
        TimeOnly baslangicSaati,
        TimeOnly bitisSaati,
        CancellationToken iptal = default)
    {
        if (!_oturumServisi.OturumAcikMi || !_oturumServisi.RolundeMi(Roller.Admin))
        {
            return IslemSonucu<VeterinerMusaitlik>.YetkisizIslem("Hekim müsaitlik saatlerini yalnızca Admin rolündeki kullanıcılar yönetebilir.");
        }

        var veteriner = await _baglam.Veterinerler
            .Include(v => v.MusaitlikAraliklari)
            .FirstOrDefaultAsync(v => v.Id == veterinerId, iptal);

        if (veteriner is null)
        {
            return IslemSonucu<VeterinerMusaitlik>.BulunamadiIslem("Müsaitlik eklenecek veteriner profili bulunamadı.");
        }

        if (bitisSaati <= baslangicSaati)
        {
            return IslemSonucu<VeterinerMusaitlik>.Gecersiz(
                "Bitiş saati başlangıç saatinden sonra olmalıdır.",
                "BitisSaati");
        }

        // MÜSAİTLİK ARALIĞI ÖRTÜŞME KARARI:
        // Aynı hekimin aynı günündeki iki aralık (yeniBas < eskiBit && eskiBas < yeniBit) sıkı
        // karşılaştırmasıyla denetlenir. İki aralık en az bir dakikalık ortak zaman paylaşıyorsa örtüşür.
        // Sınır örneği: Hekimin Pazartesi 09.00–12.00 aralığı varken 11.30–14.00 aralığı 11.30–12.00
        // arasında ortak zaman paylaştığı için reddedilir; buna karşılık 12.00–13.00 veya 13.00–17.00
        // aralıkları başlangıç/bitiş sınırında ortak dakika paylaşmadığından kabul edilir.
        var ortusuyor = veteriner.MusaitlikAraliklari
            .Where(m => m.Gun == gun)
            .Any(mevcut => baslangicSaati < mevcut.BitisSaati && mevcut.BaslangicSaati < bitisSaati);

        if (ortusuyor)
        {
            return IslemSonucu<VeterinerMusaitlik>.CakismaHatasi(
                $"{GunYardimcisi.TurkceGunAdi(gun)} günü için girilen aralık bu hekimin mevcut bir çalışma aralığıyla örtüşüyor.",
                "BaslangicSaati");
        }

        var yeniMusaitlik = new VeterinerMusaitlik
        {
            VeterinerId = veterinerId,
            Gun = gun,
            BaslangicSaati = baslangicSaati,
            BitisSaati = bitisSaati
        };

        _baglam.VeterinerMusaitlikleri.Add(yeniMusaitlik);
        await _baglam.SaveChangesAsync(iptal);

        return IslemSonucu<VeterinerMusaitlik>.Tamam(yeniMusaitlik);
    }

    /// <inheritdoc />
    public async Task<IslemSonucu> MusaitlikSilAsync(
        int veterinerId,
        int aralikId,
        CancellationToken iptal = default)
    {
        if (!_oturumServisi.OturumAcikMi || !_oturumServisi.RolundeMi(Roller.Admin))
        {
            return IslemSonucu.YetkisizIslem("Hekim müsaitlik saatlerini yalnızca Admin rolündeki kullanıcılar silebilir.");
        }

        var aralik = await _baglam.VeterinerMusaitlikleri
            .FirstOrDefaultAsync(m => m.Id == aralikId && m.VeterinerId == veterinerId, iptal);

        if (aralik is null)
        {
            return IslemSonucu.BulunamadiIslem("Silinmek istenen müsaitlik aralığı bulunamadı.");
        }

        _baglam.VeterinerMusaitlikleri.Remove(aralik);
        await _baglam.SaveChangesAsync(iptal);

        return IslemSonucu.Tamam();
    }

    private async Task<List<int>> GecerliHizmetIdleriniCozAsync(
        int klinikId,
        IReadOnlyList<int> seciliHizmetIdleri,
        CancellationToken iptal)
    {
        if (seciliHizmetIdleri.Count == 0)
        {
            return [];
        }

        var adayIdler = seciliHizmetIdleri.Distinct().ToList();
        return await _baglam.Hizmetler
            .Where(h => h.KlinikId == klinikId && adayIdler.Contains(h.Id))
            .Select(h => h.Id)
            .ToListAsync(iptal);
    }

    private async Task<List<int>> UzmanlikIdleriniCozVeOlusturAsync(
        IReadOnlyList<int> seciliUzmanlikIdleri,
        string? yeniUzmanliklarMetni,
        CancellationToken iptal)
    {
        var mevcutUzmanliklar = await _baglam.Uzmanliklar.ToListAsync(iptal);
        var gecerliIdSet = mevcutUzmanliklar.Select(u => u.Id).ToHashSet();
        var sonucIdleri = seciliUzmanlikIdleri
            .Where(gecerliIdSet.Contains)
            .Distinct()
            .ToList();

        if (!string.IsNullOrWhiteSpace(yeniUzmanliklarMetni))
        {
            var turkceKarsilastirici = StringComparer.Create(ParaBirimiDonusturucu.TurkceKultur, ignoreCase: true);
            var yeniAdlar = yeniUzmanliklarMetni
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(ad => ad.Length >= 2 && ad.Length <= 100)
                .Distinct(turkceKarsilastirici)
                .ToList();

            var yeniEklenenler = new List<Uzmanlik>();
            foreach (var yeniAd in yeniAdlar)
            {
                var varOlan = mevcutUzmanliklar.FirstOrDefault(u => turkceKarsilastirici.Equals(u.Ad, yeniAd));
                if (varOlan is not null)
                {
                    if (!sonucIdleri.Contains(varOlan.Id))
                    {
                        sonucIdleri.Add(varOlan.Id);
                    }
                }
                else
                {
                    var yeniUzmanlik = new Uzmanlik { Ad = yeniAd };
                    _baglam.Uzmanliklar.Add(yeniUzmanlik);
                    mevcutUzmanliklar.Add(yeniUzmanlik);
                    yeniEklenenler.Add(yeniUzmanlik);
                }
            }

            if (yeniEklenenler.Count > 0)
            {
                await _baglam.SaveChangesAsync(iptal);
                foreach (var eklenen in yeniEklenenler)
                {
                    if (!sonucIdleri.Contains(eklenen.Id))
                    {
                        sonucIdleri.Add(eklenen.Id);
                    }
                }
            }
        }

        return sonucIdleri;
    }
}
