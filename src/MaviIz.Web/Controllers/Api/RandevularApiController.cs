using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using MaviIz.Web.Models.Api;
using MaviIz.Web.Models.Randevularim;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

namespace MaviIz.Web.Controllers.Api;

/// <summary>
/// Üye rolü için kısa ömürlü Identity bearer belirteciyle randevu oluşturma (<c>POST /api/randevular</c>)
/// ve hayvan sahibi, atanmış veteriner ya da Admin için yetkili detay okuma (<c>GET /api/randevular/{id}</c>)
/// REST API uçlarını yönetir.
/// </summary>
[ApiController]
[Route("api/randevular")]
public sealed class RandevularApiController : ControllerBase
{
    private static readonly Regex SaatDilimiSonEkiDeseni =
        new(@"(Z|[+-]\d{2}:?\d{2})$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly IRandevuServisi _randevuServisi;
    private readonly IKlinikSaatServisi _saatServisi;

    /// <summary>
    /// Ortak randevu iş servisini ve klinik saat dönüştürücüsünü alır.
    /// </summary>
    public RandevularApiController(
        IRandevuServisi randevuServisi,
        IKlinikSaatServisi saatServisi)
    {
        _randevuServisi = randevuServisi;
        _saatServisi = saatServisi;
    }

    /// <summary>
    /// Üye rolündeki kullanıcının kısa ömürlü Identity bearer belirteciyle yeni bir
    /// <c>Bekliyor</c> randevusu oluşturmasını sağlar; P09 servis sonuçlarını HTTP
    /// durum kodlarına (<c>201</c>/<c>Location</c>, <c>400</c>, <c>404</c>, <c>409</c>) eşler.
    /// </summary>
    /// <param name="istek">Hayvan, hizmet, hekim ve saat dilimi içeren ISO 8601 başlangıç bilgisi.</param>
    /// <param name="iptal">İptal belirteci.</param>
    [HttpPost]
    [Authorize(Policy = KimlikPolitikalari.YalnizBearer, Roles = Roller.Uye)]
    [ProducesResponseType(typeof(RandevuDetayApiDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiHataDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiHataDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiHataDto), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RandevuOlustur(
        [FromBody] RandevuOlusturApiIstegiDto? istek,
        CancellationToken iptal = default)
    {
        if (istek is null)
        {
            return BadRequest(new ApiHataDto("Randevu oluşturma isteği gövdesi boş olamaz."));
        }

        if (!istek.HayvanId.HasValue || istek.HayvanId.Value <= 0)
        {
            return BadRequest(new ApiHataDto("Geçerli bir hayvan kimliği (hayvanId) belirtilmelidir."));
        }

        if (!istek.HizmetId.HasValue || istek.HizmetId.Value <= 0)
        {
            return BadRequest(new ApiHataDto("Geçerli bir hizmet kimliği (hizmetId) belirtilmelidir."));
        }

        if (!istek.HekimId.HasValue || istek.HekimId.Value <= 0)
        {
            return BadRequest(new ApiHataDto("Geçerli bir hekim kimliği (hekimId) belirtilmelidir."));
        }

        var temizBaslangic = istek.Baslangic?.Trim();
        if (string.IsNullOrWhiteSpace(temizBaslangic) ||
            !SaatDilimiSonEkiDeseni.IsMatch(temizBaslangic) ||
            !DateTimeOffset.TryParse(
                temizBaslangic,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var baslangicOffset))
        {
            return BadRequest(new ApiHataDto(
                "Başlangıç zamanı saat dilimi içeren geçerli bir ISO 8601 değeri olmalıdır (ör. 2026-12-14T10:30:00+03:00)."));
        }

        var yerelBaslangic = _saatServisi.UtcDenYereleCevir(baslangicOffset.UtcDateTime);
        if (yerelBaslangic.Second != 0 || yerelBaslangic.Millisecond != 0)
        {
            return BadRequest(new ApiHataDto(
                "Randevu başlangıç zamanı saniye içermemeli ve 15 dakikalık başlangıç adımlarına uymalıdır."));
        }

        // Kullanıcı kimliği (SahipId), ücret, süre ve başlangıç durumu (Bekliyor) burada asla
        // istemci isteğinden okunmaz; ortak P09 servisi oturumdaki bearer taleplerinden ve
        // veritabanındaki güncel hizmet tarifesinden güvenle hesaplar.
        var sonuc = await _randevuServisi.RandevuOlusturAsync(
            new RandevuOlusturmaIstegi(
                istek.HayvanId.Value,
                istek.HizmetId.Value,
                istek.HekimId.Value,
                DateOnly.FromDateTime(yerelBaslangic),
                TimeOnly.FromDateTime(yerelBaslangic)),
            iptal);

        // P09 servis sonuçlarının HTTP durum kodlarına eşlenmesi:
        // 1) Basarili -> 201 Created + Location başlığı:
        //    Yeni kayıt oluştuğunda istemciye aynı kaydı GET /api/randevular/{id} adresinden
        //    yeniden okuyabilmesi için Location başlığı ile birlikte CreatedAtAction (201) dönülür.
        if (sonuc.BasariliMi && sonuc.Veri is not null)
        {
            var dto = DtoyaCevir(sonuc.Veri);
            return CreatedAtAction(
                nameof(RandevuDetayiGetir),
                new { id = dto.Id },
                dto);
        }

        // 2) Cakisma -> 409 Conflict:
        //    Aynı hekimin seçilen saat aralığı (ör. Bekliyor veya Onaylandi bir randevu yüzünden)
        //    yazma kilidi sırasında dolu bulunursa istemcinin seçtiği saatin çakıştığını açıkça
        //    bildirmek için 409 Conflict döndürülür.
        return sonuc.Durum switch
        {
            IslemDurumu.Cakisma => Conflict(new ApiHataDto(sonuc.HataMesaji ?? "Seçilen saat aralığı dolu.")),
            IslemDurumu.Bulunamadi => NotFound(new ApiHataDto(sonuc.HataMesaji ?? "İstenen kayıt bulunamadı.")),
            IslemDurumu.Yetkisiz => StatusCode(
                StatusCodes.Status403Forbidden,
                new ApiHataDto(sonuc.HataMesaji ?? "Bu işlem için yetkiniz bulunmuyor.")),
            _ => BadRequest(new ApiHataDto(sonuc.HataMesaji ?? "Randevu oluşturma isteği geçersiz."))
        };
    }

    /// <summary>
    /// Hayvan sahibi, randevuya atanmış veteriner hekim ya da Admin için tek randevu ayrıntısını
    /// döndürür; hem kısa ömürlü bearer belirteciyle hem yetkili tarayıcı çereziyle çalışır.
    /// </summary>
    /// <param name="id">Randevu kimliği.</param>
    /// <param name="iptal">İptal belirteci.</param>
    [HttpGet("{id:int}")]
    [Authorize(Policy = KimlikPolitikalari.CerezVeyaBearer)]
    [ProducesResponseType(typeof(RandevuDetayApiDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiHataDto), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiHataDto), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RandevuDetayiGetir(
        int id,
        CancellationToken iptal = default)
    {
        var sonuc = await _randevuServisi.YetkiliRandevuDetayiniGetirAsync(id, iptal);

        if (sonuc.BasariliMi && sonuc.Veri is not null)
        {
            return Ok(DtoyaCevir(sonuc.Veri));
        }

        return sonuc.Durum switch
        {
            IslemDurumu.Bulunamadi => NotFound(new ApiHataDto(sonuc.HataMesaji ?? "İstenen randevu kaydı bulunamadı.")),
            IslemDurumu.Yetkisiz => StatusCode(
                StatusCodes.Status403Forbidden,
                new ApiHataDto(sonuc.HataMesaji ?? "Bu randevu ayrıntısını görüntülemek için yetkiniz bulunmuyor.")),
            _ => BadRequest(new ApiHataDto(sonuc.HataMesaji ?? "Randevu ayrıntısı okunamadı."))
        };
    }

    private RandevuDetayApiDto DtoyaCevir(RandevuDetayBilgisi detay)
    {
        var baslangicIso = _saatServisi.UtcDenYerelOffseteCevir(detay.BaslangicUtc)
            .ToString("O", CultureInfo.InvariantCulture);
        var bitisIso = _saatServisi.UtcDenYerelOffseteCevir(detay.BitisUtc)
            .ToString("O", CultureInfo.InvariantCulture);

        return new RandevuDetayApiDto(
            detay.Id,
            detay.EvcilHayvanId,
            detay.EvcilHayvanAdi,
            detay.EvcilHayvanTur,
            detay.EvcilHayvanIrk,
            detay.HizmetId,
            detay.HizmetAdi,
            detay.VeterinerId,
            detay.VeterinerAdSoyad,
            detay.VeterinerUnvan,
            detay.KlinikYerelTarihi.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            baslangicIso,
            bitisIso,
            $"{detay.BaslangicSaati:HH\\:mm}–{detay.BitisSaati:HH\\:mm}",
            _saatServisi.SaatDilimiKimligi,
            detay.GecerliSureDakika,
            detay.GecerliUcretKurus,
            ParaBirimiDonusturucu.KurustanTlMetnine(detay.GecerliUcretKurus),
            RandevuDurumuYardimcisi.TurkceEtiket(detay.Durum),
            detay.MuayeneNotuIcerik,
            detay.TedaviOnerisi);
    }
}
