using System.ComponentModel;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MaviIz.Web.Services;

namespace MaviIz.Web.Mcp;

/// <summary>
/// Yapay zekâ asistanlarının ve MCP istemcilerinin (<c>/mcp</c> Streamable HTTP) MVC ve REST API
/// ile aynı ortak iş servislerini kullanarak randevu uygunluğunu ve oturumdaki üyenin evcil
/// hayvan aşı takvimini okuyabilmesini sağlayan yetkili MCP araçları sınıfı.
/// </summary>
/// <remarks>
/// Kimlik doğrulama ve kapsam modeli:
/// Bu araçların bağlı olduğu <c>/mcp</c> uç noktası <c>Program.cs</c> içinde
/// <c>MapMcp("/mcp").RequireAuthorization(KimlikPolitikalari.McpUyeBearer)</c> ile korunur.
/// Araçlar durumsuz (stateless) HTTP taşıma kipinde her istek için geçerli
/// <c>Authorization: Bearer &lt;belirteç&gt;</c> başlığından çözülen <c>ClaimsPrincipal</c>
/// kimliğiyle çalışır; iş kuralları araçlarda tekrar yazılmaz, doğrudan ortak P08 ve P12
/// servislerine devredilir.
/// </remarks>
[McpServerToolType]
public sealed class MaviIzMcpAraclari
{
    private static readonly JsonSerializerOptions TurkceJsonSecenekleri = new()
    {
        Encoder = JavaScriptEncoder.Create(
            UnicodeRanges.BasicLatin,
            UnicodeRanges.Latin1Supplement,
            UnicodeRanges.LatinExtendedA),
        WriteIndented = false
    };

    private readonly IRandevuUygunlukServisi _uygunlukServisi;
    private readonly IAsiKaydiServisi _asiServisi;
    private readonly IKlinikSaatServisi _saatServisi;

    /// <summary>
    /// Ortak uygunluk, aşı takvimi ve klinik saat servislerini bağımlılık enjeksiyonuyla alır.
    /// </summary>
    public MaviIzMcpAraclari(
        IRandevuUygunlukServisi uygunlukServisi,
        IAsiKaydiServisi asiServisi,
        IKlinikSaatServisi saatServisi)
    {
        _uygunlukServisi = uygunlukServisi;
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

    private static CallToolResult HataSonucu(string hataMesaji) => new()
    {
        IsError = true,
        Content =
        [
            new TextContentBlock
            {
                Text = JsonSerializer.Serialize(new { hata = hataMesaji }, TurkceJsonSecenekleri)
            }
        ]
    };
}
