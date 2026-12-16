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
- **Kullanıcı Gizli Deposu (`dotnet user-secrets`):** [MaviIz.Web.csproj](src/MaviIz.Web/MaviIz.Web.csproj) içindeki `UserSecretsId` yalnız yerel gizli deposu eşlemesini tutar. Geliştirme ortamında ders yöneticisi hesabını ilk kez oluşturmak için gizli anahtar adları `DemoAdmin:Email` ve `DemoAdmin:Password` olarak ayarlanır; bu değerler Git geçmişine konmaz.
- **MCP SDK ve Yerel HTTPS Bağlantısı:** [MaviIz.Web.csproj](src/MaviIz.Web/MaviIz.Web.csproj) içinde resmî `ModelContextProtocol.AspNetCore` paket sürümü `2.4.1` olarak sabitlenmiştir. MCP istemcileri (ör. MCP Inspector) `dotnet dev-certs https --check --trust` doğrulamasından sonra yerel HTTPS uç noktasına (`https://localhost:7292/mcp`, Streamable HTTP) `/Hesap/ErisimBelirteci` üzerinden üretilen kısa ömürlü `Authorization: Bearer <belirteç>` başlığıyla bağlanır.

## Uygulama Ekranları, REST API ve MCP Gösterimleri

Aşağıdaki ekran görüntüleri ve HTTP örnekleri; kişisel veri içermeyen örnek kayıtlarla (`Mavi İz Veteriner Kliniği`, **Genel Muayene** `30 dk / 600,00 TL`, **Aşı Uygulaması** `15 dk / 350,00 TL`, hekimler **Dr. Elif Demir** / **Dr. Mert Yılmaz**, hayvan sahibi **Ayşe Kaya** ve evcil hayvanları **Çakıl** ile **Zeytin**) yerel HTTPS üzerinde çalışan gerçek uygulamadan ve resmî **MCP Inspector (`v2.13.0`)** istemcisinden kimlik doğrulama başlıkları kapalıyken alınmıştır.

### 1. MVC Uygulama Ekranları

#### Admin Hizmetler Ekranı (`/Admin/Hizmetler`)

![Admin Hizmet Yönetimi ekranında 15 dakikalık Aşı Uygulaması (350,00 TL) ve 30 dakikalık Genel Muayene (600,00 TL) tarifeleri](docs/gorseller/01-admin-hizmetler.png)

- **Ekran / Örnek:** `AdminHizmetlerController.Index` — `Genel Muayene` (`30 dakika · 600,00 TL`) ve `Aşı Uygulaması` (`15 dakika · 350,00 TL`).
- **Kanıt:** Yönetici tarafından tanımlanan süre (dakika) ve veritabanında tam sayı kuruş olarak tutulup arayüzde TL biçiminde gösterilen aktif hizmet tarifelerinin canlı MVC arayüzünde doğru listelendiğini kanıtlar.

#### Üye Randevu Detayı (`/Randevularim/Detay/2` — Canlı MCP `randevuId: 2` Eşleşmesi)

![Üye randevu detay ekranında Çakıl için 30 dakikalık Genel Muayene randevusu (Bekliyor, 21.12.2026 10:30–11:00, 600,00 TL)](docs/gorseller/02-uye-randevu-detay.png)

- **Ekran / Örnek:** `RandevularimController.Detay` (`id = 2`) — **Çakıl** için **Genel Muayene** (`21.12.2026 · 10:30–11:00 · 30 dakika · 600,00 TL · Bekliyor`).
- **Kanıt:** MCP `randevu_olustur` yazma aracının döndürdüğü `"randevuId": 2` kaydının aynı SQLite veritabanına yazıldığını ve üyenin MVC ekranında süre, ücret ve `Bekliyor` durumu sunucudan hesaplanmış biçimde bire bir açıldığını kanıtlar.

#### Veteriner Muayene ve Onay Paneli (`/Veteriner`)

![Veteriner Randevu Panelinde Dr. Elif Demir'e atanan bekleyen Çakıl ve Zeytin randevuları ile onay/ret düğmeleri ve tamamlanmış muayene notu rozeti](docs/gorseller/03-veteriner-muayene-onay.png)

- **Ekran / Örnek:** `VeterinerController.Index` — **Dr. Elif Demir** oturumu (`Çakıl` `10:30–11:00` ve `Zeytin` `11:00–11:30` için `Bekliyor`; `Çakıl` `09:00–09:30` için `Tamamlandı` ve `Yazıldı`).
- **Kanıt:** MCP ve REST üzerinden açılan yeni randevuların yalnızca atanmış veterinerin panelinde `Onayla` / `Reddet` aksiyonlarıyla göründüğünü, daha önce tamamlanan muayenede ise muayene notunun kaydedildiğini kanıtlar.

#### Hayvan Detayı, Muayene Notu ve Aşı Geçmişi (`/Hayvanlarim/Detay/1`)

![Çakıl detay ekranında 4,5 kg bilgisi, klinik geçmiş koruma uyarısı, tamamlanmış muayene notu ve 20.12.2026 tarihli yaklaşan Kuduz Aşısı dozu](docs/gorseller/04-asi-gecmisi.png)

- **Ekran / Örnek:** `HayvanlarimController.Detay` (`id = 1`, **Çakıl** · `4,5 kg`) — tamamlanan muayene notu (*"Genel fiziksel muayene normal; ateş 38,4 °C..."*) ve **Kuduz Aşısı** (`01.12.2026`, sonraki doz `20.12.2026`).
- **Kanıt:** Üyenin hayvanına ait kilo bilgisini, geçmiş muayene notunu, silme korumasını ve yaklaşan aşı dozu takvimini kendi oturumunda güvenle okuyabildiğini kanıtlar.

### 2. Gerçek REST API İstek / Cevap Örnekleri

#### Randevu Oluşturma (`POST /api/randevular`) — `201 Created` ve `Location` Başlığı

Üyenin `/Hesap/ErisimBelirteci` üzerinden aldığı kısa ömürlü bearer belirteciyle gönderilen gerçek istek (**Zeytin** için `21.12.2026 11:00–11:30` **Genel Muayene**):

```http
POST /api/randevular HTTP/1.1
Host: localhost:7299
Authorization: Bearer <kisa-omurlu-belirtec>
Content-Type: application/json

{
  "hayvanId": 2,
  "hizmetId": 1,
  "hekimId": 1,
  "baslangic": "2026-12-21T11:00:00+03:00"
}
```

Sunucunun döndürdüğü gerçek yanıt (`201 Created` yeni randevu kaynağının oluşturulduğunu, **`Location`** başlığı ise oluşturulan kaydın doğrudan okunabileceği REST uç adresini bildirir; `sureDakika`, `ucretKurus` ve `durum` istemciden alınmayıp sunucuda sabitlenir):

```http
HTTP/1.1 201 Created
Location: https://localhost:7299/api/randevular/3
Content-Type: application/json; charset=utf-8

{
  "id": 3,
  "hayvanId": 2,
  "hayvanAdi": "Zeytin",
  "hayvanTur": "Köpek",
  "hayvanIrk": "Golden Retriever",
  "hizmetId": 1,
  "hizmetAdi": "Genel Muayene",
  "hekimId": 1,
  "hekimAdSoyad": "Dr. Elif Demir",
  "hekimUnvan": "Uzman Veteriner Hekim",
  "tarih": "2026-12-21",
  "baslangic": "2026-12-21T11:00:00.0000000+03:00",
  "bitis": "2026-12-21T11:30:00.0000000+03:00",
  "saatAraligi": "11:00–11:30",
  "saatDilimi": "Europe/Istanbul",
  "sureDakika": 30,
  "ucretKurus": 60000,
  "ucretTlMetni": "600,00 TL",
  "durum": "Bekliyor",
  "muayeneNotu": null,
  "tedaviOnerisi": null
}
```

#### MCP Yazma Kaydının REST Üzerinden Doğrulanması (`GET /api/randevular/2`)

Aşağıda MCP `randevu_olustur` aracının ürettiği `"randevuId": 2` kaydının hemen ardından REST API detayı üzerinden okunan gerçek `HTTP 200 OK` cevabı yer almaktadır:

```http
GET /api/randevular/2 HTTP/1.1
Authorization: Bearer <kisa-omurlu-belirtec>
```

```json
{
  "id": 2,
  "hayvanId": 1,
  "hayvanAdi": "Çakıl",
  "hayvanTur": "Kedi",
  "hayvanIrk": "Tekir",
  "hizmetId": 1,
  "hizmetAdi": "Genel Muayene",
  "hekimId": 1,
  "hekimAdSoyad": "Dr. Elif Demir",
  "hekimUnvan": "Uzman Veteriner Hekim",
  "tarih": "2026-12-21",
  "baslangic": "2026-12-21T10:30:00.0000000+03:00",
  "bitis": "2026-12-21T11:00:00.0000000+03:00",
  "saatAraligi": "10:30–11:00",
  "saatDilimi": "Europe/Istanbul",
  "sureDakika": 30,
  "ucretKurus": 60000,
  "ucretTlMetni": "600,00 TL",
  "durum": "Bekliyor",
  "muayeneNotu": null,
  "tedaviOnerisi": null
}
```

### 3. Gerçek MCP Inspector Gösterimleri (`Streamable HTTP · /mcp`)

#### MCP Araç Listesi (`tools/list` — 3 Araç)

![MCP Inspector v2.13.0 Tools ekranında listelenen asi_takvimi, randevu_olustur ve uygun_saatler araçları](docs/gorseller/05-mcp-inspector-arac-listesi.png)

- **Araç / Kapsam:** `tools/list` (`MaviIz.VeterinerKlinigi.Mcp`, `Streamable HTTP`, kimlik başlığı gizli).
- **Kanıt:** Yetkili üye bearer belirteciyle bağlanan gerçek MCP Inspector istemcisinin üç aracın tamamını (`uygun_saatler`, `asi_takvimi`, `randevu_olustur`) keşfettiğini gösterir.

#### 1. Araç: `uygun_saatler(hizmetId: 1, tarih: "2026-12-21")`

![MCP Inspector'da uygun_saatler aracının 30 dakikalık Genel Muayene (600,00 TL) için Dr. Elif Demir'in boş saatlerini döndüren JSON çıktısı](docs/gorseller/06-mcp-inspector-uygun-saatler.png)

- **Araç ve Girdi:** `uygun_saatler` — `hizmetId = 1` (**Genel Muayene**, `30 dk`), `tarih = "2026-12-21"`.
- **Kanıt:** Çıktıda yalnızca yetkin **Dr. Elif Demir**'in açık 15 dakikalık başlangıç saatleri (`09:00–09:30` … `10:30–11:00` …) yer alır; başka hayvan sahiplerine veya hastalara ait kişisel veri sızdırılmaz.

#### 2. Araç: `asi_takvimi(hayvanAdi: "Çakıl")`

![MCP Inspector'da asi_takvimi aracının Çakıl için Kuduz Aşısı geçmişini ve 2026-12-20 yaklaşan dozunu döndüren JSON çıktısı](docs/gorseller/07-mcp-inspector-asi-takvimi.png)

- **Araç ve Girdi:** `asi_takvimi` — `hayvanAdi = "Çakıl"`.
- **Kanıt:** Kullanıcı kimliği parametre olarak gönderilmeden, doğrulanmış bearer oturumuna ait **Çakıl**'ın geçmiş aşısı ve `2026-12-20` sonraki doz tarihi (`yaklasanDozlar`) döner.

#### 3. Araç: `randevu_olustur(hayvanId: 1, hizmetId: 1, hekimId: 1, baslangic: "2026-12-21T10:30:00+03:00")`

![MCP Inspector'da randevu_olustur aracının Çakıl için randevuId: 2 ve Bekliyor durumunu döndüren canlı JSON çıktısı](docs/gorseller/08-mcp-inspector-randevu-olustur.png)

- **Araç ve Girdi:** `randevu_olustur` — `hayvanId = 1` (**Çakıl**), `hizmetId = 1` (**Genel Muayene**, `30 dk`), `hekimId = 1` (**Dr. Elif Demir**), `baslangic = "2026-12-21T10:30:00+03:00"`.
- **Kanıt:** Canlı araç çağrısından dönen **`"randevuId": 2`** ve **`"durum": "Bekliyor"`** kaydı; yukarıda gösterilen **`GET /api/randevular/2`** (`HTTP 200 OK`) ve MVC **`/Randevularim/Detay/2`** ([02-uye-randevu-detay.png](docs/gorseller/02-uye-randevu-detay.png)) ekranındaki kayıtla bire bir aynıdır.

## Kod Rehberi

`git commit` komutu seçilen dosyaların doğrulanmış bir anlık görüntüsünü yerel `.git` deposundaki `main` dalına kalıcı bir SHA kimliğiyle yazar; bu aşamada değişiklik henüz yalnız geliştirme bilgisayarındadır. `git push` komutu ise bu yerel commit’i GitHub üzerindeki herkese açık `metehanxsahin/mavi-iz-veteriner-klinigi` deposunun `main` dalına aktarır; böylece ilk sürümden itibaren proje açıklaması uzakta yayımlanırken `.gitignore` kuralları derleme çıktılarını, yerel SQLite veritabanını ve gizli ayarları depo dışında tutar.

| Bölüm | Dosya | Sembol / Kapsam | İş Kuralı ve Tasarım Kararı | Doğrulama Kanıtı |
| --- | --- | --- | --- | --- |
| Depo ve Yapılandırma | [README.md](README.md), [.gitignore](.gitignore) | `Proje Özeti`, `.gitignore` dışlama grupları | İlk sürümde proje başlığı, öğrenci bilgileri ve üç rol tanımlanır; yerel SQLite (`.db`, `-wal`, `-shm`), derleme çıktıları ve gizli ayarlar dışlanırken `docs/gorseller/` altındaki rapor görselleri takibe açık tutulur. | Kök commit’teki `README.md` içeriği ve `origin/main` SHA doğrulaması |
| MVC Altyapısı ve Ana Sayfa | [Program.cs](src/MaviIz.Web/Program.cs), [HomeController.cs](src/MaviIz.Web/Controllers/HomeController.cs), [_Layout.cshtml](src/MaviIz.Web/Views/Shared/_Layout.cshtml), [AnaSayfaTests.cs](tests/MaviIz.Tests/AnaSayfaTests.cs) | `HomeController.Index`, `AnaSayfaViewModel`, `AnaSayfaTests.Ziyaretci_AnaSayfayiIstediginde_Http200VeKlinikAdiniGorur` | Varsayılan `{controller=Home}/{action=Index}/{id?}` rotası kök `/` isteğini `HomeController.Index()` aksiyonuna yönlendirir; `AnaSayfaViewModel` verisi Bootstrap 5, yerel `site.css`, jQuery ve `site.js` kullanan ortak `_Layout.cshtml` düzenine yerleşir ve Türkçe karakterler UTF-8 olarak korunur. | `dotnet build`, `dotnet test` ve `dotnet run --project src/MaviIz.Web` üzerinden canlı `HTTP 200` + `"Mavi İz Veteriner Kliniği"` yanıtı |
| Veri Modeli ve İlk Migration | [ApplicationDbContext.cs](src/MaviIz.Web/Data/ApplicationDbContext.cs), [Randevu.cs](src/MaviIz.Web/Data/Entities/Randevu.cs), [KlinikSaatServisi.cs](src/MaviIz.Web/Services/KlinikSaatServisi.cs), [20261203070802_IlkKlinikSemasi.cs](src/MaviIz.Web/Data/Migrations/20261203070802_IlkKlinikSemasi.cs), [VeriModeliVeMigrationTests.cs](tests/MaviIz.Tests/VeriModeliVeMigrationTests.cs) | `ApplicationDbContext.OnModelCreating`, `Randevu.GecerliUcretKurus`, `KlinikSaatServisi.IstanbulSaatDiliminiCoz` | `IdentityDbContext<UygulamaKullanicisi>` tabanlı ilişkisel şema; sahip–hayvan (`1:N`) ile veteriner–hizmet (`M:N`) ayrımı, `Restrict` silme kuralları, UTC randevu zamanı ve İstanbul (`Europe/Istanbul` / `Turkey Standard Time`) dönüşümü, kuruş tam sayı ücret ile randevu anlık fiyat/süre kopyalaması. | `dotnet tool restore`, boş SQLite üzerinde iki kez `dotnet ef database update` (`already up to date`) ve `dotnet test` |
| Kimlik Doğrulama ve Rol Yetkileri | [KimlikBaslangicVerisi.cs](src/MaviIz.Web/Data/KimlikBaslangicVerisi.cs), [HesapController.cs](src/MaviIz.Web/Controllers/HesapController.cs), [AdminController.cs](src/MaviIz.Web/Controllers/AdminController.cs), [OturumKullaniciServisi.cs](src/MaviIz.Web/Services/OturumKullaniciServisi.cs), [TurkceIdentityErrorDescriber.cs](src/MaviIz.Web/Security/TurkceIdentityErrorDescriber.cs), [KimlikVeYetkiTests.cs](tests/MaviIz.Tests/KimlikVeYetkiTests.cs) | `KimlikBaslangicVerisi.UygulaAsync`, `HesapController.Kayit`, `AdminController`, `OturumKullaniciServisi.ZorunluKullaniciIdGetir` | Açık üyelik sunucuda yalnız `Üye` rolü atar ve normal parola politikasını uygular; üç rol tekrar çalıştırmada çoğaltılmaz; yerel demo admin yalnız `Development` ortamında `PasswordHasher` ile ilk kez kurulur (mevcut üye yükseltilmez); `AdminController` `[Authorize(Roles = Roller.Admin)]` ile korunur. | `dotnet test` (`KimlikVeYetkiTests` 5/5) ve yerel `user-secrets` ile canlı giriş, zayıf parola reddi, `403` ve iki başlatma doğrulaması |
| Klinik Saatleri ve Hizmet Yönetimi | [KlinikYonetimServisi.cs](src/MaviIz.Web/Services/KlinikYonetimServisi.cs), [HizmetYonetimServisi.cs](src/MaviIz.Web/Services/HizmetYonetimServisi.cs), [ParaBirimiDonusturucu.cs](src/MaviIz.Web/Services/ParaBirimiDonusturucu.cs), [AdminController.cs](src/MaviIz.Web/Controllers/AdminController.cs), [AdminHizmetlerController.cs](src/MaviIz.Web/Controllers/AdminHizmetlerController.cs), [site.js](src/MaviIz.Web/wwwroot/js/site.js), [KlinikVeHizmetYonetimiTests.cs](tests/MaviIz.Tests/KlinikVeHizmetYonetimiTests.cs) | `KlinikYonetimServisi.CalismaAraligiEkleAsync`, `HizmetYonetimServisi.HizmetSilAsync`, `ParaBirimiDonusturucu.TryTlMetnindenKurusaCevir` | Tek kliniği panelden başlatma; kayıtsız günlerin kapalı, `09.00–12.00` ve `13.00–17.00` aralıklarının öğle arası temsili; formda TL gösterilip tek noktada tam sayı kuruşa çevirme; hem tarayıcıda hem sunucuda pozitif süre ve saat sırası doğrulaması; geçmiş randevuya bağlı hizmetin silinmesinin engellenmesi ve servis katmanında `Admin` rol kontrolü. | `dotnet test` (`ParaBirimiDonusturucuTests` 12/12 + `KlinikVeHizmetYonetimiTests` 5/5) ve canlı sunucuda klinik başlatma, saat/hizmet doğrulama ve tam CRUD akışı |
| Veteriner Hekimler, Uzmanlık ve Müsaitlik | [VeterinerYonetimServisi.cs](src/MaviIz.Web/Services/VeterinerYonetimServisi.cs), [AdminVeterinerlerController.cs](src/MaviIz.Web/Controllers/AdminVeterinerlerController.cs), [Detay.cshtml](src/MaviIz.Web/Views/AdminVeterinerler/Detay.cshtml), [_VeterinerMusaitlikFormu.cshtml](src/MaviIz.Web/Views/AdminVeterinerler/_VeterinerMusaitlikFormu.cshtml), [VeterinerYonetimiTests.cs](tests/MaviIz.Tests/VeterinerYonetimiTests.cs) | `VeterinerYonetimServisi.VeterinerOlusturAsync`, `VeterinerSilAsync`, `MusaitlikEkleAsync`, `HizmeteGoreVeterinerleriGetirAsync` | Hekim profilinin benzersiz Identity hesabına `1:0..1` bağlanıp `Veteriner` rolü verilmesi; uzmanlık ve hizmetlerin iki yönlü `M:N` yönetimi; örtüşen müsaitlikte `BaslangicSaati` alanına özgü hata; randevu/aşı geçmişi varsa profilin korunması, bağımsız profil silindiğinde hesaptan `Veteriner` rolünün kaldırılması. | `dotnet test` (`VeterinerYonetimiTests` 5/5) ve canlı sunucuda iki hekim, hizmet filtresi ve tam CRUD doğrulaması |
| Üyenin Evcil Hayvanları ve Sahiplik | [EvcilHayvanServisi.cs](src/MaviIz.Web/Services/EvcilHayvanServisi.cs), [HayvanlarimController.cs](src/MaviIz.Web/Controllers/HayvanlarimController.cs), [EvcilHayvanFormViewModel.cs](src/MaviIz.Web/Models/Hayvanlarim/EvcilHayvanFormViewModel.cs), [Sil.cshtml](src/MaviIz.Web/Views/Hayvanlarim/Sil.cshtml), [site.js](src/MaviIz.Web/wwwroot/js/site.js), [EvcilHayvanYonetimiTests.cs](tests/MaviIz.Tests/EvcilHayvanYonetimiTests.cs) | `EvcilHayvanServisi.UyeninHayvanDetayiniGetirAsync`, `HayvanOlusturAsync`, `HayvanSilAsync`, `HayvanlarimController` | Üye rolündeki kullanıcıların `SahipId` bilgisini formdan değil güvenilir oturumdan alarak yalnız kendi evcil hayvanlarında liste, detay, ekleme, düzenleme ve silme yapması; tüm tekil sorgularda `Id` ve `SahipId` çiftinin birlikte aranması (`HTTP 404` izolasyonu); istemci + sunucuda pozitif kilo (`4,5` / `4.5`) ve bugünü geçmeyen doğum tarihi doğrulaması; randevu veya aşı geçmişi varsa silmenin engellenmesi. | `dotnet test` (`EvcilHayvanYonetimiTests` 5/5) ve canlı sunucuda Çakıl/Zeytin sahiplik sınaması, `404` çapraz erişim testi ve bağımsız CRUD doğrulaması |
| Hizmet Süresine Göre Uygun Saat Hesabı | [IRandevuUygunlukServisi.cs](src/MaviIz.Web/Services/IRandevuUygunlukServisi.cs), [RandevuUygunlukServisi.cs](src/MaviIz.Web/Services/RandevuUygunlukServisi.cs), [Program.cs](src/MaviIz.Web/Program.cs), [RandevuUygunlukServisiTests.cs](tests/MaviIz.Tests/RandevuUygunlukServisiTests.cs) | `RandevuUygunlukServisi.UygunSaatleriHesaplaAsync`, `RandevuZamaniUygunMuAsync`, `AraliklariKesisimle`, `AraliklarCakisiyorMu` | Hizmeti verebilen hekimlerin LINQ ile SQLite'ta süzülmesi; klinik açık saatleri ile hekim müsaitliklerinin kesişimi (öğle arası ve kapanışın elenmesi); 15 dakikalık başlangıç adımı ve hizmet süresinin aralığa tam sığması (`16.45` kapanış taşması); geçmiş saatlerin ve `Bekliyor`/`Onaylandi` randevularının sıkı küçüktür (`<`) ile elenmesi (`10.15` dolu, `10.30` uygun; `Reddedildi` yeniden kullanılabilir); liste ile kaydetme doğrulamasının tek kuralda birleşmesi. | `dotnet test` (`RandevuUygunlukServisiTests` 5/5 — gerçek SQLite + sabit `TimeProvider`) |
| Güvenli Randevu Yazma ve Çakışma Kilidi | [IRandevuServisi.cs](src/MaviIz.Web/Services/IRandevuServisi.cs), [RandevuServisi.cs](src/MaviIz.Web/Services/RandevuServisi.cs), [Program.cs](src/MaviIz.Web/Program.cs), [RandevuServisiTests.cs](tests/MaviIz.Tests/RandevuServisiTests.cs) | `RandevuServisi.RandevuOlusturAsync`, `BekleyenRandevuyuGuncelleAsync`, `BekleyenRandevuyuSilAsync`, `YazmaKilitliIslemCalistirAsync` | Üye sahipliğinin, hekim-hizmet eşleşmesinin ve P08 uygunluğunun aynı SQLite yazma kilidi (`BEGIN IMMEDIATE`) içinde yeniden doğrulanması; yeni kaydın `Bekliyor` başlatılıp güncel hizmetten anlık süre/ücret/bitiş kopyalaması; güncellemede kaydın kendisinin (`haricTutulacakRandevuId`) hariç tutulması ve doluluk/geçersiz/bulunamayan ayrımı. | `dotnet test` (`RandevuServisiTests` 5/5 — iki SQLite bağlantısı arasında eşzamanlı `10.00–10.30` vs `10.15–10.45` yarışı) |
| Hayvan Sahibinin Randevu Ekranları | [RandevularimController.cs](src/MaviIz.Web/Controllers/RandevularimController.cs), [RandevuFormViewModel.cs](src/MaviIz.Web/Models/Randevularim/RandevuFormViewModel.cs), [_RandevuFormAlanlari.cshtml](src/MaviIz.Web/Views/Randevularim/_RandevuFormAlanlari.cshtml), [Detay.cshtml](src/MaviIz.Web/Views/Randevularim/Detay.cshtml), [Sil.cshtml](src/MaviIz.Web/Views/Randevularim/Sil.cshtml), [site.js](src/MaviIz.Web/wwwroot/js/site.js), [RandevuEkranlariTests.cs](tests/MaviIz.Tests/RandevuEkranlariTests.cs) | `RandevularimController.Olustur`, `UygunSaatler`, `BasarisizRandevuFormuDonAsync`, `RandevuDurumuYardimcisi` | Üyenin kendi hayvanı, hizmeti, tarihi, yetkin hekimi ve P08'den beslenen 15 dakikalık saatleriyle liste/detay/ekleme/düzenleme/silme akışları; süre ve ücretin yalnız sunucuda hesaplanması; sahtecilik önleyici (`ValidateAntiForgeryToken`) koruması; form açıkken saat dolduğunda seçimin korunup doluluk nedeninin bildirilmesi ve kalan uygun saatlerin yenilenmesi. | `dotnet test` (`RandevuEkranlariTests` 5/5) ve canlı sunucuda Çakıl + Genel Muayene, çakışma yenileme, taşıma ve silme akışı |
| Randevu Onayı, Ret ve Muayene Notları | [RandevuServisi.cs](src/MaviIz.Web/Services/RandevuServisi.cs), [VeterinerController.cs](src/MaviIz.Web/Controllers/VeterinerController.cs), [AdminRandevularController.cs](src/MaviIz.Web/Controllers/AdminRandevularController.cs), [HayvanlarimController.cs](src/MaviIz.Web/Controllers/HayvanlarimController.cs), [RandevuDetay.cshtml](src/MaviIz.Web/Views/Veteriner/RandevuDetay.cshtml), [Detay.cshtml](src/MaviIz.Web/Views/Hayvanlarim/Detay.cshtml), [DurumGecisiVeMuayeneNotuTests.cs](tests/MaviIz.Tests/DurumGecisiVeMuayeneNotuTests.cs) | `RandevuServisi.RandevuOnaylaAsync`, `RandevuReddetAsync`, `RandevuTamamlaAsync`, `MuayeneNotuKaydetAsync`, `OturumVeterinerProfilIdGetirAsync` | Durum geçişlerinin ortak serviste toplanması (`Bekliyor -> Onaylandi/Reddedildi` için Admin veya atanmış Veteriner; `Onaylandi -> Tamamlandi` ve 1:0..1 `MuayeneNotu` için yalnız atanmış Veteriner); veteriner rolüne ek olarak `VeterinerId` sahiplik kontrolü; eşzamanlı onay/ret yarışında yalnız ilk geçerli geçişin işlenmesi; tamamlanan muayene notunun üyenin hayvan geçmişinde gösterilmesi. | `dotnet test` (`DurumGecisiVeMuayeneNotuTests` 5/5) ve canlı sunucuda onay/ret, ikinci hekim engeli, saat serbest kalma ve muayene notu doğrulaması |
| Aşı Kayıtları ve Yaklaşan Doz Takvimi | [AsiKaydi.cs](src/MaviIz.Web/Data/Entities/AsiKaydi.cs), [IAsiKaydiServisi.cs](src/MaviIz.Web/Services/IAsiKaydiServisi.cs), [AsiKaydiServisi.cs](src/MaviIz.Web/Services/AsiKaydiServisi.cs), [AsilarController.cs](src/MaviIz.Web/Controllers/AsilarController.cs), [HayvanlarimController.cs](src/MaviIz.Web/Controllers/HayvanlarimController.cs), [Detay.cshtml](src/MaviIz.Web/Views/Hayvanlarim/Detay.cshtml), [AsiKaydiYonetimiTests.cs](tests/MaviIz.Tests/AsiKaydiYonetimiTests.cs) | `AsiKaydiServisi.UyeninHayvanAsiTakviminiGetirAsync`, `UyeninHayvanAsiTakviminiAdaGoreGetirAsync`, `HayvanYonetimYetkisiDenetleAsync`, `AsilarController` | Admin ile ilgili hayvanla `Tamamlandi` randevusu olan veteriner için aşı CRUD; gelecek uygulama tarihi ve uygulama tarihinden önce/eşit sonraki doz reddi; üye ve ilerideki MCP aracının ortak kullanacağı geçmiş (`GecmisAsilar`) ve "bugün dahil" (`>= bugun`) en yakın tarihe göre sıralı `YaklasanDozlar` ayrımı; tek dozluk kayıtların yalnız geçmişte tutulması. | `dotnet test` (`AsiKaydiYonetimiTests` 5/5) ve canlı sunucuda Çakıl takvimi + 4 CRUD doğrulaması |
| Uygun Saat API'si ve LINQ Hizmet Ciro Raporu | [IHizmetRaporServisi.cs](src/MaviIz.Web/Services/IHizmetRaporServisi.cs), [HizmetRaporServisi.cs](src/MaviIz.Web/Services/HizmetRaporServisi.cs), [ApiDtoModelleri.cs](src/MaviIz.Web/Models/Api/ApiDtoModelleri.cs), [UygunSaatlerApiController.cs](src/MaviIz.Web/Controllers/Api/UygunSaatlerApiController.cs), [RaporlarApiController.cs](src/MaviIz.Web/Controllers/Api/RaporlarApiController.cs), [AdminRaporlarController.cs](src/MaviIz.Web/Controllers/AdminRaporlarController.cs), [Index.cshtml](src/MaviIz.Web/Views/AdminRaporlar/Index.cshtml), [site.js](src/MaviIz.Web/wwwroot/js/site.js), [Program.cs](src/MaviIz.Web/Program.cs), [RaporVeUygunSaatApiTests.cs](tests/MaviIz.Tests/RaporVeUygunSaatApiTests.cs) | `HizmetRaporServisi.HizmetCiroRaporSorgusuOlustur`, `UygunSaatlerApiController.UygunSaatleriGetir`, `RaporlarApiController.HizmetCiroRaporuGetir`, `AdminRaporlarController.Index` | `GET /api/uygun-saatler` ucunun üye randevu formunda JS ile çağrılıp P08 saatlerini kişisel veri olmadan DTO döndürmesi; `/api` yetkisiz isteklerinde `302` yerine `401`/`403` yanıtı; Admin `GET /api/raporlar/hizmetler` için iki dahil yerel günün ertesi gün `00:00` UTC üst sınırına çevrilip `Where`, `GroupBy`, `Select` adımlarının `GecerliUcretKurus` toplamıyla SQLite'ta yürütülmesi ve canlı Admin rapor tablosu. | `dotnet test` (70/70; `ToQueryString` `WHERE`/`GROUP BY`/`COUNT`/`SUM` kanıtı, `200 []`, `400`, `401`/`403`) ve canlı sunucuda `60.000 + 75.000 = 135.000` kuruş doğrulaması |
| Yetkili Randevu API'si ve Kısa Ömürlü Bearer Belirteci | [Program.cs](src/MaviIz.Web/Program.cs), [KimlikPolitikalari.cs](src/MaviIz.Web/Security/KimlikPolitikalari.cs), [HesapController.cs](src/MaviIz.Web/Controllers/HesapController.cs), [ErisimBelirteci.cshtml](src/MaviIz.Web/Views/Hesap/ErisimBelirteci.cshtml), [RandevularApiController.cs](src/MaviIz.Web/Controllers/Api/RandevularApiController.cs), [ApiDtoModelleri.cs](src/MaviIz.Web/Models/Api/ApiDtoModelleri.cs), [RandevuServisi.cs](src/MaviIz.Web/Services/RandevuServisi.cs), [RandevuApiVeBelirtecTests.cs](tests/MaviIz.Tests/RandevuApiVeBelirtecTests.cs) | `HesapController.ErisimBelirteciOlustur`, `RandevularApiController.RandevuOlustur`, `RandevularApiController.RandevuDetayiGetir`, `RandevuServisi.YetkiliRandevuDetayiniGetirAsync` | MVC'de Identity çerezinin korunup API/MCP için 30 dakikalık Identity bearer şeması (`AddBearerToken`) eklenmesi; yerelde oturum açmış kullanıcının CSRF korumalı `POST` ile kendi belirtecini alması; `POST /api/randevular` ucunda yalnızca bearer + `Üye` rolü kabul edilip kullanıcı ve ücretin sunucudan alınarak P09 sonuçlarının `201`+`Location`/`409`/`400`/`401`/`403`/`404` olarak döndürülmesi; `GET /api/randevular/{id}` ucunun bearer veya çerezle sahip, atanmış veteriner ya da Admin'e açılması. | `dotnet test` (`RandevuApiVeBelirtecTests` 4/4, toplam 74/74) ve canlı HTTP akışında maskelenmiş bearer belirteciyle `201` + `Location` -> `200` -> aynı saate `409` doğrulaması |
| Yetkili MCP Sunucusu ve İki Okuma Aracı | [MaviIz.Web.csproj](src/MaviIz.Web/MaviIz.Web.csproj), [Program.cs](src/MaviIz.Web/Program.cs), [KimlikPolitikalari.cs](src/MaviIz.Web/Security/KimlikPolitikalari.cs), [MaviIzMcpAraclari.cs](src/MaviIz.Web/Mcp/MaviIzMcpAraclari.cs), [McpOkumaAraclariTests.cs](tests/MaviIz.Tests/McpOkumaAraclariTests.cs) | `MaviIzMcpAraclari.UygunSaatleriGetirAsync`, `MaviIzMcpAraclari.AsiTakvimiGetirAsync`, `KimlikPolitikalari.McpUyeBearer` | `ModelContextProtocol.AspNetCore` `2.4.1` ile aynı uygulamada durumsuz Streamable HTTP `/mcp` ucunun açılıp kısa ömürlü bearer + `Üye` rolüyle (`401`/`403`) korunması; `uygun_saatler` aracının P08 üzerinden yalnız boş hekim ve saatleri kişisel hasta verisi sızdırmadan döndürmesi; `asi_takvimi` aracının P12 üzerinden kullanıcı kapsamını oturumdan alıp iki ayrı üyede "Çakıl" izolasyonunu koruması ve aynı üyede birden fazla aynı adlı hayvan varsa yalnız o üyenin adaylarından `hayvanId` seçimi istemesi. | `dotnet test` (`McpOkumaAraclariTests` 4/4, toplam 78/78), `dotnet dev-certs https --check --trust` ve canlı `https://localhost:7295/mcp` üzerinde `@modelcontextprotocol/inspector` CLI (`tools/list`, `uygun_saatler`, iki üye `asi_takvimi`) doğrulaması |
| MCP Randevu Oluşturma Aracı | [MaviIzMcpAraclari.cs](src/MaviIz.Web/Mcp/MaviIzMcpAraclari.cs), [McpOkumaAraclariTests.cs](tests/MaviIz.Tests/McpOkumaAraclariTests.cs), [McpRandevuOlusturmaTests.cs](tests/MaviIz.Tests/McpRandevuOlusturmaTests.cs) | `MaviIzMcpAraclari.RandevuOlusturAsync`, `IRandevuServisi.RandevuOlusturAsync`, `IslemDurumu` | İş kurallarını kopyalamayan ince bir yazma giriş noktası olarak `randevu_olustur(hayvanId, hizmetId, hekimId, baslangic)` aracının kullanıcı kimliğini doğrulanmış bearer taleplerinden alıp MVC ve REST ile ortak P09 servisine (`BEGIN IMMEDIATE` kilidi) devretmesi; başarıda REST (`/api/randevular/{id}`) ve MVC (`/Randevularim/Detay/{id}`) ile bire bir eşleşen `randevuId` ve `Bekliyor` durumunun, çakışmada `IsError = true` araç hatasının döndürülmesi. | `dotnet test` (80/80), `https://localhost:7296/mcp` üzerinde `@modelcontextprotocol/inspector` CLI (`tools/list`, `uygun_saatler`, `asi_takvimi`, `randevu_olustur` -> aynı `randevuId` REST/MVC eşleşmesi -> çakışan ikinci çağrıda `isError: true` ve tek kayıt) |
| Rol Ekranları, Form Doğrulamaları ve Mobil Arayüz | [AnaSayfaViewModel.cs](src/MaviIz.Web/Models/AnaSayfaViewModel.cs), [HomeController.cs](src/MaviIz.Web/Controllers/HomeController.cs), [Index.cshtml](src/MaviIz.Web/Views/Home/Index.cshtml), [Program.cs](src/MaviIz.Web/Program.cs), [EvcilHayvanFormViewModel.cs](src/MaviIz.Web/Models/Hayvanlarim/EvcilHayvanFormViewModel.cs), [_EvcilHayvanFormAlanlari.cshtml](src/MaviIz.Web/Views/Hayvanlarim/_EvcilHayvanFormAlanlari.cshtml), [HizmetFormViewModel.cs](src/MaviIz.Web/Models/Admin/HizmetFormViewModel.cs), [site.css](src/MaviIz.Web/wwwroot/css/site.css), [site.js](src/MaviIz.Web/wwwroot/js/site.js), [ArayuzVeDogrulamaTests.cs](tests/MaviIz.Tests/ArayuzVeDogrulamaTests.cs) | `HomeController.RolHizliIslemleriniOlustur`, `EvcilHayvanFormViewModel.Validate`, `HizmetFormViewModel.Validate`, `ModelBindingMessageProvider`, `site.js` `pozitifkilo`/`ucrettl` | Ziyaretçi, Admin, Veteriner ve Üye girişinden sonra ana ekranda role özgü en sık kullanılan işlemlerin sunulması; tüm formlarda hem `jQuery Validate` (Türkçe iletiler, `pozitifkilo`, `ucrettl`, `is-invalid`) hem `Program.cs` `ModelBindingMessageProvider` + `IValidatableObject` sunucu denetimleriyle `4,5 kg` / `350,50 TL` kabul edilip `-4,5 kg` / `0 dk` / `-50 TL` girdilerinin JS açık ve kapalıyken reddedilmesi; silme, boş liste ve `390×844` mobil görünüm düzeni. | `dotnet test` (`ArayuzVeDogrulamaTests` 4/4, toplam 84/84) ve gerçek Chrome üzerinde `1280×800` + `390×844` (`scrollWidth <= innerWidth`, JS açık/kapalı `-4,5` reddi, `4,5 kg` kaydı, mobilde randevu alma ve veteriner onayı) |
| Uçtan Uca Yetki, Randevu ve MCP Testleri | [UctanUcaKlinikSenaryoTests.cs](tests/MaviIz.Tests/UctanUcaKlinikSenaryoTests.cs), [RandevuServisiTests.cs](tests/MaviIz.Tests/RandevuServisiTests.cs), [McpRandevuOlusturmaTests.cs](tests/MaviIz.Tests/McpRandevuOlusturmaTests.cs) | `UctanUcaKlinikSenaryoTests` (4 senaryo), `AyniDosyadaBagimsizServisAc`, `YalitilmisKlinikFabrikasi` | İki üye, iki veteriner, bir admin ve sabit saat (`SabitZamanSaglayici`) içeren yalıtılmış geçici SQLite dosyalarıyla uçtan uca doğrulama: MCP ile oluşturulan kaydın MVC'de `Bekliyor` görünmesi ve REST çakışmasında `409` alması; ilgisiz hekimin onaylayamaması; ikinci sahibin REST/MVC detayı için `404` alması ve MCP aşı izolasyonu; reddedilen saatin yeniden açılması, bitişe bitişik saatin alınması, fiyat değişikliğinin eski ciroyu (`60.000` kuruş) etkilememesi ve aynı SQLite dosyasına iki ayrı bağlantıyla eşzamanlı isteklerin tek satır bırakması. | Ardışık iki `dotnet test` çalıştırmasında **88/88** geçme (0 başarısız, 0 atlanan) ve veritabanı satır sayısı (`CountAsync`) doğrulamaları |
| Uygulama Ekranları, API ve MCP Gösterimleri | [README.md](README.md), [docs/gorseller/](docs/gorseller/08-mcp-inspector-randevu-olustur.png) | `Uygulama Ekranları, REST API ve MCP Gösterimleri` (`randevuId: 2` eşleşmesi) | Kişisel veri içermeyen yapay örneklerle canlı çalıştırılan uygulamadan Admin Hizmetler, Üye Randevu Detayı, Veteriner Onay/Muayene ve Aşı Geçmişi ekranlarının alınması; gerçek `MCP Inspector v2.13.0` Web UI üzerinden araç listesi ile üç aracın çalıştırılıp `randevuId: 2` kaydının `GET /api/randevular/2` ve `/Randevularim/Detay/2` ile eşleştirilmesi; gerçek `POST /api/randevular` (`201 Created` + `Location`) isteği ve tüm göreli görsellerin GitHub üzerinde doğrulanması. | `docs/gorseller/01–08` PNG okunurluk denetimi, maskelenmiş REST `201 Created` + `Location` ve GitHub `raw.githubusercontent.com` HTTP `200` görsel kontrolleri |
