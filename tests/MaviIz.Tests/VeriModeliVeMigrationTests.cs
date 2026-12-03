using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Services;

namespace MaviIz.Tests;

/// <summary>
/// Boş bir SQLite dosyasına <c>IlkKlinikSemasi</c> migration'ının uygulandığını, ikinci migration
/// çalıştırmasında şemanın korunduğunu, tüm bire-bir/bire-çok/çoka-çok ilişkilerin, check kısıtlarının
/// ve geçmiş kayıtları koruyan silme kurallarının gerçek SQLite sağlayıcısı üzerinde çalıştığını doğrular.
/// </summary>
public class VeriModeliVeMigrationTests
{
    private static async Task<(string DosyaYolu, DbContextOptions<ApplicationDbContext> Secenekler)> GeciciSqliteHazirlaAsync()
    {
        var dosyaYolu = Path.Combine(Path.GetTempPath(), $"maviiz_test_{Guid.NewGuid():N}.db");
        var secenekler = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite($"Data Source={dosyaYolu}")
            .Options;

        await using var baglam = new ApplicationDbContext(secenekler);
        await baglam.Database.MigrateAsync();

        return (dosyaYolu, secenekler);
    }

    private static void GeciciDosyalariTemizle(string dosyaYolu)
    {
        SqliteConnection.ClearAllPools();
        foreach (var ek in new[] { "", "-wal", "-shm" })
        {
            var tamYol = dosyaYolu + ek;
            if (File.Exists(tamYol))
            {
                File.Delete(tamYol);
            }
        }
    }

    /// <summary>
    /// Tamamen boş bir SQLite dosyasında migration uygulandığında bekleyen migration kalmadığını
    /// ve aynı <c>MigrateAsync()</c> çağrısının ikinci kez çalıştırıldığında hatasız geçip şemayı
    /// değiştirmediğini doğrular.
    /// </summary>
    [Fact]
    public async Task BosSqliteDosyasi_MigrateAsyncIkinciCagrida_DegismemisSemayiKorur()
    {
        // Düzenle (Arrange):
        // Gerçek boş SQLite dosyası oluşturulur; ilk MigrateAsync() çağrısı şemayı kurar.
        var (dosyaYolu, secenekler) = await GeciciSqliteHazirlaAsync();
        try
        {
            // Çalıştır (Act):
            await using var baglam = new ApplicationDbContext(secenekler);
            var uygulananIlk = (await baglam.Database.GetAppliedMigrationsAsync()).ToList();

            // Şema zaten güncelken ikinci kez MigrateAsync() çalıştırılır.
            await baglam.Database.MigrateAsync();
            var bekleyen = (await baglam.Database.GetPendingMigrationsAsync()).ToList();
            var uygulananIkinci = (await baglam.Database.GetAppliedMigrationsAsync()).ToList();

            // Doğrula (Assert):
            Assert.Contains(uygulananIlk, m => m.EndsWith("_IlkKlinikSemasi", StringComparison.Ordinal));
            Assert.Empty(bekleyen);
            Assert.Equal(uygulananIlk, uygulananIkinci);
        }
        finally
        {
            GeciciDosyalariTemizle(dosyaYolu);
        }
    }

    /// <summary>
    /// Klinik, çalışma aralıkları, hizmet, 1:1 hekim hesabı, M:N uzmanlık/hizmet eşleşmeleri,
    /// 1:N üye-hayvan (Çakıl ve Zeytin), aşı, randevu ve 1:0..1 muayene notu ilişkilerinin gerçek
    /// SQLite üzerinde saklandığını; ayrıca hizmet ücreti sonradan arttığında mevcut randevunun
    /// ücretini ve UTC saat bilgisini koruduğunu doğrular.
    /// </summary>
    [Fact]
    public async Task IliskiselModel_VeriKaydetmeVeHizmetFiyatGuncellemesi_GecmisiKorur()
    {
        // Düzenle (Arrange):
        // Mavi İz demo örneğiyle uyumlu iki çalışma aralığı (öğle arası), Genel Muayene (30 dk / 600 TL),
        // üyenin Çakıl ve Zeytin hayvanları ile tamamlanmış bir randevu oluşturulur.
        var (dosyaYolu, secenekler) = await GeciciSqliteHazirlaAsync();
        var saatServisi = new KlinikSaatServisi();

        try
        {
            int hizmetId;
            int randevuId;

            await using (var yazmaBaglami = new ApplicationDbContext(secenekler))
            {
                var klinik = new Klinik
                {
                    Ad = "Mavi İz Veteriner Kliniği",
                    SaatDilimi = saatServisi.SaatDilimiKimligi,
                    CalismaAraliklari =
                    [
                        new KlinikCalismaAraligi
                        {
                            Gun = DayOfWeek.Monday,
                            BaslangicSaati = new TimeOnly(9, 0),
                            BitisSaati = new TimeOnly(12, 0)
                        },
                        new KlinikCalismaAraligi
                        {
                            Gun = DayOfWeek.Monday,
                            BaslangicSaati = new TimeOnly(13, 0),
                            BitisSaati = new TimeOnly(17, 0)
                        }
                    ]
                };

                var hekimKullanici = new UygulamaKullanicisi
                {
                    UserName = "hekim@maviiz.local",
                    Email = "hekim@maviiz.local",
                    AdSoyad = "Vet. Hek. Elif Demir"
                };

                var uyeKullanici = new UygulamaKullanicisi
                {
                    UserName = "uye@maviiz.local",
                    Email = "uye@maviiz.local",
                    AdSoyad = "Deniz Kaya"
                };

                var hizmet = new Hizmet
                {
                    Klinik = klinik,
                    Ad = "Genel Muayene",
                    SureDakika = 30,
                    UcretKurus = 60_000 // 600 TL
                };

                var uzmanlik = new Uzmanlik { Ad = "Küçük Hayvan" };

                var veteriner = new Veteriner
                {
                    Klinik = klinik,
                    Kullanici = hekimKullanici,
                    AdSoyad = "Vet. Hek. Elif Demir",
                    Unvan = "Uzman Veteriner Hekim"
                };

                var cakil = new EvcilHayvan
                {
                    Sahip = uyeKullanici,
                    Ad = "Çakıl",
                    Tur = "Kedi",
                    Irk = "Tekir",
                    DogumTarihi = new DateOnly(2023, 5, 10),
                    KiloKg = 4.5m
                };

                var zeytin = new EvcilHayvan
                {
                    Sahip = uyeKullanici,
                    Ad = "Zeytin",
                    Tur = "Köpek",
                    Irk = "Golden Retriever",
                    DogumTarihi = new DateOnly(2022, 3, 18),
                    KiloKg = 24.0m
                };

                var baslangicUtc = saatServisi.YereldenUtcYeCevir(
                    new DateOnly(2026, 12, 7),
                    new TimeOnly(10, 0));
                var bitisUtc = baslangicUtc.AddMinutes(hizmet.SureDakika);

                var randevu = new Randevu
                {
                    EvcilHayvan = cakil,
                    Hizmet = hizmet,
                    Veteriner = veteriner,
                    BaslangicUtc = baslangicUtc,
                    BitisUtc = bitisUtc,
                    Durum = RandevuDurumu.Tamamlandi,
                    GecerliSureDakika = hizmet.SureDakika,
                    GecerliUcretKurus = hizmet.UcretKurus,
                    OlusturmaTarihiUtc = baslangicUtc.AddDays(-1)
                };

                var muayeneNotu = new MuayeneNotu
                {
                    Randevu = randevu,
                    Icerik = "Genel muayene bulguları normal, kilo takibi dengeli.",
                    OlusturmaTarihiUtc = bitisUtc
                };

                var asiKaydi = new AsiKaydi
                {
                    EvcilHayvan = cakil,
                    Veteriner = veteriner,
                    AsiAdi = "Karma Aşı",
                    UygulamaTarihi = new DateOnly(2026, 11, 1),
                    SonrakiDozTarihi = new DateOnly(2026, 12, 15)
                };

                yazmaBaglami.AddRange(
                    klinik,
                    hekimKullanici,
                    uyeKullanici,
                    hizmet,
                    uzmanlik,
                    veteriner,
                    new VeterinerUzmanlik { Veteriner = veteriner, Uzmanlik = uzmanlik },
                    new VeterinerHizmet { Veteriner = veteriner, Hizmet = hizmet },
                    new VeterinerMusaitlik
                    {
                        Veteriner = veteriner,
                        Gun = DayOfWeek.Monday,
                        BaslangicSaati = new TimeOnly(9, 0),
                        BitisSaati = new TimeOnly(12, 0)
                    },
                    cakil,
                    zeytin,
                    randevu,
                    muayeneNotu,
                    asiKaydi);

                await yazmaBaglami.SaveChangesAsync();
                hizmetId = hizmet.Id;
                randevuId = randevu.Id;
            }

            // Çalıştır (Act):
            // Ertesi gün hizmet ücreti 600 TL'den 750 TL'ye (75.000 kuruş) çıkarılır;
            // ardından yeni bir DbContext ile önceki randevu ve ilişkili kayıtlar okunur.
            await using (var guncellemeBaglami = new ApplicationDbContext(secenekler))
            {
                var hizmet = await guncellemeBaglami.Hizmetler.SingleAsync(h => h.Id == hizmetId);
                hizmet.UcretKurus = 75_000;
                hizmet.SureDakika = 40;
                await guncellemeBaglami.SaveChangesAsync();
            }

            await using var okumaBaglami = new ApplicationDbContext(secenekler);
            var kayitliRandevu = await okumaBaglami.Randevular
                .Include(r => r.Hizmet)
                .Include(r => r.MuayeneNotu)
                .Include(r => r.EvcilHayvan)
                    .ThenInclude(h => h.Sahip)
                        .ThenInclude(s => s.EvcilHayvanlar)
                .Include(r => r.Veteriner)
                    .ThenInclude(v => v.VeterinerHizmetleri)
                .Include(r => r.Veteriner)
                    .ThenInclude(v => v.VeterinerUzmanliklari)
                .SingleAsync(r => r.Id == randevuId);

            // Doğrula (Assert):
            // Hizmet fiyatı 75.000 kuruşa yükselmiş olsa da randevu kaydındaki anlık ücret 60.000 kuruş,
            // süre 30 dakika ve UTC başlangıç/bitiş saatleri bozulmadan korunmalıdır.
            Assert.Equal(75_000, kayitliRandevu.Hizmet.UcretKurus);
            Assert.Equal(60_000, kayitliRandevu.GecerliUcretKurus);
            Assert.Equal(30, kayitliRandevu.GecerliSureDakika);
            Assert.Equal(DateTimeKind.Utc, kayitliRandevu.BaslangicUtc.Kind);
            Assert.Equal(new DateTime(2026, 12, 7, 7, 0, 0, DateTimeKind.Utc), kayitliRandevu.BaslangicUtc);
            Assert.Equal(2, kayitliRandevu.EvcilHayvan.Sahip.EvcilHayvanlar.Count);
            Assert.NotNull(kayitliRandevu.MuayeneNotu);
            Assert.Single(kayitliRandevu.Veteriner.VeterinerHizmetleri);
            Assert.Single(kayitliRandevu.Veteriner.VeterinerUzmanliklari);
        }
        finally
        {
            GeciciDosyalariTemizle(dosyaYolu);
        }
    }

    /// <summary>
    /// Geçmiş randevuya bağlı hizmetin/hayvanın silinmesinin <c>Restrict</c> kuralıyla engellendiğini,
    /// bir kullanıcıya ikinci veteriner profili veya bir randevuya ikinci muayene notu eklenemediğini
    /// ve negatif kilonun veritabanı check kısıtı tarafından reddedildiğini doğrular.
    /// </summary>
    [Fact]
    public async Task KisitlarVeSilmeKurallari_GecersizVeriVeGecmisSilmeyi_Reddeder()
    {
        // Düzenle (Arrange):
        var (dosyaYolu, secenekler) = await GeciciSqliteHazirlaAsync();

        try
        {
            int hizmetId;
            int randevuId;
            string hekimKullaniciId;
            string uyeKullaniciId;
            int klinikId;

            await using (var kurulumBaglami = new ApplicationDbContext(secenekler))
            {
                var klinik = new Klinik { Ad = "Mavi İz Veteriner Kliniği" };
                var hekimKullanici = new UygulamaKullanicisi
                {
                    UserName = "hekim2@maviiz.local",
                    Email = "hekim2@maviiz.local",
                    AdSoyad = "Vet. Hek. Mert Yılmaz"
                };
                var uyeKullanici = new UygulamaKullanicisi
                {
                    UserName = "uye2@maviiz.local",
                    Email = "uye2@maviiz.local",
                    AdSoyad = "Ayşe Yıldız"
                };
                var hizmet = new Hizmet { Klinik = klinik, Ad = "Aşı Uygulaması", SureDakika = 15, UcretKurus = 35_000 };
                var veteriner = new Veteriner { Klinik = klinik, Kullanici = hekimKullanici, AdSoyad = "Vet. Hek. Mert Yılmaz" };
                var hayvan = new EvcilHayvan
                {
                    Sahip = uyeKullanici,
                    Ad = "Çakıl",
                    Tur = "Kedi",
                    Irk = "Van Kedisi",
                    DogumTarihi = new DateOnly(2024, 1, 10),
                    KiloKg = 3.8m
                };
                var randevu = new Randevu
                {
                    EvcilHayvan = hayvan,
                    Hizmet = hizmet,
                    Veteriner = veteriner,
                    BaslangicUtc = new DateTime(2026, 12, 7, 7, 0, 0, DateTimeKind.Utc),
                    BitisUtc = new DateTime(2026, 12, 7, 7, 15, 0, DateTimeKind.Utc),
                    Durum = RandevuDurumu.Tamamlandi,
                    GecerliSureDakika = 15,
                    GecerliUcretKurus = 35_000,
                    OlusturmaTarihiUtc = new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc)
                };
                var not = new MuayeneNotu
                {
                    Randevu = randevu,
                    Icerik = "İlk muayene notu.",
                    OlusturmaTarihiUtc = new DateTime(2026, 12, 7, 7, 15, 0, DateTimeKind.Utc)
                };

                kurulumBaglami.AddRange(klinik, hekimKullanici, uyeKullanici, hizmet, veteriner, hayvan, randevu, not);
                await kurulumBaglami.SaveChangesAsync();

                klinikId = klinik.Id;
                hizmetId = hizmet.Id;
                randevuId = randevu.Id;
                hekimKullaniciId = hekimKullanici.Id;
                uyeKullaniciId = uyeKullanici.Id;
            }

            // Çalıştır & Doğrula 1: Geçmiş randevuda kullanılmış Hizmet silinemez (DeleteBehavior.Restrict).
            await using (var silmeBaglami = new ApplicationDbContext(secenekler))
            {
                var hizmet = await silmeBaglami.Hizmetler.SingleAsync(h => h.Id == hizmetId);
                silmeBaglami.Hizmetler.Remove(hizmet);
                await Assert.ThrowsAsync<DbUpdateException>(() => silmeBaglami.SaveChangesAsync());
            }

            // Çalıştır & Doğrula 2: Aynı Identity kullanıcısına ikinci veteriner profili eklenemez (1:0..1).
            await using (var ciftHekimBaglami = new ApplicationDbContext(secenekler))
            {
                ciftHekimBaglami.Veterinerler.Add(new Veteriner
                {
                    KlinikId = klinikId,
                    KullaniciId = hekimKullaniciId,
                    AdSoyad = "İkinci Profil Denemesi"
                });
                await Assert.ThrowsAsync<DbUpdateException>(() => ciftHekimBaglami.SaveChangesAsync());
            }

            // Çalıştır & Doğrula 3: Aynı randevuya ikinci muayene notu eklenemez (1:0..1).
            await using (var ciftNotBaglami = new ApplicationDbContext(secenekler))
            {
                ciftNotBaglami.MuayeneNotlari.Add(new MuayeneNotu
                {
                    RandevuId = randevuId,
                    Icerik = "İkinci not denemesi",
                    OlusturmaTarihiUtc = new DateTime(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc)
                });
                await Assert.ThrowsAsync<DbUpdateException>(() => ciftNotBaglami.SaveChangesAsync());
            }

            // Çalıştır & Doğrula 4: Negatif kilo SQLite check constraint (CAST(KiloKg AS REAL) > 0) ile reddedilir.
            await using (var negatifKiloBaglami = new ApplicationDbContext(secenekler))
            {
                negatifKiloBaglami.EvcilHayvanlar.Add(new EvcilHayvan
                {
                    SahipId = uyeKullaniciId,
                    Ad = "Hatalı Kayıt",
                    Tur = "Kedi",
                    Irk = "Tekir",
                    DogumTarihi = new DateOnly(2024, 1, 1),
                    KiloKg = -1.5m
                });
                await Assert.ThrowsAsync<DbUpdateException>(() => negatifKiloBaglami.SaveChangesAsync());
            }
        }
        finally
        {
            GeciciDosyalariTemizle(dosyaYolu);
        }
    }
}
