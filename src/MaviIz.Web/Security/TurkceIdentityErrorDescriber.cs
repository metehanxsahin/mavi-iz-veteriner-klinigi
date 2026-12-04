using Microsoft.AspNetCore.Identity;

namespace MaviIz.Web.Security;

/// <summary>
/// ASP.NET Core Identity doğrulama ve parola politikası hatalarını son kullanıcıya
/// açık, anlaşılır Türkçe iletilere çeviren hata açıklayıcısı.
/// </summary>
/// <remarks>
/// <see cref="Program"/> içinde <c>.AddErrorDescriber&lt;TurkceIdentityErrorDescriber&gt;()</c>
/// ile kaydedilir; böylece üyelik formunda kısa veya kural dışı parola girildiğinde İngilizce
/// varsayılan mesajlar yerine Türkçe hata açıklamaları döner.
/// </remarks>
public sealed class TurkceIdentityErrorDescriber : IdentityErrorDescriber
{
    /// <inheritdoc />
    public override IdentityError DefaultError() => new()
    {
        Code = nameof(DefaultError),
        Description = "Kimlik işlemi sırasında beklenmeyen bir hata oluştu."
    };

    /// <inheritdoc />
    public override IdentityError DuplicateEmail(string email) => new()
    {
        Code = nameof(DuplicateEmail),
        Description = $"'{email}' e-posta adresiyle zaten kayıtlı bir hesap bulunuyor."
    };

    /// <inheritdoc />
    public override IdentityError DuplicateUserName(string userName) => new()
    {
        Code = nameof(DuplicateUserName),
        Description = $"'{userName}' kullanıcı adı sistemde zaten kayıtlı."
    };

    /// <inheritdoc />
    public override IdentityError InvalidEmail(string? email) => new()
    {
        Code = nameof(InvalidEmail),
        Description = "Lütfen geçerli bir e-posta adresi girin."
    };

    /// <inheritdoc />
    public override IdentityError InvalidUserName(string? userName) => new()
    {
        Code = nameof(InvalidUserName),
        Description = "Geçersiz kullanıcı adı biçimi."
    };

    /// <inheritdoc />
    public override IdentityError PasswordTooShort(int length) => new()
    {
        Code = nameof(PasswordTooShort),
        Description = $"Parola en az {length} karakter uzunluğunda olmalıdır."
    };

    /// <inheritdoc />
    public override IdentityError PasswordRequiresDigit() => new()
    {
        Code = nameof(PasswordRequiresDigit),
        Description = "Parola en az bir rakam (0–9) içermelidir."
    };

    /// <inheritdoc />
    public override IdentityError PasswordRequiresLower() => new()
    {
        Code = nameof(PasswordRequiresLower),
        Description = "Parola en az bir küçük harf (a–z) içermelidir."
    };

    /// <inheritdoc />
    public override IdentityError PasswordRequiresUpper() => new()
    {
        Code = nameof(PasswordRequiresUpper),
        Description = "Parola en az bir büyük harf (A–Z) içermelidir."
    };

    /// <inheritdoc />
    public override IdentityError PasswordRequiresNonAlphanumeric() => new()
    {
        Code = nameof(PasswordRequiresNonAlphanumeric),
        Description = "Parola en az bir özel karakter içermelidir."
    };

    /// <inheritdoc />
    public override IdentityError PasswordMismatch() => new()
    {
        Code = nameof(PasswordMismatch),
        Description = "Girilen mevcut parola hatalı."
    };
}
