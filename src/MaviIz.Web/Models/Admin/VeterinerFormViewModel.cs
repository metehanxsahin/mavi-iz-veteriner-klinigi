using System.ComponentModel.DataAnnotations;
using MaviIz.Web.Data.Entities;

namespace MaviIz.Web.Models.Admin;

/// <summary>
/// Admin panelinde yeni veteriner ekleme ve mevcut veteriner profilini düzenleme ekranlarında
/// kullanılan form modeli.
/// </summary>
public sealed class VeterinerFormViewModel
{
    /// <summary>Düzenlenen veteriner profilinin kimliği.</summary>
    public int Id { get; set; }

    /// <summary>Hekimin adı ve soyadı.</summary>
    [Required(ErrorMessage = "Hekim adı soyadı zorunludur.")]
    [StringLength(120, MinimumLength = 2, ErrorMessage = "Hekim adı soyadı 2 ile 120 karakter arasında olmalıdır.")]
    [Display(Name = "Ad Soyad")]
    public string AdSoyad { get; set; } = string.Empty;

    /// <summary>Hekimin mesleki unvanı (ör. Uzman Vet. Hek.).</summary>
    [StringLength(80, ErrorMessage = "Unvan en fazla 80 karakter olabilir.")]
    [Display(Name = "Unvan")]
    public string? Unvan { get; set; }

    /// <summary>Hekimin deneyimi hakkında kısa tanıtım metni.</summary>
    [StringLength(500, ErrorMessage = "Biyografi en fazla 500 karakter olabilir.")]
    [Display(Name = "Biyografi")]
    public string? Biyografi { get; set; }

    /// <summary>Profil bağlanacak mevcut bir Identity kullanıcısının kimliği (1:0..1).</summary>
    [Display(Name = "Mevcut Kullanıcı Hesabı")]
    public string? MevcutKullaniciId { get; set; }

    /// <summary>Mevcut hesap seçilmezse oluşturulacak yeni hekim hesabının e-postası.</summary>
    [EmailAddress(ErrorMessage = "Geçerli bir e-posta adresi girin.")]
    [Display(Name = "Yeni Hesap E-postası")]
    public string? YeniHesapEposta { get; set; }

    /// <summary>Yeni açılacak hekim hesabı için parola.</summary>
    [DataType(DataType.Password)]
    [Display(Name = "Yeni Hesap Parolası")]
    public string? YeniHesapParola { get; set; }

    /// <summary>Düzenleme ekranında salt okunur gösterilen bağlı Identity e-postası.</summary>
    public string? BagliHesapEposta { get; set; }

    /// <summary>Düzenleme ekranında salt okunur gösterilen bağlı Identity kullanıcı kimliği.</summary>
    public string? BagliKullaniciId { get; set; }

    /// <summary>Hekim için işaretlenen mevcut uzmanlık alanlarının kimlikleri.</summary>
    public List<int> SeciliUzmanlikIdleri { get; set; } = [];

    /// <summary>Virgülle ayrılmış yeni uzmanlık alanı adları (ör. Küçük Hayvan, Cerrahi).</summary>
    [Display(Name = "Yeni Uzmanlık Alanları (virgülle ayırın)")]
    public string? YeniUzmanliklar { get; set; }

    /// <summary>Hekimin verebildiği seçili hizmet kimlikleri.</summary>
    public List<int> SeciliHizmetIdleri { get; set; } = [];

    /// <summary>Henüz profili bulunmayan mevcut kullanıcı hesapları.</summary>
    public IReadOnlyList<UygulamaKullanicisi> BagimsizKullanicilar { get; set; } = [];

    /// <summary>Seçim kutuları için mevcut tüm uzmanlık alanları.</summary>
    public IReadOnlyList<Uzmanlik> TumUzmanliklar { get; set; } = [];

    /// <summary>Seçim kutuları için klinikte tanımlı tüm hizmetler.</summary>
    public IReadOnlyList<Hizmet> TumHizmetler { get; set; } = [];
}
