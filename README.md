# Mavi İz Veteriner Kliniği – Randevu ve Hasta Takip Sistemi

- **Öğrenci:** b251200353 · Metehan Şahin
- **Ders ve Grup:** Web Programlama · Ders grubu A
- **GitHub Bağlantısı:** https://github.com/metehanxsahin/mavi-iz-veteriner-klinigi

## Proje Özeti

Mavi İz Veteriner Kliniği – Randevu ve Hasta Takip Sistemi, tek bir veteriner kliniğinde sunulan sağlık ve bakım hizmetlerinin, hekim uzmanlık ve müsaitlik saatlerinin, evcil hayvanların muayene ve aşı geçmişlerinin ve çakışmasız randevu planlamasının tek merkezden yönetilmesini sağlar. ASP.NET Core MVC (.NET 10 LTS), Entity Framework Core (SQLite, Code First), LINQ tabanlı REST API ve Model Context Protocol (MCP) sunucusu aynı ortak servis katmanını çağırır; böylece bir hayvan sahibi yapay zekâ asistanına **“Çakıl’ın bir sonraki aşısı ne zaman?”** diye sorduğunda, asistan cevabı doğrudan kliniğin yetkili kayıtlarından alır.

Uygulama rol tabanlı yetkilendirme ile üç kullanıcı rolünü birbirinden ayırır. **Admin**, kliniğin çalışma saatlerini, sunduğu hizmetlerin süre ve ücretlerini, veteriner hekim profillerini ve LINQ tabanlı hizmet/ciro raporlarını yönetir; **Veteriner**, yalnızca kendisine atanmış bekleyen randevuları onaylar veya reddeder, tamamlanan randevular için muayene notu ve aşı kaydı girer; **Üye (Hayvan Sahibi)** ise yalnızca kendi evcil hayvanlarını kaydeder, hizmet süresine uygun hekim saatlerine randevu oluşturur ve hayvanlarının geçmiş muayene ile yaklaşan aşı takvimini görüntüler.

## Kod Rehberi

`git commit` komutu seçilen dosyaların doğrulanmış bir anlık görüntüsünü yerel `.git` deposundaki `main` dalına kalıcı bir SHA kimliğiyle yazar; bu aşamada değişiklik henüz yalnız geliştirme bilgisayarındadır. `git push` komutu ise bu yerel commit’i GitHub üzerindeki herkese açık `metehanxsahin/mavi-iz-veteriner-klinigi` deposunun `main` dalına aktarır; böylece ilk sürümden itibaren proje açıklaması uzakta yayımlanırken `.gitignore` kuralları derleme çıktılarını, yerel SQLite veritabanını ve gizli ayarları depo dışında tutar.

| Bölüm | Dosya | Sembol / Kapsam | İş Kuralı ve Tasarım Kararı | Doğrulama Kanıtı |
| --- | --- | --- | --- | --- |
| Depo ve Yapılandırma | [README.md](README.md), [.gitignore](.gitignore) | `Proje Özeti`, `.gitignore` dışlama grupları | İlk sürümde proje başlığı, öğrenci bilgileri ve üç rol tanımlanır; yerel SQLite (`.db`, `-wal`, `-shm`), derleme çıktıları ve gizli ayarlar dışlanırken `docs/gorseller/` altındaki rapor görselleri takibe açık tutulur. | Kök commit’teki `README.md` içeriği ve `origin/main` SHA doğrulaması |
