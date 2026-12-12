using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MaviIz.Web.Models.Api;
using MaviIz.Web.Security;
using MaviIz.Web.Services;

namespace MaviIz.Web.Controllers.Api;

/// <summary>
/// Admin rolündeki yöneticilerin seçilen iki dahil yerel tarih arasındaki tamamlanmış
/// hizmet adet ve cirolarını JSON olarak almasını sağlayan REST API denetleyicisi.
/// </summary>
[ApiController]
[Authorize(Policy = KimlikPolitikalari.CerezVeyaBearer, Roles = Roller.Admin)]
[Route("api/raporlar")]
public sealed class RaporlarApiController : ControllerBase
{
    private readonly IHizmetRaporServisi _raporServisi;

    /// <summary>
    /// Hizmet ciro rapor servisini bağımlılık enjeksiyonuyla alır.
    /// </summary>
    public RaporlarApiController(IHizmetRaporServisi raporServisi)
    {
        _raporServisi = raporServisi;
    }

    /// <summary>
    /// Her iki yerel tarihi (<c>baslangic</c> ve <c>bitis</c>) dahil sayarak tamamlanmış
    /// randevuları hizmete göre toplar; kayıt bulunmayan aralıkta <c>200 []</c>, ters veya
    /// geçersiz tarih aralığında <c>400</c> döndürür.
    /// </summary>
    /// <param name="baslangic">Dahil başlangıç yerel klinik tarihi (<c>yyyy-MM-dd</c>).</param>
    /// <param name="bitis">Dahil bitiş yerel klinik tarihi (<c>yyyy-MM-dd</c>).</param>
    /// <param name="iptal">İptal belirteci.</param>
    [HttpGet("hizmetler")]
    [ProducesResponseType(typeof(IReadOnlyList<HizmetCiroRaporApiDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiHataDto), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> HizmetCiroRaporuGetir(
        [FromQuery] string? baslangic,
        [FromQuery] string? bitis,
        CancellationToken iptal = default)
    {
        if (string.IsNullOrWhiteSpace(baslangic) ||
            !DateOnly.TryParseExact(
                baslangic.Trim(),
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var baslangicTarihi))
        {
            return BadRequest(new ApiHataDto("Başlangıç tarihi (baslangic) YYYY-AA-GG biçiminde girilmelidir."));
        }

        if (string.IsNullOrWhiteSpace(bitis) ||
            !DateOnly.TryParseExact(
                bitis.Trim(),
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var bitisTarihi))
        {
            return BadRequest(new ApiHataDto("Bitiş tarihi (bitis) YYYY-AA-GG biçiminde girilmelidir."));
        }

        if (baslangicTarihi > bitisTarihi)
        {
            return BadRequest(new ApiHataDto("Başlangıç tarihi bitiş tarihinden sonra olamaz."));
        }

        var sonuc = await _raporServisi.HizmetCiroRaporuGetirAsync(baslangicTarihi, bitisTarihi, iptal);
        if (!sonuc.BasariliMi)
        {
            if (sonuc.Durum == IslemDurumu.Yetkisiz)
            {
                return Forbid();
            }

            return BadRequest(new ApiHataDto(sonuc.HataMesaji ?? "Hizmet raporu hesaplanamadı."));
        }

        var dtoListesi = sonuc.Veri!
            .Select(s => new HizmetCiroRaporApiDto(
                s.HizmetId,
                s.HizmetAdi,
                s.TamamlananAdet,
                s.CiroKurus,
                ParaBirimiDonusturucu.KurustanTlMetnine(s.CiroKurus)))
            .ToList();

        return Ok(dtoListesi);
    }
}
