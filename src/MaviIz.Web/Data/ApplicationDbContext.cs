using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MaviIz.Web.Data.Entities;

namespace MaviIz.Web.Data;

/// <summary>
/// Mavi İz Veteriner Kliniği uygulamasının ASP.NET Core Identity tablolarını ve klinik iş varlıklarını
/// (klinik, çalışma saatleri, hizmet, veteriner, uzmanlık, evcil hayvan, aşı, randevu ve muayene notu)
/// tek bir ilişkisel SQLite veritabanı bağlamında yöneten EF Core <see cref="DbContext"/> sınıfı.
/// </summary>
/// <remarks>
/// EF Core tarafından üretilen <c>Data/Migrations/*</c> ve <c>ApplicationDbContextModelSnapshot.cs</c>
/// dosyaları Git deposunda tutulur; böylece boş SQLite veritabanı her makinede aynı tablo, anahtar,
/// check kısıtı ve dizinlerle yeniden kurulur. Yerel çalışma sırasındaki <c>*.db</c> dosyaları ise
/// yalnızca geliştirici ortamına ait olduğundan <c>.gitignore</c> ile dışlanır.
/// </remarks>
public class ApplicationDbContext : IdentityDbContext<UygulamaKullanicisi>
{
    /// <summary>
    /// Bağımlılık enjeksiyonu veya tasarım zamanı migration araçları tarafından sağlanan
    /// veritabanı seçenekleriyle bağlamı başlatır.
    /// </summary>
    /// <param name="options">SQLite bağlantı dizesi ve sağlayıcı yapılandırmasını taşıyan seçenekler.</param>
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    /// <summary>Klinik ana tanımları tablosu.</summary>
    public DbSet<Klinik> Klinikler => Set<Klinik>();

    /// <summary>Kliniğin haftalık açık çalışma zaman aralıkları tablosu.</summary>
    public DbSet<KlinikCalismaAraligi> KlinikCalismaAraliklari => Set<KlinikCalismaAraligi>();

    /// <summary>Klinikte sunulan hizmetler ve güncel süre/ücret tanımları tablosu.</summary>
    public DbSet<Hizmet> Hizmetler => Set<Hizmet>();

    /// <summary>Klinikte görev yapan veteriner hekim profilleri tablosu.</summary>
    public DbSet<Veteriner> Veterinerler => Set<Veteriner>();

    /// <summary>Veteriner uzmanlık alanları sözlük tablosu.</summary>
    public DbSet<Uzmanlik> Uzmanliklar => Set<Uzmanlik>();

    /// <summary>Veteriner hekimler ile uzmanlık alanları arasındaki çoka-çok eşleşme tablosu.</summary>
    public DbSet<VeterinerUzmanlik> VeterinerUzmanliklari => Set<VeterinerUzmanlik>();

    /// <summary>Veteriner hekimler ile verebildikleri hizmetler arasındaki çoka-çok eşleşme tablosu.</summary>
    public DbSet<VeterinerHizmet> VeterinerHizmetleri => Set<VeterinerHizmet>();

    /// <summary>Veteriner hekimlerin haftalık müsaitlik aralıkları tablosu.</summary>
    public DbSet<VeterinerMusaitlik> VeterinerMusaitlikleri => Set<VeterinerMusaitlik>();

    /// <summary>Üyelere ait kayıtlı evcil hayvanlar tablosu.</summary>
    public DbSet<EvcilHayvan> EvcilHayvanlar => Set<EvcilHayvan>();

    /// <summary>Evcil hayvanların geçmiş ve yaklaşan aşı kayıtları tablosu.</summary>
    public DbSet<AsiKaydi> AsiKayitlari => Set<AsiKaydi>();

    /// <summary>Randevu kayıtları tablosu (UTC başlangıç/bitiş, durum, anlık süre ve kuruş ücret).</summary>
    public DbSet<Randevu> Randevular => Set<Randevu>();

    /// <summary>Tamamlanan randevulara bağlı muayene notları tablosu.</summary>
    public DbSet<MuayeneNotu> MuayeneNotlari => Set<MuayeneNotu>();

    /// <summary>
    /// Tüm varlıkların birincil/yabancı anahtarlarını, UTC zaman dönüştürücülerini, SQLite check kısıtlarını,
    /// dizinlerini ve geçmiş kayıtları koruyan silme davranışlarını yapılandırır.
    /// </summary>
    /// <param name="builder">EF Core model oluşturucusu.</param>
    protected override void OnModelCreating(ModelBuilder builder)
    {
        // Identity varlıklarının (AspNetUsers, AspNetRoles vb.) varsayılan anahtar ve dizin
        // yapılandırmasını korumak için önce taban sınıf metodu çağrılır.
        base.OnModelCreating(builder);

        // SQLite tarih/saat değerlerini metin olarak sakladığından sorgudan okunan DateTime değerleri
        // varsayılan olarak DateTimeKind.Unspecified döner. Bu dönüştürücü, yazmada değerleri UTC'ye
        // çevirir; okumada ise Kind=Utc işaretini geri yükleyerek çift saat dönüşümü hatasını önler.
        var utcDateTimeDonusturucu = new ValueConverter<DateTime, DateTime>(
            v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
            v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        var nullableUtcDateTimeDonusturucu = new ValueConverter<DateTime?, DateTime?>(
            v => v.HasValue ? (v.Value.Kind == DateTimeKind.Utc ? v.Value : v.Value.ToUniversalTime()) : null,
            v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : null);

        // 1. Kullanıcı (Identity) temel alan uzunlukları
        builder.Entity<UygulamaKullanicisi>(entity =>
        {
            entity.Property(k => k.AdSoyad).IsRequired().HasMaxLength(120);
        });

        // 2. Klinik ve haftalık çalışma aralıkları (1:N)
        builder.Entity<Klinik>(entity =>
        {
            entity.Property(k => k.Ad).IsRequired().HasMaxLength(150);
            entity.Property(k => k.SaatDilimi).IsRequired().HasMaxLength(64).HasDefaultValue("Europe/Istanbul");
            entity.Property(k => k.Adres).HasMaxLength(300);
            entity.Property(k => k.Telefon).HasMaxLength(30);
        });

        builder.Entity<KlinikCalismaAraligi>(entity =>
        {
            entity.ToTable(t => t.HasCheckConstraint(
                "CK_KlinikCalismaAraligi_SaatSirasi",
                "BaslangicSaati < BitisSaati"));

            entity.HasIndex(a => new { a.KlinikId, a.Gun, a.BaslangicSaati });

            entity.HasOne(a => a.Klinik)
                .WithMany(k => k.CalismaAraliklari)
                .HasForeignKey(a => a.KlinikId)
                // Çalışma aralığı kliniğin tanım parçasıdır; klinik kaldırılırsa saat dilimi tanımları da temizlenir.
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 3. Hizmet tanımı (Klinik ile 1:N)
        builder.Entity<Hizmet>(entity =>
        {
            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Hizmet_SureDakikaPozitif", "SureDakika > 0");
                t.HasCheckConstraint("CK_Hizmet_UcretKurusSifirVeyaPozitif", "UcretKurus >= 0");
            });

            entity.Property(h => h.Ad).IsRequired().HasMaxLength(120);
            entity.Property(h => h.Aciklama).HasMaxLength(500);
            entity.Property(h => h.AktifMi).HasDefaultValue(true);

            entity.HasIndex(h => new { h.KlinikId, h.Ad }).IsUnique();

            entity.HasOne(h => h.Klinik)
                .WithMany(k => k.Hizmetler)
                .HasForeignKey(h => h.KlinikId)
                // Klinikte tanımlı hizmet varken klinik kaydının kazara silinmesini engeller.
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 4. Veteriner hekim profili (Klinik ile 1:N, UygulamaKullanicisi ile 1:0..1)
        builder.Entity<Veteriner>(entity =>
        {
            entity.Property(v => v.KullaniciId).IsRequired();
            entity.Property(v => v.AdSoyad).IsRequired().HasMaxLength(120);
            entity.Property(v => v.Unvan).HasMaxLength(80);
            entity.Property(v => v.Biyografi).HasMaxLength(500);

            // Bir Identity kullanıcı hesabına en fazla bir veteriner profili bağlanabilir (1:0..1).
            entity.HasIndex(v => v.KullaniciId).IsUnique();

            entity.HasOne(v => v.Klinik)
                .WithMany(k => k.Veterinerler)
                .HasForeignKey(v => v.KlinikId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(v => v.Kullanici)
                .WithOne(k => k.VeterinerProfili)
                .HasForeignKey<Veteriner>(v => v.KullaniciId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 5. Uzmanlık sözlüğü ve Veteriner-Uzmanlık (M:N)
        builder.Entity<Uzmanlik>(entity =>
        {
            entity.Property(u => u.Ad).IsRequired().HasMaxLength(100);
            entity.HasIndex(u => u.Ad).IsUnique();
        });

        builder.Entity<VeterinerUzmanlik>(entity =>
        {
            entity.HasKey(vu => new { vu.VeterinerId, vu.UzmanlikId });

            entity.HasOne(vu => vu.Veteriner)
                .WithMany(v => v.VeterinerUzmanliklari)
                .HasForeignKey(vu => vu.VeterinerId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(vu => vu.Uzmanlik)
                .WithMany(u => u.VeterinerUzmanliklari)
                .HasForeignKey(vu => vu.UzmanlikId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 6. Veteriner-Hizmet çoka-çok ilişkisi (M:N) ve Veteriner Müsaitlik (1:N)
        // KRİTİK KARAR — Sahip–Hayvan (1:N) ile Veteriner–Hizmet (M:N) ilişkileri neden farklıdır?
        // Evcil hayvan yalnız tek bir sahibine aittir; iki ayrı üyenin aynı fiziksel hayvan kaydını paylaşması
        // sahiplik izolasyonunu ve randevu gizliliğini bozar (ör. iki ayrı üyede "Çakıl" adlı kediler ayrı
        // EvcilHayvan satırlarıdır). Buna karşılık bir veteriner hekim birden fazla hizmeti (ör. Genel Muayene
        // ve Aşı Uygulaması) verebilir; aynı hizmet de birden fazla hekim tarafından sunulabilir.
        // Sınır örneği: M:N için ara tablo yerine Hizmet üzerine tek VeterinerId koyulsaydı, Genel Muayene
        // hizmetini klinikte aynı anda iki farklı hekimin sunması modellenemezdi.
        builder.Entity<VeterinerHizmet>(entity =>
        {
            entity.HasKey(vh => new { vh.VeterinerId, vh.HizmetId });

            entity.HasOne(vh => vh.Veteriner)
                .WithMany(v => v.VeterinerHizmetleri)
                .HasForeignKey(vh => vh.VeterinerId)
                // Kullanılmayan (randevusu bulunmayan) bir hekim silindiğinde yetkinlik eşleşmeleri de temizlenir.
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(vh => vh.Hizmet)
                .WithMany(h => h.VeterinerHizmetleri)
                .HasForeignKey(vh => vh.HizmetId)
                // Kullanılmayan bir hizmet silindiğinde hekim-hizmet eşleşmeleri de temizlenir; geçmiş randevu varsa
                // Randevu -> Hizmet üzerindeki Restrict kuralı silmeyi zaten engeller.
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VeterinerMusaitlik>(entity =>
        {
            entity.ToTable(t => t.HasCheckConstraint(
                "CK_VeterinerMusaitlik_SaatSirasi",
                "BaslangicSaati < BitisSaati"));

            entity.HasIndex(m => new { m.VeterinerId, m.Gun, m.BaslangicSaati });

            entity.HasOne(m => m.Veteriner)
                .WithMany(v => v.MusaitlikAraliklari)
                .HasForeignKey(m => m.VeterinerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // 7. Sahip–Evcil Hayvan ilişkisi (1:N)
        // Bir üye çok sayıda evcil hayvana sahip olabilir; bir evcil hayvan yalnız bir SahipId'ye bağlanır.
        // Dizin benzersiz (Unique) DEĞİLDİR; çünkü aynı üyenin aynı adda iki hayvanı veya iki farklı
        // üyenin "Çakıl" adlı iki ayrı kedisi bulunabilir.
        builder.Entity<EvcilHayvan>(entity =>
        {
            // SQLite EF Core'da decimal sütunları TEXT olarak sakladığı için düz "KiloKg > 0" karşılaştırması
            // metin sıralaması yüzünden hatalı sonuç verir; sayısal denetim için CAST(KiloKg AS REAL) gerekir.
            entity.ToTable(t => t.HasCheckConstraint(
                "CK_EvcilHayvan_KiloPozitif",
                "CAST(KiloKg AS REAL) > 0"));

            entity.Property(h => h.SahipId).IsRequired();
            entity.Property(h => h.Ad).IsRequired().HasMaxLength(80);
            entity.Property(h => h.Tur).IsRequired().HasMaxLength(60);
            entity.Property(h => h.Irk).IsRequired().HasMaxLength(80);
            entity.Property(h => h.KiloKg).HasPrecision(5, 2);
            entity.Property(h => h.FotografYolu).HasMaxLength(260);

            entity.HasIndex(h => new { h.SahipId, h.Ad });

            entity.HasOne(h => h.Sahip)
                .WithMany(k => k.EvcilHayvanlar)
                .HasForeignKey(h => h.SahipId)
                // Hayvanı bulunan bir kullanıcı hesabının hayvan kayıtlarını silmeden kaldırılmasını önler.
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 8. Aşı kayıtları (EvcilHayvan ile 1:N, Veteriner ile 1:N isteğe bağlı)
        builder.Entity<AsiKaydi>(entity =>
        {
            entity.ToTable(t => t.HasCheckConstraint(
                "CK_AsiKaydi_SonrakiDozTarihSirasi",
                "SonrakiDozTarihi IS NULL OR SonrakiDozTarihi > UygulamaTarihi"));

            entity.Property(a => a.AsiAdi).IsRequired().HasMaxLength(120);
            entity.Property(a => a.Notlar).HasMaxLength(500);

            entity.HasIndex(a => new { a.EvcilHayvanId, a.SonrakiDozTarihi });
            entity.HasIndex(a => new { a.EvcilHayvanId, a.UygulamaTarihi });

            entity.HasOne(a => a.EvcilHayvan)
                .WithMany(h => h.AsiKayitlari)
                .HasForeignKey(a => a.EvcilHayvanId)
                // Aşı geçmişi tıbbi kayıt olduğundan geçmişi olan hayvanın silinmesini engeller.
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(a => a.Veteriner)
                .WithMany(v => v.AsiKayitlari)
                .HasForeignKey(a => a.VeterinerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 9. Randevu kayıtları (EvcilHayvan, Hizmet ve Veteriner ile 1:N)
        builder.Entity<Randevu>(entity =>
        {
            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Randevu_ZamanSirasi", "BitisUtc > BaslangicUtc");
                t.HasCheckConstraint("CK_Randevu_GecerliSurePozitif", "GecerliSureDakika > 0");
                t.HasCheckConstraint("CK_Randevu_GecerliUcretSifirVeyaPozitif", "GecerliUcretKurus >= 0");
            });

            entity.Property(r => r.BaslangicUtc).HasConversion(utcDateTimeDonusturucu);
            entity.Property(r => r.BitisUtc).HasConversion(utcDateTimeDonusturucu);
            entity.Property(r => r.OlusturmaTarihiUtc).HasConversion(utcDateTimeDonusturucu);

            entity.HasIndex(r => new { r.VeterinerId, r.BaslangicUtc, r.BitisUtc });
            entity.HasIndex(r => new { r.Durum, r.BaslangicUtc });
            entity.HasIndex(r => new { r.EvcilHayvanId, r.BaslangicUtc });

            // Geçmiş randevu kayıtlarını korumak amacıyla EvcilHayvan, Hizmet ve Veteriner ilişkilerinin
            // tamamında DeleteBehavior.Restrict uygulanır; geçmişi bulunan hiçbir temel varlık silinemez.
            entity.HasOne(r => r.EvcilHayvan)
                .WithMany(h => h.Randevular)
                .HasForeignKey(r => r.EvcilHayvanId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(r => r.Hizmet)
                .WithMany(h => h.Randevular)
                .HasForeignKey(r => r.HizmetId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(r => r.Veteriner)
                .WithMany(v => v.Randevular)
                .HasForeignKey(r => r.VeterinerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // 10. Muayene notu (Randevu ile 1:0..1)
        builder.Entity<MuayeneNotu>(entity =>
        {
            entity.Property(n => n.Icerik).IsRequired().HasMaxLength(2000);
            entity.Property(n => n.TedaviOnerisi).HasMaxLength(1000);
            entity.Property(n => n.OlusturmaTarihiUtc).HasConversion(utcDateTimeDonusturucu);
            entity.Property(n => n.GuncellemeTarihiUtc).HasConversion(nullableUtcDateTimeDonusturucu);

            // Bir randevuya en fazla bir muayene notu bağlanabilir (1:0..1).
            entity.HasIndex(n => n.RandevuId).IsUnique();

            entity.HasOne(n => n.Randevu)
                .WithOne(r => r.MuayeneNotu)
                .HasForeignKey<MuayeneNotu>(n => n.RandevuId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
