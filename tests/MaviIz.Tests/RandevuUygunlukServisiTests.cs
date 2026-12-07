using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MaviIz.Web.Data;
using MaviIz.Web.Data.Entities;
using MaviIz.Web.Services;

namespace MaviIz.Tests;

/// <summary>
/// Gerçek SQLite veritabanı sağlayıcısı ve sabitlenmiş <see cref="TimeProvider"/> üzerinde
/// <see cref="RandevuUygunlukServisi"/> uygunluk kurallarını, 15 dakikalık başlangıç adımlarını,
/// hizmet süresine göre kapanış/öğle arası sınırlarını, sıkı aralık çakışmasını (<c>10.15</c> dolu,
/// <c>10.30</c> uygun), <c>Bekliyor</c>/<c>Onaylandi</c>/<c>Reddedildi</c> durumlarını ve
/// liste ile tekil kaydetme doğrulamasının aynı sınırları kullandığını sınar.
/// </summary>
public class RandevuUygunlukServisiTests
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

    private sealed class GercekSqliteOrtam : IAsyncDisposable
    {
        private readonly string _dosyaYolu =
            Path.Combine(Path.GetTempPath(), $"maviiz_uygunluk_test_{Guid.NewGuid():N}.db");

        public ApplicationDbContext Baglam { get; }
        public IKlinikSaatServisi SaatServisi { get; }
        public RandevuUygunlukServisi Servis { get; }

        public int MuayeneId { get; private set; }
        public int AsiId { get; private set; }
        public int PasifHizmetId { get; private set; }
        public int Hekim1Id { get; private set; }
        public int Hekim2Id { get; private set; }
        public int HayvanId { get; private set; }

        private GercekSqliteOrtam(ApplicationDbContext baglam, IKlinikSaatServisi saatServisi)
        {
            Baglam = baglam;
            SaatServisi = saatServisi;
            Servis = new RandevuUygunlukServisi(baglam, saatServisi);
        }

        public static async Task<GercekSqliteOrtam> OlusturVeHazirlaAsync(DateTimeOffset sabitUtcSimdi)
        {
            var ortamTemp = new GercekSqliteOrtam(null!, new KlinikSaatServisi(new SabitZamanSaglayici(sabitUtcSimdi)));
            var secenekler = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite($"Data Source={ortamTemp._dosyaYolu}")
                .Options;

            var baglam = new ApplicationDbContext(secenekler);
            await baglam.Database.MigrateAsync();

            var ortam = new GercekSqliteOrtam(baglam, ortamTemp.SaatServisi);
            await ortam.TemelKlinikVerisiniEkleAsync();
            return ortam;
        }

        private async Task TemelKlinikVerisiniEkleAsync()
        {
            // Klinik: Pazartesi 09.00–12.00 ve 13.00–17.00 açık (öğle arası 12.00–13.00; Salı kapalı).
            var klinik = new Klinik { Ad = "Mavi İz Veteriner Kliniği", SaatDilimi = "Europe/Istanbul" };
            var sabahAraligi = new KlinikCalismaAraligi
            {
                Klinik = klinik,
                Gun = DayOfWeek.Monday,
                BaslangicSaati = new TimeOnly(9, 0),
                BitisSaati = new TimeOnly(12, 0)
            };
            var ogledenSonraAraligi = new KlinikCalismaAraligi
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
            var pasifHizmet = new Hizmet
            {
                Klinik = klinik,
                Ad = "Eski Paket",
                SureDakika = 20,
                UcretKurus = 25_000,
                AktifMi = false
            };

            var kullanici1 = new UygulamaKullanicisi
            {
                UserName = "elif@maviiz.local",
                Email = "elif@maviiz.local",
                AdSoyad = "Dr. Elif Demir"
            };
            var kullanici2 = new UygulamaKullanicisi
            {
                UserName = "mert@maviiz.local",
                Email = "mert@maviiz.local",
                AdSoyad = "Dr. Mert Yılmaz"
            };
            var uyeKullanici = new UygulamaKullanicisi
            {
                UserName = "sahip@maviiz.local",
                Email = "sahip@maviiz.local",
                AdSoyad = "Ayşe Kaya"
            };

            // 1. Hekim: Hem Muayene hem Aşı verebilir, Pazartesi 09.00–17.00 müsait (öğle arası klinikten kesilir).
            var hekim1 = new Veteriner
            {
                Klinik = klinik,
                Kullanici = kullanici1,
                AdSoyad = "Dr. Elif Demir",
                Unvan = "Uzman Vet. Hek."
            };
            // 2. Hekim: Yalnız Genel Muayene verebilir, Pazartesi 10.00–15.00 müsait.
            var hekim2 = new Veteriner
            {
                Klinik = klinik,
                Kullanici = kullanici2,
                AdSoyad = "Dr. Mert Yılmaz",
                Unvan = "Vet. Hek."
            };

            var hayvan = new EvcilHayvan
            {
                Sahip = uyeKullanici,
                Ad = "Çakıl",
                Tur = "Kedi",
                Irk = "Tekir",
                DogumTarihi = new DateOnly(2023, 5, 14),
                KiloKg = 4.5m
            };

            Baglam.AddRange(
                klinik,
                sabahAraligi,
                ogledenSonraAraligi,
                muayene,
                asi,
                pasifHizmet,
                kullanici1,
                kullanici2,
                uyeKullanici,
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
                hayvan);

            await Baglam.SaveChangesAsync();

            MuayeneId = muayene.Id;
            AsiId = asi.Id;
            PasifHizmetId = pasifHizmet.Id;
            Hekim1Id = hekim1.Id;
            Hekim2Id = hekim2.Id;
            HayvanId = hayvan.Id;
        }

        public async Task<Randevu> RandevuEkleAsync(
            int veterinerId,
            int hizmetId,
            DateOnly tarih,
            TimeOnly baslangic,
            int sureDakika,
            RandevuDurumu durum)
        {
            var baslangicUtc = SaatServisi.YereldenUtcYeCevir(tarih, baslangic);
            var randevu = new Randevu
            {
                EvcilHayvanId = HayvanId,
                HizmetId = hizmetId,
                VeterinerId = veterinerId,
                BaslangicUtc = baslangicUtc,
                BitisUtc = baslangicUtc.AddMinutes(sureDakika),
                Durum = durum,
                GecerliSureDakika = sureDakika,
                GecerliUcretKurus = 60_000,
                OlusturmaTarihiUtc = SaatServisi.SimdiUtc
            };

            Baglam.Randevular.Add(randevu);
            await Baglam.SaveChangesAsync();
            return randevu;
        }

        public async ValueTask DisposeAsync()
        {
            if (Baglam is not null)
            {
                await Baglam.DisposeAsync();
            }

            SqliteConnection.ClearAllPools();
            foreach (var ek in new[] { "", "-wal", "-shm" })
            {
                var yol = _dosyaYolu + ek;
                if (File.Exists(yol))
                {
                    File.Delete(yol);
                }
            }
        }
    }

    [Fact]
    public async Task OtuzDakikalikRandevu_OnDaBasliyorsa_OnOnBesDolu_OnOtuzUygun_VeKapanistaOnAltiKirkBesReddedilir()
    {
        // Düzenle (Arrange):
        // Saat İstanbul 08:00 (UTC 05:00) olarak sabitlenir; 1. hekimde 10:00–10:30 onaylı randevu bulunur.
        await using var ortam = await GercekSqliteOrtam.OlusturVeHazirlaAsync(
            new DateTimeOffset(2026, 12, 7, 5, 0, 0, TimeSpan.Zero));
        await ortam.RandevuEkleAsync(
            ortam.Hekim1Id,
            ortam.MuayeneId,
            PazartesiTarihi,
            new TimeOnly(10, 0),
            30,
            RandevuDurumu.Onaylandi);

        // Çalıştır (Act):
        var muayeneSonucu = await ortam.Servis.UygunSaatleriHesaplaAsync(ortam.MuayeneId, PazartesiTarihi);
        var asiSonucu = await ortam.Servis.UygunSaatleriHesaplaAsync(ortam.AsiId, PazartesiTarihi);

        // Doğrula 1 — Genel Muayene (30 dk):
        Assert.True(muayeneSonucu.BasariliMi);
        Assert.Equal(2, muayeneSonucu.Veri!.Hekimler.Count);

        var hekim1Saatleri = muayeneSonucu.Veri.Hekimler.Single(h => h.VeterinerId == ortam.Hekim1Id)
            .UygunSaatler.Select(s => s.BaslangicSaati).ToHashSet();
        var hekim2Saatleri = muayeneSonucu.Veri.Hekimler.Single(h => h.VeterinerId == ortam.Hekim2Id)
            .UygunSaatler.Select(s => s.BaslangicSaati).ToHashSet();

        // 10.00–10.30 dolu iken 30 dk hizmet için: 09.30 uygun, 09.45/10.00/10.15 dolu, 10.30 uygun.
        Assert.Contains(new TimeOnly(9, 30), hekim1Saatleri);
        Assert.DoesNotContain(new TimeOnly(9, 45), hekim1Saatleri);
        Assert.DoesNotContain(new TimeOnly(10, 0), hekim1Saatleri);
        Assert.DoesNotContain(new TimeOnly(10, 15), hekim1Saatleri);
        Assert.Contains(new TimeOnly(10, 30), hekim1Saatleri);

        // Öğle arası (12.00–13.00) öncesi ve sonrası: 11.30 uygun, 11.45/12.00..12.45 yok, 13.00 uygun.
        Assert.Contains(new TimeOnly(11, 30), hekim1Saatleri);
        Assert.DoesNotContain(new TimeOnly(11, 45), hekim1Saatleri);
        Assert.DoesNotContain(new TimeOnly(12, 0), hekim1Saatleri);
        Assert.Contains(new TimeOnly(13, 0), hekim1Saatleri);

        // Kapanış 17.00: 16.30 uygun (16.30–17.00), 16.45 uygun değil (16.45–17.15 taşar).
        Assert.Contains(new TimeOnly(16, 30), hekim1Saatleri);
        Assert.DoesNotContain(new TimeOnly(16, 45), hekim1Saatleri);

        // 2. Hekim kesişimi (10.00–12.00 ve 13.00–15.00): 09.45 yok, 10.00 var, 14.30 var, 14.45 yok.
        Assert.DoesNotContain(new TimeOnly(9, 45), hekim2Saatleri);
        Assert.Contains(new TimeOnly(10, 0), hekim2Saatleri);
        Assert.Contains(new TimeOnly(14, 30), hekim2Saatleri);
        Assert.DoesNotContain(new TimeOnly(14, 45), hekim2Saatleri);

        // Doğrula 2 — Aşı Uygulaması (15 dk): hizmeti vermeyen 2. hekim LINQ ile elenir; 11.45 ve 16.45 sığar.
        Assert.True(asiSonucu.BasariliMi);
        var tekHekim = Assert.Single(asiSonucu.Veri!.Hekimler);
        Assert.Equal(ortam.Hekim1Id, tekHekim.VeterinerId);

        var asiSaatleri = tekHekim.UygunSaatler.Select(s => s.BaslangicSaati).ToHashSet();
        Assert.Contains(new TimeOnly(11, 45), asiSaatleri);
        Assert.Contains(new TimeOnly(16, 45), asiSaatleri);
    }

    [Fact]
    public async Task BekliyorVeOnaylandi_SaatiBloklar_ReddedildiYenidenKullanilabilir_VeHaricTutulanRandevuKendisiyleCakismaz()
    {
        // Düzenle (Arrange):
        await using var ortam = await GercekSqliteOrtam.OlusturVeHazirlaAsync(
            new DateTimeOffset(2026, 12, 7, 5, 0, 0, TimeSpan.Zero));
        var bekleyen = await ortam.RandevuEkleAsync(
            ortam.Hekim1Id, ortam.MuayeneId, PazartesiTarihi, new TimeOnly(9, 30), 30, RandevuDurumu.Bekliyor);
        await ortam.RandevuEkleAsync(
            ortam.Hekim1Id, ortam.MuayeneId, PazartesiTarihi, new TimeOnly(11, 0), 30, RandevuDurumu.Reddedildi);

        // Çalıştır (Act):
        var sonuc = await ortam.Servis.UygunSaatleriHesaplaAsync(ortam.MuayeneId, PazartesiTarihi);
        var kendisiHaricSonuc = await ortam.Servis.UygunSaatleriHesaplaAsync(
            ortam.MuayeneId,
            PazartesiTarihi,
            haricTutulacakRandevuId: bekleyen.Id);

        // Doğrula (Assert):
        var saatler = sonuc.Veri!.Hekimler.Single(h => h.VeterinerId == ortam.Hekim1Id)
            .UygunSaatler.Select(s => s.BaslangicSaati).ToHashSet();

        // Bekliyor randevu (09.30–10.00): 09.15/09.30/09.45'i engeller, 09.00 ve 10.00'a izin verir.
        Assert.Contains(new TimeOnly(9, 0), saatler);
        Assert.DoesNotContain(new TimeOnly(9, 15), saatler);
        Assert.DoesNotContain(new TimeOnly(9, 30), saatler);
        Assert.DoesNotContain(new TimeOnly(9, 45), saatler);
        Assert.Contains(new TimeOnly(10, 0), saatler);

        // Reddedildi randevu (11.00–11.30): saati yeniden açar (11.00 ve 11.15 uygundur).
        Assert.Contains(new TimeOnly(11, 0), saatler);
        Assert.Contains(new TimeOnly(11, 15), saatler);

        // Düzenleme sırasında kendi randevusu hariç tutulursa 09.30 tekrar uygun olur.
        var haricSaatler = kendisiHaricSonuc.Veri!.Hekimler.Single(h => h.VeterinerId == ortam.Hekim1Id)
            .UygunSaatler.Select(s => s.BaslangicSaati).ToHashSet();
        Assert.Contains(new TimeOnly(9, 30), haricSaatler);
    }

    [Fact]
    public async Task GecmisSaatlerVeKapaliGun_SabitSaateGoreElenir()
    {
        // Düzenle (Arrange): Saat İstanbul 10:15 (UTC 07:15) olarak sabitlenir.
        await using var ortam = await GercekSqliteOrtam.OlusturVeHazirlaAsync(
            new DateTimeOffset(2026, 12, 7, 7, 15, 0, TimeSpan.Zero));

        // Çalıştır (Act):
        var bugunSonuc = await ortam.Servis.UygunSaatleriHesaplaAsync(ortam.MuayeneId, PazartesiTarihi);
        var dunSonuc = await ortam.Servis.UygunSaatleriHesaplaAsync(ortam.MuayeneId, PazartesiTarihi.AddDays(-1));
        var saliSonuc = await ortam.Servis.UygunSaatleriHesaplaAsync(ortam.MuayeneId, PazartesiTarihi.AddDays(1));
        var gecmisSaatKayit = await ortam.Servis.RandevuZamaniUygunMuAsync(
            ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(10, 15));
        var kapaliGunKayit = await ortam.Servis.RandevuZamaniUygunMuAsync(
            ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi.AddDays(1), new TimeOnly(10, 0));

        // Doğrula (Assert):
        var hekim1Saatleri = bugunSonuc.Veri!.Hekimler.Single(h => h.VeterinerId == ortam.Hekim1Id)
            .UygunSaatler.Select(s => s.BaslangicSaati).ToList();
        Assert.DoesNotContain(new TimeOnly(9, 0), hekim1Saatleri);
        Assert.DoesNotContain(new TimeOnly(10, 15), hekim1Saatleri);
        Assert.Equal(new TimeOnly(10, 30), hekim1Saatleri[0]);

        Assert.All(dunSonuc.Veri!.Hekimler, h => Assert.Empty(h.UygunSaatler));
        Assert.All(saliSonuc.Veri!.Hekimler, h => Assert.Empty(h.UygunSaatler));
        Assert.Equal(IslemDurumu.GecersizGirdi, gecmisSaatKayit.Durum);
        Assert.Equal(IslemDurumu.GecersizGirdi, kapaliGunKayit.Durum);
    }

    [Fact]
    public async Task UygunSaatListesiIle_KaydetmeAnindakiTekilDenetim_AyniSinirlariUygular()
    {
        // Düzenle (Arrange): Tüm 15 dakikalık adımlar boyunca iki metodun birebir örtüşmesini sınayalım.
        await using var ortam = await GercekSqliteOrtam.OlusturVeHazirlaAsync(
            new DateTimeOffset(2026, 12, 7, 5, 0, 0, TimeSpan.Zero));
        await ortam.RandevuEkleAsync(
            ortam.Hekim1Id, ortam.MuayeneId, PazartesiTarihi, new TimeOnly(10, 0), 30, RandevuDurumu.Onaylandi);

        var listeSonucu = await ortam.Servis.UygunSaatleriHesaplaAsync(ortam.MuayeneId, PazartesiTarihi);
        Assert.True(listeSonucu.BasariliMi);

        foreach (var hekim in listeSonucu.Veri!.Hekimler)
        {
            var listedekiBaslangiclar = hekim.UygunSaatler.Select(s => s.BaslangicSaati).ToHashSet();

            // Çalıştır & Doğrula: 08.00–17.45 arasındaki her 15 dakikalık adım iki tarafta da aynı sonucu vermeli.
            for (var saat = new TimeOnly(8, 0); saat <= new TimeOnly(17, 45); saat = saat.AddMinutes(15))
            {
                var tekilDenetim = await ortam.Servis.RandevuZamaniUygunMuAsync(
                    ortam.MuayeneId, hekim.VeterinerId, PazartesiTarihi, saat);

                Assert.Equal(listedekiBaslangiclar.Contains(saat), tekilDenetim.BasariliMi);
            }
        }

        // Özel durum kodlarını doğrula:
        var cakisan = await ortam.Servis.RandevuZamaniUygunMuAsync(
            ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(10, 15));
        var kapanisTasan = await ortam.Servis.RandevuZamaniUygunMuAsync(
            ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(16, 45));
        var adimDisi = await ortam.Servis.RandevuZamaniUygunMuAsync(
            ortam.MuayeneId, ortam.Hekim1Id, PazartesiTarihi, new TimeOnly(10, 35));
        var yetkisizHekim = await ortam.Servis.RandevuZamaniUygunMuAsync(
            ortam.AsiId, ortam.Hekim2Id, PazartesiTarihi, new TimeOnly(11, 0));

        Assert.Equal(IslemDurumu.Cakisma, cakisan.Durum);
        Assert.Equal(IslemDurumu.GecersizGirdi, kapanisTasan.Durum);
        Assert.Equal(IslemDurumu.GecersizGirdi, adimDisi.Durum);
        Assert.Equal(IslemDurumu.GecersizGirdi, yetkisizHekim.Durum);
    }

    [Fact]
    public async Task PasifVeyaOlmayanHizmet_DogruIslemDurumuDoner()
    {
        await using var ortam = await GercekSqliteOrtam.OlusturVeHazirlaAsync(
            new DateTimeOffset(2026, 12, 7, 5, 0, 0, TimeSpan.Zero));

        var olmayan = await ortam.Servis.UygunSaatleriHesaplaAsync(99999, PazartesiTarihi);
        var pasif = await ortam.Servis.UygunSaatleriHesaplaAsync(ortam.PasifHizmetId, PazartesiTarihi);

        Assert.Equal(IslemDurumu.Bulunamadi, olmayan.Durum);
        Assert.Equal(IslemDurumu.GecersizGirdi, pasif.Durum);
    }
}
