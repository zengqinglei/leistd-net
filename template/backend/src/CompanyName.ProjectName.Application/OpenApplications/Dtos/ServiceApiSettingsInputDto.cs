using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using CompanyName.ProjectName.Application.Auth.Policies;

namespace CompanyName.ProjectName.Application.OpenApplications.Dtos;

/// <summary>服务 API 新建与更新共有的字段，含操作者本人的确认身份凭证。</summary>
public abstract record ServiceApiSettingsInputDto : IValidatableObject
{
    /// <summary>显示名称。</summary>
    [Display(Name = "Display name")]
    [MaxLength(256, ErrorMessage = "{0} cannot exceed {1} characters.")]
    public string? DisplayName { get; init; }

    /// <summary>所属客户端，必须是内部服务客户端。</summary>
    [Display(Name = "Owner client")]
    [Required(ErrorMessage = "{0} is required.")]
    [MaxLength(100, ErrorMessage = "{0} cannot exceed {1} characters.")]
    public string OwnerClientId { get; init; } = null!;

    /// <summary>可作令牌交换的目标。</summary>
    public bool ExchangeTarget { get; init; }

    /// <summary>对外开放。</summary>
    public bool External { get; init; }

    /// <summary>操作者本人的当前口令；会话刚认证过时不用带。</summary>
    [Display(Name = "Current password")]
    [StringLength(256, ErrorMessage = "{0} cannot exceed {1} characters.")]
    public string? CurrentPassword { get; init; }

    /// <summary>操作者本人身份验证器上的 6 位验证码，与当前口令二选一；会话刚认证过时都不用带。</summary>
    [Display(Name = "Verification code")]
    [RegularExpression(@"^\s*\d{3}\s?\d{3}\s*$", ErrorMessage = "The verification code must contain exactly 6 digits.")]
    public string? TwoFactorCode { get; init; }

    /// <summary>通行密钥断言的 JSON 形式（先经 <c>me/reauthentication/passkey-options</c> 取选项），与其他凭证三选一；会话刚认证过时不用带。</summary>
    public JsonElement? Passkey { get; init; }

    /// <inheritdoc />
    /// <remarks>一次只出示一种凭证：两种都给时不猜用哪个，按字段错误拒绝。</remarks>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        ReauthenticationProof.ValidateOneAtATime(CurrentPassword, TwoFactorCode, Passkey, nameof(TwoFactorCode));
}
