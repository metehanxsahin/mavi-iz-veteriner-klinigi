using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using MaviIz.Web.Models.Api;
using MaviIz.Web.Services;

namespace MaviIz.Web.Controllers.Api;

/// <summary>
/// Randevu uygunluk motorunun (<see cref="IRandevuUygunlukServisi"/>) hesapladığı yetkin hekim ve
/// 15 dakikalık başlangıç saatlerini kişisel hasta verisi içermeyen DTO olarak sunan REST API denetleyicisi.
/// </summary>
[ApiController]
[Route("api")]
public sealed class UygunSaatlerApiController : ControllerBase
{
    private readonly IRandevuUygunlukServisi _uygunlukServisi;
    private readonly IKlinikSaatServisi _saatServisi;

    /// <summary>
    /// Ortak uygunluk ve klinik saat servislerini bağımlılık enjeksiyonuyla alır.
    /// </summary>
    public UygunSaatlerApiController(
        IRandevuUygunlukServisi uygunlukServisi,
        IKlinikSaatServisi saatServisi)
    {
        _uygunlukServisi = uygunlukServisi;
        _saatServisi = saatServisi;
    }

    /// <summary>
    /// Verilen hizmet ve klinik yerel tarihi (<c>yyyy-MM-dd</c>) için yetkin hekimleri ve
    /// P08 kurallarına göre boş başlangıç saatlerini döndürür.
    /// </summary>
    /// <param name="hizmetId">Zorunlu pozitif hizmet kimliği.</param>
    /// <param name="tarih"><c>yyyy-MM-dd</c> biçiminde klinik yerel tarihi.</param>
    /// <param name="haricRandevuId">Düzenleme sırasında kendi randevusunu hariç tutmak için isteğe bağlı kimlik.</param>
    /// <param name="iptal">İptal belirteci.</param>
    [HttpGet("uygun-saatler")]
    [ProducesResponseType(typeof(UygunSaatlerApiDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiHataDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiHataDto), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UygunSaatleriGetir(
        [FromQuery] int? hizmetId,
        [FromQuery] string? tarih,
        [FromQuery] int? haricRandevuId = null,
        CancellationToken iptal = default)
    {
        if (!hizmetId.HasValue || hizmetId.Value <= 0)
        {
            return BadRequest(new ApiHataDto("Geçerli bir hizmet kimliği (hizmetId) belirtilmelidir."));
        }

        if (string.IsNullOrWhiteSpace(tarih) ||
            !DateOnly.TryParseExact(
                tarih.Trim(),
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var klinikYerelTarihi))
        {
            return BadRequest(new ApiHataDto("Tarih parametresi YYYY-AA-GG biçiminde girilmelidir."));
        }

        if (haricRandevuId.HasValue && haricRandevuId.Value <= 0)
        {
            return BadRequest(new ApiHataDto("Hariç tutulacak randevu kimliği pozitif bir tam sayı olmalıdır."));
        }

        var sonuc = await _uygunlukServisi.UygunSaatleriHesaplaAsync(
            hizmetId.Value,
            klinikYerelTarihi,
            haricRandevuId,
            iptal);

        if (!sonuc.BasariliMi)
        {
            if (sonuc.Durum == IslemDurumu.Bulunamadi)
            {
                return NotFound(new ApiHataDto(sonuc.HataMesaji ?? "Hizmet bulunamadı."));
            }

            return BadRequest(new ApiHataDto(sonuc.HataMesaji ?? "Uygun saatler hesaplanamadı."));
        }

        var veri = sonuc.Veri!;
        var ucretTlMetni = ParaBirimiDonusturucu.KurustanTlMetnine(veri.UcretKurus);

        var hekimDtoListesi = veri.Hekimler
            .Select(h => new UygunHekimApiDto(
                h.VeterinerId,
                h.AdSoyad,
                h.Unvan,
                h.UygunSaatler
                    .Select(s =>
                    {
                        var baslangicMetni = s.BaslangicSaati.ToString("HH:mm", CultureInfo.InvariantCulture);
                        var bitisMetni = s.BitisSaati.ToString("HH:mm", CultureInfo.InvariantCulture);
                        var baslangicIso = _saatServisi.UtcDenYerelOffseteCevir(s.BaslangicUtc)
                            .ToString("O", CultureInfo.InvariantCulture);
                        var bitisIso = _saatServisi.UtcDenYerelOffseteCevir(s.BitisUtc)
                            .ToString("O", CultureInfo.InvariantCulture);

                        return new UygunSaatSlotApiDto(
                            baslangicMetni,
                            bitisMetni,
                            $"{baslangicMetni}–{bitisMetni}",
                            baslangicIso,
                            bitisIso);
                    })
                    .ToList()))
            .ToList();

        return Ok(new UygunSaatlerApiDto(
            veri.HizmetId,
            veri.HizmetAdi,
            veri.SureDakika,
            veri.UcretKurus,
            ucretTlMetni,
            $"{veri.HizmetAdi} · {veri.SureDakika} dakika · {ucretTlMetni}",
            veri.KlinikYerelTarihi.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            veri.SaatDilimi,
            hekimDtoListesi));
    }
}
