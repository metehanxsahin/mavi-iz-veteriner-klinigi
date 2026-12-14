using System.ComponentModel;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MaviIz.Web.Models.Randevularim;
using MaviIz.Web.Services;

namespace MaviIz.Web.Mcp;

/// <summary>
/// Yapay zekâ asistanlarının ve MCP istemcilerinin (<c>/mcp</c> Streamable HTTP) MVC ve REST API
/// ile aynı ortak iş servislerini kullanarak randevu uygunluğunu, oturumdaki üyenin evcil
/// hayvan aşı takvimini okuyabilmesini ve yeni randevu oluşturabilmesini sağlayan yetkili MCP
/// araçları sınıfı.
/// </summary>
/// <remarks>
/// Kimlik doğrulama ve kapsam modeli:
/// Bu araçların bağlı olduğu <c>/mcp</c> uç noktası <c>Program.cs</c> içinde
/// <c>MapMcp("/mcp").RequireAuthorization(KimlikPolitikalari.McpUyeBearer)</c> ile korunur.
/// Araçlar durumsuz (stateless) HTTP taşıma kipinde her istek için geçerli
/// <c>Authorization: Bearer &lt;belirteç&gt;</c> başlığından çözülen <c>ClaimsPrincipal</c>
/// kimliğiyle çalışır; iş kuralları araçlarda tekrar yazılmaz, doğrudan ortak P08, P09 ve P12
/// servislerine devredilir.
/// </remarks>
[McpServerToolType]
public sealed class MaviIzMcpAraclari
{
    private static readonly Regex SaatDilimiSonEkiDeseni =
        new(@"(Z|[+-]\d{2}:?\d{2})$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly JsonSerializerOptions TurkceJsonSecenekleri = new()
    {
        Encoder = JavaScriptEncoder.Create(
            UnicodeRanges.BasicLatin,
            UnicodeRanges.Latin1Supplement,
            UnicodeRanges.LatinExtendedA),
        WriteIndented = false
    };

    private readonly IRandevuUygunlukServisi _uygunlukServisi;
    private readonly IRandevuServisi _randevuServisi;
    private readonly IAsiKaydiServisi _asiServisi;
    private readonly IKlinikSaatServisi _saatServisi;

    /// <summary>
    /// Ortak uygunluk, randevu yazma, aşı takvimi ve klinik saat servislerini bağımlılık enjeksiyonuyla alır.
    /// </summary>
    public MaviIzMcpAraclari(
        IRandevuUygunlukServisi uygunlukServisi,
        IRandevuServisi randevuServisi,
        IAsiKaydiServisi asiServisi,
        IKlinikSaatServisi saatServisi)
    {
        _uygunlukServisi = uygunlukServisi;
        _randevuServisi = randevuServisi;
        _asiServisi = asiServisi;
        _saatServisi = saatServisi;
    }

    /// <summary>
    /// Seçilen hizmet ve klinik yerel tarihi için P08 uygunluk servisinden yalnız boş saati
    /// bulunan yetkin hekimleri ve 15 dakikalık başlangıç seçeneklerini döndürür.
    /// </summary>
    /// <remarks>
    /// Kişisel hasta gizliliği ve kapsam aktarımı:
    /// Çağrıyı yapan üyenin kimliği <c>/mcp</c> uç noktasında <c>McpUyeBearer</c> politikasıyla
    /// doğrulandıktan sonra bu metot doğrudan ortak P08 servisi
    /// (<see cref="IRandevuUygunlukServisi.UygunSaatleriHesaplaAsync"/>) üzerinden hesaplama yapar.
    /// Çıktıda yalnızca yetkin ve o gün gerçekten boş saati olan hekimlerin açık başlangıç aralıkları
    /// döner; başka hayvan sahiplerinin randevuları, dolu saat sebepleri veya hasta adları asla yer almaz.
    /// </remarks>
    [McpServerTool(Name = "uygun_saatler", ReadOnly = true, Idempotent = true)]
    [Description("Seçilen klinik hizmeti ve İstanbul yerel tarihi (YYYY-AA-GG) için yalnızca boş hekimleri ve 15 dakikalık uygun başlangıç saatlerini listeler. Kişisel hasta veya başka randevu verisi içermez.")]
    public async Task<CallToolResult> UygunSaatleriGetirAsync(
        [Description("Uygun saatleri sorgulanacak klinik hizmetinin sayısal kimliği (ör. 1).")]
        int hizmetId,
        [Description("Europe/Istanbul saat diliminde YYYY-AA-GG biçiminde yerel klinik tarihi (ör. 2026-12-21).")]
        string tarih,
        CancellationToken iptal = default)
    {
        if (hizmetId <= 0)
        {
            return HataSonucu("Geçerli ve pozitif bir hizmet kimliği (hizmetId) belirtilmelidir.");
        }

        var temizTarih = (tarih ?? string.Empty).Trim();
        if (!DateOnly.TryParseExact(
                temizTarih,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var klinikYerelTarihi))
        {
            return HataSonucu("Tarih parametresi YYYY-AA-GG biçiminde olmalıdır (ör. 2026-12-21).");
        }

        var sonuc = await _uygunlukServisi.UygunSaatleriHesaplaAsync(
            hizmetId,
            klinikYerelTarihi,
            haricTutulacakRandevuId: null,
            iptal);

        if (!sonuc.BasariliMi || sonuc.Veri is null)
        {
            return HataSonucu(sonuc.HataMesaji ?? "Uygun randevu saatleri hesaplanamadı.");
        }

        var veri = sonuc.Veri;
        var ucretTlMetni = ParaBirimiDonusturucu.KurustanTlMetnine(veri.UcretKurus);

        // Yalnız gerçekten boş başlangıç saati bulunan yetkin hekimler ve boş aralıkları döndürülür.
        var bosHekimler = veri.Hekimler
            .Where(h => h.UygunSaatler.Count > 0)
            .Select(h => new
            {
                hekimId = h.VeterinerId,
                adSoyad = h.AdSoyad,
                unvan = h.Unvan,
                uygunSaatler = h.UygunSaatler.Select(s => new
                {
                    baslangic = s.BaslangicSaati.ToString("HH:mm", CultureInfo.InvariantCulture),
                    bitis = s.BitisSaati.ToString("HH:mm", CultureInfo.InvariantCulture),
                    etiket = $"{s.BaslangicSaati:HH\\:mm}–{s.BitisSaati:HH\\:mm}",
                    baslangicIso = _saatServisi.UtcDenYerelOffseteCevir(s.BaslangicUtc)
                        .ToString("O", CultureInfo.InvariantCulture)
                }).ToList()
            })
            .ToList();

        return BasariliSonuc(new
        {
            hizmetId = veri.HizmetId,
            hizmetAdi = veri.HizmetAdi,
            sureDakika = veri.SureDakika,
            ucretKurus = veri.UcretKurus,
            ucretTlMetni,
            klinikYerelTarihi = veri.KlinikYerelTarihi.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            saatDilimi = veri.SaatDilimi,
            bosSaatVarMi = bosHekimler.Count > 0,
            uygunHekimler = bosHekimler
        });
    }

    /// <summary>
    /// Oturumdaki üyenin evcil hayvanı için P12 servisi üzerinden geçmiş aşı kayıtlarını ve
    /// bugünden itibaren yaklaşan aşı dozlarını döndürür.
    /// </summary>
    /// <remarks>
    /// Kullanıcı kapsamının servise aktarılması ve aynı adlı hayvan izolasyonu:
    /// 1) Bu araç parametre olarak asla kullanıcı kimliği (<c>SahipId</c>) almaz. <c>/mcp</c>
    ///    uç noktası <c>Authorization: Bearer &lt;belirteç&gt;</c> başlığını doğrulayıp
    ///    <c>HttpContext.User</c> taleplerini doldurur; enjekte edilen <see cref="IAsiKaydiServisi"/>
    ///    oturumdaki üyenin gerçek kimliğini <c>IOturumKullaniciServisi.ZorunluKullaniciIdGetir()</c>
    ///    üzerinden okuyarak sorguyu <c>h.SahipId == sahipId</c> koşuluyla sınırlar.
    /// 2) İki ayrı üyede "Çakıl" adlı hayvan bulunduğunda her üyenin çağrısı yalnızca kendi
    ///    Çakıl'ını görür; diğer üyenin hayvanının adı veya kimliği aday listesine dahi girmez.
    ///    Yalnızca aynı oturumdaki üyenin kendi hesabında birden fazla "Çakıl" varsa seçim yapması
    ///    için kendi adayları arasından <c>hayvanId</c> istenir.
    /// </remarks>
    [McpServerTool(Name = "asi_takvimi", ReadOnly = true, Idempotent = true)]
    [Description("Oturumdaki üyenin evcil hayvanına ait geçmiş aşıları ve bugünden itibaren yaklaşan doz takvimini getirir. Aynı üyede aynı adlı birden fazla hayvan varsa yalnız o üyenin adayları arasından hayvanId ile seçim ister.")]
    public async Task<CallToolResult> AsiTakvimiGetirAsync(
        [Description("Aşı geçmişi ve sonraki dozu sorgulanacak evcil hayvanın adı (ör. Çakıl).")]
        string? hayvanAdi = null,
        [Description("Aynı üyede aynı adlı birden fazla hayvan bulunduğunda kesin seçim için evcil hayvan kimliği.")]
        int? hayvanId = null,
        CancellationToken iptal = default)
    {
        var sonuc = await _asiServisi.UyeninHayvanAsiTakviminiAdaGoreGetirAsync(hayvanAdi, hayvanId, iptal);
        if (!sonuc.BasariliMi || sonuc.Veri is null)
        {
            return HataSonucu(sonuc.HataMesaji ?? "Aşı takvimi sorgulanamadı.");
        }

        var veri = sonuc.Veri;
        if (veri.Takvim is null)
        {
            // Aynı üyenin hesabında aynı adla birden fazla hayvan eşleştiği için yalnız o üyenin adayları döndürülür.
            return BasariliSonuc(new
            {
                secimGerekli = true,
                mesaj = "Hesabınızda aynı adlı birden fazla evcil hayvan bulundu. Lütfen adaylardan biri için hayvanId belirterek tekrar çağırın.",
                adaylar = veri.EslesenAdaylar.Select(a => new
                {
                    hayvanId = a.Id,
                    ad = a.Ad,
                    tur = a.Tur,
                    irk = a.Irk
                }).ToList()
            });
        }

        var takvim = veri.Takvim;
        return BasariliSonuc(new
        {
            secimGerekli = false,
            hayvanId = takvim.EvcilHayvanId,
            hayvanAdi = takvim.EvcilHayvanAdi,
            tur = takvim.Tur,
            irk = takvim.Irk,
            klinikBugunu = takvim.KlinikBugunu.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            saatDilimi = takvim.SaatDilimi,
            gecmisAsilar = takvim.GecmisAsilar.Select(a => new
            {
                asiKaydiId = a.Id,
                asiAdi = a.AsiAdi,
                uygulamaTarihi = a.UygulamaTarihi.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                sonrakiDozTarihi = a.SonrakiDozTarihi?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                veterinerAdSoyad = a.VeterinerAdSoyad,
                notlar = a.Notlar
            }).ToList(),
            yaklasanDozlar = takvim.YaklasanDozlar.Select(a => new
            {
                asiKaydiId = a.Id,
                asiAdi = a.AsiAdi,
                uygulamaTarihi = a.UygulamaTarihi.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                sonrakiDozTarihi = a.SonrakiDozTarihi?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                veterinerAdSoyad = a.VeterinerAdSoyad,
                notlar = a.Notlar
            }).ToList()
        });
    }

    /// <summary>
    /// Oturumdaki doğrulanmış üye adına ortak randevu servisini kullanarak <c>Bekliyor</c>
    /// durumunda yeni bir randevu oluşturur.
    /// </summary>
    /// <remarks>
    /// İnce giriş noktası mimarisi:
    /// Bu yazma aracı iş kurallarını asla kopyalamayan ince bir giriş noktasıdır. Yalnızca
    /// parametrelerin temel sözdizimini (pozitif kimlikler ve saat dilimli ISO 8601 başlangıç
    /// biçimi) doğrular; kullanıcı kimliğini parametre olarak almaz, bunun yerine <c>/mcp</c>
    /// uç noktasında <c>Authorization: Bearer</c> başlığıyla doğrulanmış kimliği kullanan
    /// ortak randevu servisine doğrudan devreder.
    /// </remarks>
    [McpServerTool(Name = "randevu_olustur", ReadOnly = false, Destructive = false, Idempotent = false)]
    [Description("Oturumdaki üyenin evcil hayvanı için uygun bir hizmet, hekim ve başlangıç saatine Bekliyor durumunda yeni randevu oluşturur. Başarıda randevuId ve durumu, çakışmada nedenini açıklayan araç hatası döndürür.")]
    public async Task<CallToolResult> RandevuOlusturAsync(
        [Description("Randevu alınacak, oturumdaki üyeye ait evcil hayvanın kimliği.")]
        int hayvanId,
        [Description("Talep edilen klinik hizmetinin kimliği (ör. 1).")]
        int hizmetId,
        [Description("uygun_saatler çıktısından seçilen yetkin veteriner hekim kimliği.")]
        int hekimId,
        [Description("uygun_saatler aracından seçilen, saat dilimi içeren ISO 8601 başlangıç zamanı (ör. 2026-12-21T10:30:00+03:00).")]
        string baslangic,
        CancellationToken iptal = default)
    {
        if (hayvanId <= 0)
        {
            return HataSonucu("Geçerli ve pozitif bir hayvan kimliği (hayvanId) belirtilmelidir.", "GecersizGirdi");
        }

        if (hizmetId <= 0)
        {
            return HataSonucu("Geçerli ve pozitif bir hizmet kimliği (hizmetId) belirtilmelidir.", "GecersizGirdi");
        }

        if (hekimId <= 0)
        {
            return HataSonucu("Geçerli ve pozitif bir hekim kimliği (hekimId) belirtilmelidir.", "GecersizGirdi");
        }

        var temizBaslangic = (baslangic ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(temizBaslangic) ||
            !SaatDilimiSonEkiDeseni.IsMatch(temizBaslangic) ||
            !DateTimeOffset.TryParse(
                temizBaslangic,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var baslangicOffset))
        {
            return HataSonucu(
                "Başlangıç zamanı saat dilimi içeren geçerli bir ISO 8601 değeri olmalıdır (ör. 2026-12-21T10:30:00+03:00).",
                "GecersizGirdi");
        }

        var yerelBaslangic = _saatServisi.UtcDenYereleCevir(baslangicOffset.UtcDateTime);
        if (yerelBaslangic.Second != 0 || yerelBaslangic.Millisecond != 0)
        {
            return HataSonucu(
                "Randevu başlangıç zamanı saniye içermemeli ve 15 dakikalık başlangıç adımlarına uymalıdır.",
                "GecersizGirdi");
        }

        // Ortak P09 randevu servisi bağlantısı:
        // MVC (RandevularimController) ve REST API (RandevularApiController) da bire bir aynı
        // IRandevuServisi.RandevuOlusturAsync kuralını çağırır. Hayvan sahipliği (SahipId)
        // oturumdaki bearer taleplerinden doğrulanır; ücret ve süre güncel hizmetten sunucuda
        // hesaplanır; uygunluk denetimi ve yazma işlemi aynı SQLite BEGIN IMMEDIATE yazma kilidi
        // altında çalıştığından MCP üzerinden alınan randevu web/REST randevularıyla çakışamaz.
        var sonuc = await _randevuServisi.RandevuOlusturAsync(
            new RandevuOlusturmaIstegi(
                hayvanId,
                hizmetId,
                hekimId,
                DateOnly.FromDateTime(yerelBaslangic),
                TimeOnly.FromDateTime(yerelBaslangic)),
            iptal);

        // Başarı ve araç hatası üretimi:
        // Servisten dönen IslemSonucu nesnesi başarısızsa (ör. Cakisma: başka oturum/kanal aynı
        // veya örtüşen saati doldurduysa, ya da hayvan bulunamadıysa/yetkisizse) IsError = true
        // ile gerçek servis açıklamasını ve hata nedenini içeren bir MCP araç hatası döndürülür.
        if (!sonuc.BasariliMi || sonuc.Veri is null)
        {
            var neden = sonuc.Durum switch
            {
                IslemDurumu.Cakisma => "Cakisma",
                IslemDurumu.Bulunamadi => "Bulunamadi",
                IslemDurumu.Yetkisiz => "Yetkisiz",
                _ => "GecersizGirdi"
            };

            return HataSonucu(sonuc.HataMesaji ?? "Randevu oluşturulamadı.", neden);
        }

        // İşlem başarılıysa yeni oluşturulan kaydın gerçek veritabanı kimliği (randevuId),
        // Bekliyor durumu ve sunucuda sabitlenen zaman/ücret alanları IsError = false ile döndürülür;
        // aynı kimlik REST (/api/randevular/{id}) ve MVC (/Randevularim/Detay/{id}) ile bire bir eşleşir.
        var detay = sonuc.Veri;
        var detayBaslangicIso = _saatServisi.UtcDenYerelOffseteCevir(detay.BaslangicUtc)
            .ToString("O", CultureInfo.InvariantCulture);
        var detayBitisIso = _saatServisi.UtcDenYerelOffseteCevir(detay.BitisUtc)
            .ToString("O", CultureInfo.InvariantCulture);

        return BasariliSonuc(new
        {
            randevuId = detay.Id,
            durum = RandevuDurumuYardimcisi.TurkceEtiket(detay.Durum),
            hayvanId = detay.EvcilHayvanId,
            hayvanAdi = detay.EvcilHayvanAdi,
            hizmetId = detay.HizmetId,
            hizmetAdi = detay.HizmetAdi,
            hekimId = detay.VeterinerId,
            hekimAdSoyad = detay.VeterinerAdSoyad,
            tarih = detay.KlinikYerelTarihi.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            baslangic = detayBaslangicIso,
            bitis = detayBitisIso,
            saatAraligi = $"{detay.BaslangicSaati:HH\\:mm}–{detay.BitisSaati:HH\\:mm}",
            saatDilimi = _saatServisi.SaatDilimiKimligi,
            sureDakika = detay.GecerliSureDakika,
            ucretKurus = detay.GecerliUcretKurus,
            ucretTlMetni = ParaBirimiDonusturucu.KurustanTlMetnine(detay.GecerliUcretKurus)
        });
    }

    private static CallToolResult BasariliSonuc(object veri) => new()
    {
        IsError = false,
        Content =
        [
            new TextContentBlock
            {
                Text = JsonSerializer.Serialize(veri, TurkceJsonSecenekleri)
            }
        ]
    };

    private static CallToolResult HataSonucu(string hataMesaji, string? neden = null)
    {
        object payload = neden is null
            ? new { hata = hataMesaji }
            : new { hata = hataMesaji, neden };

        return new CallToolResult
        {
            IsError = true,
            Content =
            [
                new TextContentBlock
                {
                    Text = JsonSerializer.Serialize(payload, TurkceJsonSecenekleri)
                }
            ]
        };
    }
}
