# Mavi İz Veteriner Kliniği – Randevu ve Hasta Takip Sistemi

- **Öğrenci:** b251200353 · Metehan Şahin
- **Ders ve Grup:** Web Programlama · Ders grubu A
- **GitHub Bağlantısı:** https://github.com/metehanxsahin/mavi-iz-veteriner-klinigi

## Proje Özeti

Mavi İz Veteriner Kliniği – Randevu ve Hasta Takip Sistemi, tek bir veteriner kliniğinde sunulan sağlık ve bakım hizmetlerinin, hekim uzmanlık ve müsaitlik saatlerinin, evcil hayvanların muayene ve aşı geçmişlerinin ve çakışmasız randevu planlamasının tek merkezden yönetilmesini sağlar. ASP.NET Core MVC (.NET 10 LTS), Entity Framework Core (SQLite, Code First), LINQ tabanlı REST API ve Model Context Protocol (MCP) sunucusu aynı ortak servis katmanını çağırır; böylece bir hayvan sahibi yapay zekâ asistanına **“Çakıl’ın bir sonraki aşısı ne zaman?”** diye sorduğunda, asistan cevabı doğrudan kliniğin yetkili kayıtlarından alır.

Uygulama rol tabanlı yetkilendirme ile üç kullanıcı rolünü birbirinden ayırır. **Admin**, kliniğin çalışma saatlerini, sunduğu hizmetlerin süre ve ücretlerini, veteriner hekim profillerini ve LINQ tabanlı hizmet/ciro raporlarını yönetir; **Veteriner**, yalnızca kendisine atanmış bekleyen randevuları onaylar veya reddeder, tamamlanan randevular için muayene notu ve aşı kaydı girer; **Üye (Hayvan Sahibi)** ise yalnızca kendi evcil hayvanlarını kaydeder, hizmet süresine uygun hekim saatlerine randevu oluşturur ve hayvanlarının geçmiş muayene ile yaklaşan aşı takvimini görüntüler.

## Yapılandırma ve Kurulum Notları

JSON standart gereği satır içi yorum kabul etmediğinden temel yapılandırma anahtarlarının görevleri aşağıda özetlenmiştir:

- **[global.json](global.json):** `sdk.version` (`10.0.403`) ve `sdk.rollForward` (`latestFeature`) anahtarlarıyla birden fazla .NET SDK kurulu bilgisayarlarda çözümün kararlı biçimde kurulu **.NET 10 LTS** sürümüyle derlenmesini sağlar.
- **[dotnet-tools.json](dotnet-tools.json):** Yerel araç manifestinde `dotnet-ef` (`10.0.15`) sürümünü sabitler; temiz kurulumda `dotnet tool restore` komutu bu dosyayı okuyarak aynı EF Core CLI sürümünü kurar.
- **[launchSettings.json](src/MaviIz.Web/Properties/launchSettings.json):** `profiles.https` (`https://localhost:7292;http://localhost:5287`) yerel HTTPS geliştirme profilini, `profiles.http` (`http://localhost:5287`) ise yerel HTTP profilini tanımlar.
- **[appsettings.json](src/MaviIz.Web/appsettings.json):** `ConnectionStrings:DefaultConnection` (`Data Source=maviiz.db`) ile yerel SQLite veritabanı yolunu, `Logging.LogLevel` ile günlük düzeylerini ve `AllowedHosts` ile kabul edilen sunucu başlıklarını belirler; gizli parolalar ve erişim belirteçleri bu dosyada tutulmaz.
- **[Data/Migrations](src/MaviIz.Web/Data/Migrations/20261203070802_IlkKlinikSemasi.cs):** EF Core Code First tarafından üretilen migration ve [ApplicationDbContextModelSnapshot.cs](src/MaviIz.Web/Data/Migrations/ApplicationDbContextModelSnapshot.cs) dosyaları tüm makinelere aynı ilişkisel şemayı (`dotnet ef database update`) kurmak için Git’te takip edilir; yerel `.db` dosyası ise `.gitignore` ile dışlanır.

## Kod Rehberi

`git commit` komutu seçilen dosyaların doğrulanmış bir anlık görüntüsünü yerel `.git` deposundaki `main` dalına kalıcı bir SHA kimliğiyle yazar; bu aşamada değişiklik henüz yalnız geliştirme bilgisayarındadır. `git push` komutu ise bu yerel commit’i GitHub üzerindeki herkese açık `metehanxsahin/mavi-iz-veteriner-klinigi` deposunun `main` dalına aktarır; böylece ilk sürümden itibaren proje açıklaması uzakta yayımlanırken `.gitignore` kuralları derleme çıktılarını, yerel SQLite veritabanını ve gizli ayarları depo dışında tutar.

| Bölüm | Dosya | Sembol / Kapsam | İş Kuralı ve Tasarım Kararı | Doğrulama Kanıtı |
| --- | --- | --- | --- | --- |
| Depo ve Yapılandırma | [README.md](README.md), [.gitignore](.gitignore) | `Proje Özeti`, `.gitignore` dışlama grupları | İlk sürümde proje başlığı, öğrenci bilgileri ve üç rol tanımlanır; yerel SQLite (`.db`, `-wal`, `-shm`), derleme çıktıları ve gizli ayarlar dışlanırken `docs/gorseller/` altındaki rapor görselleri takibe açık tutulur. | Kök commit’teki `README.md` içeriği ve `origin/main` SHA doğrulaması |
| MVC Altyapısı ve Ana Sayfa | [Program.cs](src/MaviIz.Web/Program.cs), [HomeController.cs](src/MaviIz.Web/Controllers/HomeController.cs), [_Layout.cshtml](src/MaviIz.Web/Views/Shared/_Layout.cshtml), [AnaSayfaTests.cs](tests/MaviIz.Tests/AnaSayfaTests.cs) | `HomeController.Index`, `AnaSayfaViewModel`, `AnaSayfaTests.Ziyaretci_AnaSayfayiIstediginde_Http200VeKlinikAdiniGorur` | Varsayılan `{controller=Home}/{action=Index}/{id?}` rotası kök `/` isteğini `HomeController.Index()` aksiyonuna yönlendirir; `AnaSayfaViewModel` verisi Bootstrap 5, yerel `site.css`, jQuery ve `site.js` kullanan ortak `_Layout.cshtml` düzenine yerleşir ve Türkçe karakterler UTF-8 olarak korunur. | `dotnet build`, `dotnet test` ve `dotnet run --project src/MaviIz.Web` üzerinden canlı `HTTP 200` + `"Mavi İz Veteriner Kliniği"` yanıtı |
| Veri Modeli ve İlk Migration | [ApplicationDbContext.cs](src/MaviIz.Web/Data/ApplicationDbContext.cs), [Randevu.cs](src/MaviIz.Web/Data/Entities/Randevu.cs), [KlinikSaatServisi.cs](src/MaviIz.Web/Services/KlinikSaatServisi.cs), [20261203070802_IlkKlinikSemasi.cs](src/MaviIz.Web/Data/Migrations/20261203070802_IlkKlinikSemasi.cs), [VeriModeliVeMigrationTests.cs](tests/MaviIz.Tests/VeriModeliVeMigrationTests.cs) | `ApplicationDbContext.OnModelCreating`, `Randevu.GecerliUcretKurus`, `KlinikSaatServisi.IstanbulSaatDiliminiCoz` | `IdentityDbContext<UygulamaKullanicisi>` tabanlı ilişkisel şema; sahip–hayvan (`1:N`) ile veteriner–hizmet (`M:N`) ayrımı, `Restrict` silme kuralları, UTC randevu zamanı ve İstanbul (`Europe/Istanbul` / `Turkey Standard Time`) dönüşümü, kuruş tam sayı ücret ile randevu anlık fiyat/süre kopyalaması. | `dotnet tool restore`, boş SQLite üzerinde iki kez `dotnet ef database update` (`already up to date`) ve `dotnet test` |
