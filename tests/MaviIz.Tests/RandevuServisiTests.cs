using System.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

namespace MaviIz.Tests;

/// <summary>
/// Ortak <see cref="RandevuServisi"/> için iki ayrı SQLite bağlantısı arasında eşzamanlı
/// yazma kilidi (<c>BEGIN IMMEDIATE</c>) davranışını, fiyat/süre anlık kopyalamasını,
/// bekleyen randevunun kendi saatinde düzenlenip silinmesini, sahiplik izolasyonunu ve
/// doluluk/geçersiz girdi/bulunamayan kayıt sonuç ayrımlarını sınar.
/// </summary>
public class RandevuServisiTests
{
    private static readonly DateOnly PazartesiTarihi = new(2026, 12, 7);

    private sealed class SabitZamanSaglayici : TimeProvider
    {
        private readonly DateTimeOffset _sabitUtc;

        public SabitZamanSaglayici(DateTimeOffset sabitUtc)
        {
            _sabitUtc = sabitUtc;
        }

        public override DateTimeOffset GetUtcNow() => _sabitUtc;
    }

    private sealed class SahteOturumServisi : IOturumKullaniciServisi
    {
        private readonly string? _rol;

        public SahteOturumServisi(bool oturumAcikMi, string? kullaniciId, string? rol)
        {
            OturumAcikMi = oturumAcikMi;
            KullaniciId = kullaniciId;
            _rol = rol;
        }

        public bool OturumAcikMi { get; }
        public string? KullaniciId { get; }
        public string? Eposta => OturumAcikMi ? "uye@maviiz.local" : null;
        public string ZorunluKullaniciIdGetir() => KullaniciId ?? throw new UnauthorizedAccessException();
        public bool RolundeMi(string rolAdi) => OturumAcikMi && _rol == rolAdi;
    }

    private sealed class GercekSqliteRandevuOrtami : IAsyncDisposable
    {
        public string DosyaYolu { get; } =
            Path.Combine(Path.GetTempPath(), $"maviiz_randevu_test_{Guid.NewGuid():N}.db");

        public IKlinikSaatServisi SaatServisi { get; }
        public DbContextOptions<ApplicationDbContext> Secenekler { get; }

        public string Uye1Id { get; private set; } = string.Empty;
        public string Uye2Id { get; private set; } = string.Empty;
        public int CakilId { get; private set; }
        public int ZeytinId { get; private set; }
        public int Uye2CakilId { get; private set; }
        public int MuayeneId { get; private set; }
        public int AsiId { get; private set; }
        public int Hekim1Id { get; private set; }
        public int Hekim2Id { get; private set; }

        private GercekSqliteRandevuOrtami(DateTimeOffset sabitUtcSimdi)
        {
            SaatServisi = new KlinikSaatServisi(new SabitZamanSaglayici(sabitUtcSimdi));
            Secenekler = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite($"Data Source={DosyaYolu}")
                .Options;
        }

        public static async Task<GercekSqliteRandevuOrtami> OlusturAsync(DateTimeOffset sabitUtcSimdi)
        {
            var ortam = new GercekSqliteRandevuOrtami(sabitUtcSimdi);
            await using var baglam = new ApplicationDbContext(ortam.Secenekler);
            await baglam.Database.MigrateAsync();
            await ortam.TemelVeriYukleAsync(baglam);
            return ortam;
        }

        public ApplicationDbContext YeniBaglamOlustur() => new(Secenekler);

        public (ApplicationDbContext Baglam, RandevuServisi Servis) ServisVeBaglamAc(
            string kullaniciId,
            string rol = Roller.Uye,
            bool oturumAcikMi = true)
        {
            var baglam = YeniBaglamOlustur();
            var uygunluk = new RandevuUygunlukServisi(baglam, SaatServisi);
            var oturum = new SahteOturumServisi(oturumAcikMi, kullaniciId, rol);
            var servis = new RandevuServisi(baglam, oturum, SaatServisi, uygunluk);
            return (baglam, servis);
        }

        private async Task TemelVeriYukleAsync(ApplicationDbContext baglam)
        {
            var klinik = new Klinik { Ad = "Mavi İz Veteriner Kliniği", SaatDilimi = "Europe/Istanbul" };
            var sabah = new KlinikCalismaAraligi
            {
                Klinik = klinik,
                Gun = DayOfWeek.Monday,
                BaslangicSaati = new TimeOnly(9, 0),
                BitisSaati = new TimeOnly(12, 0)
            };
            var ogledenSonra = new KlinikCalismaAraligi
            {
                Klinik = klinik,
                Gun = DayOfWeek.Monday,
                BaslangicSaati = new TimeOnly(13, 0),
                BitisSaati = new TimeOnly(17, 0)
            };

            var muayene = new Hizmet
            {
                Klinik = klinik,
                Ad = "Genel Muayene",
                SureDakika = 30,
                UcretKurus = 60_000,
                AktifMi = true
            };
            var asi = new Hizmet
            {
                Klinik = klinik,
                Ad = "Aşı Uygulaması",
                SureDakika = 15,
                UcretKurus = 35_000,
                AktifMi = true
            };

            var hekimKullanici1 = new UygulamaKullanicisi
            {
                UserName = "elif@maviiz.local",
                Email = "elif@maviiz.local",
                AdSoyad = "Dr. Elif Demir"
            };
            var hekimKullanici2 = new UygulamaKullanicisi
            {
                UserName = "mert@maviiz.local",
                Email = "mert@maviiz.local",
                AdSoyad = "Dr. Mert Yılmaz"
            };
            var uye1 = new UygulamaKullanicisi
            {
                UserName = "ayse@maviiz.local",
                Email = "ayse@maviiz.local",
                AdSoyad = "Ayşe Kaya"
            };
            var uye2 = new UygulamaKullanicisi
            {
                UserName = "kerem@maviiz.local",
                Email = "kerem@maviiz.local",
                AdSoyad = "Kerem Aydın"
            };

            var hekim1 = new Veteriner
            {
                Klinik = klinik,
                Kullanici = hekimKullanici1,
                AdSoyad = "Dr. Elif Demir",
                Unvan = "Uzman Vet. Hek."
            };
            var hekim2 = new Veteriner
            {
                Klinik = klinik,
                Kullanici = hekimKullanici2,
                AdSoyad = "Dr. Mert Yılmaz",
                Unvan = "Vet. Hek."
            };

            var cakil = new EvcilHayvan
            {
                Sahip = uye1,
                Ad = "Çakıl",
                Tur = "Kedi",
                Irk = "Tekir",
                DogumTarihi = new DateOnly(2023, 5, 14),
                KiloKg = 4.5m
            };
            var zeytin = new EvcilHayvan
            {
                Sahip = uye1,
                Ad = "Zeytin",
                Tur = "Köpek",
                Irk = "Golden Retriever",
                DogumTarihi = new DateOnly(2021, 9, 20),
                KiloKg = 24m
            };
            var uye2Cakil = new EvcilHayvan
            {
                Sahip = uye2,
                Ad = "Çakıl",
                Tur = "Kedi",
                Irk = "British Shorthair",
                DogumTarihi = new DateOnly(2024, 2, 10),
                KiloKg = 3.8m
            };

            baglam.AddRange(
                klinik,
                sabah,
                ogledenSonra,
                muayene,
                asi,
                hekimKullanici1,
                hekimKullanici2,
                uye1,
                uye2,
                hekim1,
                hekim2,
                new VeterinerHizmet { Veteriner = hekim1, Hizmet = muayene },
                new VeterinerHizmet { Veteriner = hekim1, Hizmet = asi },
                new VeterinerHizmet { Veteriner = hekim2, Hizmet = muayene },
                new VeterinerMusaitlik
                {
                    Veteriner = hekim1,
                    Gun = DayOfWeek.Monday,
                    BaslangicSaati = new TimeOnly(9, 0),
                    BitisSaati = new TimeOnly(17, 0)
                },
                new VeterinerMusaitlik
                {
                    Veteriner = hekim2,
                    Gun = DayOfWeek.Monday,
                    BaslangicSaati = new TimeOnly(10, 0),
                    BitisSaati = new TimeOnly(15, 0)
                },
                cakil,
                zeytin,
                uye2Cakil);

            await baglam.SaveChangesAsync();

            Uye1Id = uye1.Id;
            Uye2Id = uye2.Id;
            CakilId = cakil.Id;
            ZeytinId = zeytin.Id;
            Uye2CakilId = uye2Cakil.Id;
            MuayeneId = muayene.Id;
            AsiId = asi.Id;
            Hekim1Id = hekim1.Id;
            Hekim2Id = hekim2.Id;
        }

        public ValueTask DisposeAsync()
        {
            SqliteConnection.ClearAllPools();
            foreach (var ek in new[] { "", "-wal", "-shm" })
            {
                var yol = DosyaYolu + ek;
                if (File.Exists(yol))
                {
                    File.Delete(yol);
                }
            }

            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task EszamanliIkiBaglanti_OrtusanRandevuIsteklerinde_YalnizBiriKaydedilir_DigeriCakismaAlir()
    {
        // Düzenle: İki ayrı SQLite bağlantısı aynı hekim ve aynı 30 dk hizmet için örtüşen
        // (farklı başlangıçlı: 10.00–10.30 ve 10.15–10.45, ayrıca 13.30–14.00 ve 13.15–13.45) istek gönderir.
        await using var ortam = await GercekSqliteRandevuOrtami.OlusturAsync(
            new DateTimeOffset(2026, 12, 7, 5, 0, 0, TimeSpan.Zero));

        // Çalıştır 1: 10.00–10.30 ve 10.15–10.45 eşzamanlı yarışı
        var (baglam1, servis1) = ortam.ServisVeBaglamAc(ortam.Uye1Id);
        var (baglam2, servis2) = ortam.ServisVeBaglamAc(ortam.Uye2Id);
        await using (baglam1)
        await using (baglam2)
        {
            using var bariyer1 = new Barrier(2);

            var gorev1 = Task.Run(async () =>
            {
                bariyer1.SignalAndWait();
                return await servis1.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                    ortam.CakilId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(10, 0)));
            });

            var gorev2 = Task.Run(async () =>
            {
                bariyer1.SignalAndWait();
                return await servis2.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                    ortam.Uye2CakilId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(10, 15)));
            });

            var sonuclar1 = await Task.WhenAll(gorev1, gorev2);

            // Doğrula 1: Yalnız biri Bekliyor olarak kaydedilir, diğeri anlaşılır Cakisma sonucu alır.
            var basarili1 = Assert.Single(sonuclar1, s => s.BasariliMi);
            var cakisan1 = Assert.Single(sonuclar1, s => !s.BasariliMi);

            Assert.Equal(RandevuDurumu.Bekliyor, basarili1.Veri!.Durum);
            Assert.Equal(IslemDurumu.Cakisma, cakisan1.Durum);
            Assert.Contains("çakışmaktadır", cakisan1.HataMesaji);
        }

        // Çalıştır 2: Ters yönlü farklı başlangıçlı örtüşme (13.30–14.00 ve 13.15–13.45)
        var (baglam3, servis3) = ortam.ServisVeBaglamAc(ortam.Uye1Id);
        var (baglam4, servis4) = ortam.ServisVeBaglamAc(ortam.Uye2Id);
        await using (baglam3)
        await using (baglam4)
        {
            using var bariyer2 = new Barrier(2);

            var gorev3 = Task.Run(async () =>
            {
                bariyer2.SignalAndWait();
                return await servis3.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                    ortam.ZeytinId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(13, 30)));
            });

            var gorev4 = Task.Run(async () =>
            {
                bariyer2.SignalAndWait();
                return await servis4.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                    ortam.Uye2CakilId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(13, 15)));
            });

            var sonuclar2 = await Task.WhenAll(gorev3, gorev4);

            Assert.Single(sonuclar2, s => s.BasariliMi);
            var cakisan2 = Assert.Single(sonuclar2, s => !s.BasariliMi);
            Assert.Equal(IslemDurumu.Cakisma, cakisan2.Durum);
        }

        // Doğrula 3: Veritabanında her iki pencereden de yalnızca birer satır (toplam 2) bulunur.
        await using var kontrolBaglam = ortam.YeniBaglamOlustur();
        Assert.Equal(2, await kontrolBaglam.Randevular.CountAsync());
    }

    [Fact]
    public async Task YazmaKilidi_IkinciIstegiBirinciCommitEdeneKadarBekletir_VeYeniKaydiGorerekCakismaDoner()
    {
        // Düzenle: 1. bağlantı doğrudan BEGIN IMMEDIATE kilidini alır; 2. bağlantı 10.15 için bekler.
        await using var ortam = await GercekSqliteRandevuOrtami.OlusturAsync(
            new DateTimeOffset(2026, 12, 7, 5, 0, 0, TimeSpan.Zero));

        await using var kilitleyenBaglam = ortam.YeniBaglamOlustur();
        await kilitleyenBaglam.Database.OpenConnectionAsync();
        var sqliteBaglanti = (SqliteConnection)kilitleyenBaglam.Database.GetDbConnection();
        await using var acikYazmaKilidi = sqliteBaglanti.BeginTransaction(IsolationLevel.Serializable, deferred: false);
        await kilitleyenBaglam.Database.UseTransactionAsync(acikYazmaKilidi);

        var (bekleyenBaglam, bekleyenServis) = ortam.ServisVeBaglamAc(ortam.Uye2Id);
        await using (bekleyenBaglam)
        {
            // Çalıştır: 2. bağlantı henüz boş olan 10.15–10.45 için RandevuOlusturAsync başlatır.
            var ikinciGorev = Task.Run(() => bekleyenServis.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                ortam.Uye2CakilId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(10, 15))));

            await Task.Delay(180);

            // Doğrula 1: Yazma kilidi tutulduğu sürece 2. istek kendi uygunluk sorgusuna bile geçmeden bekler.
            Assert.False(ikinciGorev.IsCompleted);

            // 1. bağlantı 10.00–10.30 randevusunu yazar ve commit eder.
            var baslangicUtc = ortam.SaatServisi.YereldenUtcYeCevir(PazartesiTarihi, new TimeOnly(10, 0));
            kilitleyenBaglam.Randevular.Add(new Randevu
            {
                EvcilHayvanId = ortam.CakilId,
                HizmetId = ortam.MuayeneId,
                VeterinerId = ortam.Hekim1Id,
                BaslangicUtc = baslangicUtc,
                BitisUtc = baslangicUtc.AddMinutes(30),
                Durum = RandevuDurumu.Bekliyor,
                GecerliSureDakika = 30,
                GecerliUcretKurus = 60_000,
                OlusturmaTarihiUtc = ortam.SaatServisi.SimdiUtc
            });
            await kilitleyenBaglam.SaveChangesAsync();
            await acikYazmaKilidi.CommitAsync();

            // Doğrula 2: Kilit açılınca 2. bağlantı 1. bağlantının yeni yazdığı satırı görür ve Çakışma döner.
            var ikinciSonuc = await ikinciGorev;
            Assert.Equal(IslemDurumu.Cakisma, ikinciSonuc.Durum);
        }
    }

    [Fact]
    public async Task HizmetFiyatiVeSuresiSonradanDegisseDe_OncekiRandevununUcretiVeSuresiAyniKalir()
    {
        // Düzenle: Genel Muayene 30 dk / 600 TL iken Çakıl için 10.00 randevusu oluşturulur.
        await using var ortam = await GercekSqliteRandevuOrtami.OlusturAsync(
            new DateTimeOffset(2026, 12, 7, 5, 0, 0, TimeSpan.Zero));
        var (baglam, servis) = ortam.ServisVeBaglamAc(ortam.Uye1Id);
        await using (baglam)
        {
            var ilkSonuc = await servis.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                ortam.CakilId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(10, 0)));
            Assert.True(ilkSonuc.BasariliMi);
            Assert.Equal(30, ilkSonuc.Veri!.GecerliSureDakika);
            Assert.Equal(60_000, ilkSonuc.Veri.GecerliUcretKurus);
            Assert.Equal(new TimeOnly(10, 30), ilkSonuc.Veri.BitisSaati);

            // Çalıştır: Admin sonradan Genel Muayene süresini 45 dk, ücretini 750 TL (75.000 kuruş) yapar.
            await using (var adminBaglam = ortam.YeniBaglamOlustur())
            {
                var hizmet = await adminBaglam.Hizmetler.SingleAsync(h => h.Id == ortam.MuayeneId);
                hizmet.SureDakika = 45;
                hizmet.UcretKurus = 75_000;
                await adminBaglam.SaveChangesAsync();
            }

            // Doğrula: Önceki randevu eski 30 dk / 60.000 kuruş değerini korur; yeni randevu 45 dk / 75.000 kuruş alır.
            var oncekiOkuma = await servis.UyeninRandevuDetayiniGetirAsync(ilkSonuc.Veri.Id);
            Assert.True(oncekiOkuma.BasariliMi);
            Assert.Equal(30, oncekiOkuma.Veri!.GecerliSureDakika);
            Assert.Equal(60_000, oncekiOkuma.Veri.GecerliUcretKurus);
            Assert.Equal(new TimeOnly(10, 30), oncekiOkuma.Veri.BitisSaati);

            var yeniSonuc = await servis.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                ortam.ZeytinId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(11, 0)));
            Assert.True(yeniSonuc.BasariliMi);
            Assert.Equal(45, yeniSonuc.Veri!.GecerliSureDakika);
            Assert.Equal(75_000, yeniSonuc.Veri.GecerliUcretKurus);
            Assert.Equal(new TimeOnly(11, 45), yeniSonuc.Veri.BitisSaati);
        }
    }

    [Fact]
    public async Task BekleyenRandevu_KendiSaatindeVeOrtusanYeniSaatteDuzenlenebilir_VeSilininceSaatSerbestKalir()
    {
        // Düzenle: 1. üye Çakıl için 10.00–10.30 randevusu açar.
        await using var ortam = await GercekSqliteRandevuOrtami.OlusturAsync(
            new DateTimeOffset(2026, 12, 7, 5, 0, 0, TimeSpan.Zero));
        var (baglam, servis) = ortam.ServisVeBaglamAc(ortam.Uye1Id);
        await using (baglam)
        {
            var olusturulan = await servis.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                ortam.CakilId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(10, 0)));
            Assert.True(olusturulan.BasariliMi);
            var randevuId = olusturulan.Veri!.Id;

            // Çalıştır 1: Aynı 10.00 saatinde hayvanı Zeytin olarak düzenleme kendi kaydıyla çakışmaz.
            var ayniSaatGuncel = await servis.BekleyenRandevuyuGuncelleAsync(new RandevuGuncellemeIstegi(
                randevuId, ortam.ZeytinId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(10, 0)));
            Assert.True(ayniSaatGuncel.BasariliMi);
            Assert.Equal(ortam.ZeytinId, ayniSaatGuncel.Veri!.EvcilHayvanId);

            // Çalıştır 2: Eski 10.00–10.30 ile örtüşen 10.15–10.45 saatine taşıma da kendisiyle çakışmaz.
            var ortusenSaatGuncel = await servis.BekleyenRandevuyuGuncelleAsync(new RandevuGuncellemeIstegi(
                randevuId, ortam.ZeytinId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(10, 15)));
            Assert.True(ortusenSaatGuncel.BasariliMi);
            Assert.Equal(new TimeOnly(10, 15), ortusenSaatGuncel.Veri!.BaslangicSaati);

            // Çalıştır 3: Başka bekleyen randevu (11.00–11.30) eklenince 10.45–11.15 denemesi çakışır.
            var ikinciRandevu = await servis.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                ortam.CakilId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(11, 0)));
            Assert.True(ikinciRandevu.BasariliMi);

            var cakisanTasima = await servis.BekleyenRandevuyuGuncelleAsync(new RandevuGuncellemeIstegi(
                randevuId, ortam.ZeytinId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(10, 45)));
            Assert.Equal(IslemDurumu.Cakisma, cakisanTasima.Durum);

            // Çalıştır 4: İlk bekleyen randevu silinince 10.15 yeniden alınabilir hale gelir.
            var silmeSonucu = await servis.BekleyenRandevuyuSilAsync(randevuId);
            Assert.True(silmeSonucu.BasariliMi);

            var yenidenAlim = await servis.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                ortam.CakilId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(10, 15)));
            Assert.True(yenidenAlim.BasariliMi);

            // Çalıştır 5: Onaylandi durumundaki randevu (yeni bir HTTP isteği kapsamı gibi) üye tarafından düzenlenemez ve silinemez.
            await using (var durumBaglam = ortam.YeniBaglamOlustur())
            {
                var kayit = await durumBaglam.Randevular.SingleAsync(r => r.Id == ikinciRandevu.Veri!.Id);
                kayit.Durum = RandevuDurumu.Onaylandi;
                await durumBaglam.SaveChangesAsync();
            }

            var (onaySonrasiBaglam, onaySonrasiServis) = ortam.ServisVeBaglamAc(ortam.Uye1Id);
            await using (onaySonrasiBaglam)
            {
                Assert.Equal(IslemDurumu.GecersizGirdi, (await onaySonrasiServis.BekleyenRandevuyuGuncelleAsync(
                    new RandevuGuncellemeIstegi(
                        ikinciRandevu.Veri!.Id, ortam.CakilId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(13, 0)))).Durum);
                Assert.Equal(IslemDurumu.GecersizGirdi, (await onaySonrasiServis.BekleyenRandevuyuSilAsync(ikinciRandevu.Veri!.Id)).Durum);
            }
        }
    }

    [Fact]
    public async Task Sahiplik_HekimHizmetEslesmesi_VeYetkiKontrolleri_DogruDurumKodlariDoner()
    {
        await using var ortam = await GercekSqliteRandevuOrtami.OlusturAsync(
            new DateTimeOffset(2026, 12, 7, 5, 0, 0, TimeSpan.Zero));

        var (baglam1, servis1) = ortam.ServisVeBaglamAc(ortam.Uye1Id);
        var (baglam2, servis2) = ortam.ServisVeBaglamAc(ortam.Uye2Id);
        var (baglamAnonim, servisAnonim) = ortam.ServisVeBaglamAc(string.Empty, Roller.Uye, oturumAcikMi: false);
        var (baglamAdmin, servisAdmin) = ortam.ServisVeBaglamAc("admin-id", Roller.Admin, oturumAcikMi: true);

        await using (baglam1)
        await using (baglam2)
        await using (baglamAnonim)
        await using (baglamAdmin)
        {
            var uye1Randevu = await servis1.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                ortam.CakilId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(10, 0)));
            Assert.True(uye1Randevu.BasariliMi);

            // 2. üye 1. üyenin hayvanıyla randevu açamaz ve 1. üyenin randevusunu okuyup/değiştirip/silemez.
            Assert.Equal(IslemDurumu.Bulunamadi, (await servis2.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                ortam.CakilId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(11, 0)))).Durum);
            Assert.Equal(IslemDurumu.Bulunamadi, (await servis2.UyeninRandevuDetayiniGetirAsync(uye1Randevu.Veri!.Id)).Durum);
            Assert.Equal(IslemDurumu.Bulunamadi, (await servis2.BekleyenRandevuyuGuncelleAsync(new RandevuGuncellemeIstegi(
                uye1Randevu.Veri.Id, ortam.Uye2CakilId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(11, 0)))).Durum);
            Assert.Equal(IslemDurumu.Bulunamadi, (await servis2.BekleyenRandevuyuSilAsync(uye1Randevu.Veri.Id)).Durum);
            Assert.Empty((await servis2.UyeninRandevulariniListeleAsync()).Veri!);

            // Aşı hizmetini vermeyen 2. hekim, kapanış taşması (16.45) ve olmayan hizmet/hekim ayrımı:
            Assert.Equal(IslemDurumu.GecersizGirdi, (await servis1.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                ortam.CakilId, ortam.AsiId, ortam.Hekim2Id, PazartesiTarihi, new TimeOnly(11, 0)))).Durum);
            Assert.Equal(IslemDurumu.GecersizGirdi, (await servis1.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                ortam.CakilId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(16, 45)))).Durum);
            Assert.Equal(IslemDurumu.Bulunamadi, (await servis1.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                ortam.CakilId, 99999, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(11, 0)))).Durum);
            Assert.Equal(IslemDurumu.Bulunamadi, (await servis1.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                ortam.CakilId, ortam.MuayeneId, 99999, PazartesiTarihi, new TimeOnly(11, 0)))).Durum);

            // Yetkisiz oturumlar:
            Assert.Equal(IslemDurumu.Yetkisiz, (await servisAnonim.UyeninRandevulariniListeleAsync()).Durum);
            Assert.Equal(IslemDurumu.Yetkisiz, (await servisAdmin.RandevuOlusturAsync(new RandevuOlusturmaIstegi(
                ortam.CakilId, ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(11, 0)))).Durum);
        }
    }
}
