using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using CompanyName.ProjectName.Application.Auth.Policies;

namespace CompanyName.ProjectName.Application.OpenApplications.Dtos;

/// <summary>整体更新机器客户端；会话不够新时带上操作者本人的确认身份凭证。</summary>
public record UpdateServiceClientInputDto : IValidatableObject
{
    /// <summary>显示名称。</summary>
    [Display(Name = "Display name")]
    [MaxLength(256, ErrorMessage = "{0} cannot exceed {1} characters.")]
    public string? DisplayName { get; init; }

    /// <summary>可调用的服务 API 名。</summary>
    public List<string> Scopes { get; init; } = [];

    /// <summary>允许直接调用（client_credentials）。</summary>
    public bool ClientCredentials { get; init; }

    /// <summary>允许令牌交换；关闭时交换目标一并清空。</summary>
    public bool TokenExchange { get; init; }

    /// <summary>交换目标的服务 API 名，必须也在 <see cref="Scopes"/> 里。</summary>
    public List<string> ExchangeTargets { get; init; } = [];

    /// <summary>合作方名称；只对外部合作方保存。</summary>
    [Display(Name = "Partner name")]
    [MaxLength(256, ErrorMessage = "{0} cannot exceed {1} characters.")]
    public string? PartnerName { get; init; }

    /// <summary>合作方联系方式；只对外部合作方保存。</summary>
    [Display(Name = "Partner contact")]
    [MaxLength(256, ErrorMessage = "{0} cannot exceed {1} characters.")]
    public string? PartnerContact { get; init; }

    /// <summary>合作方备注；只对外部合作方保存。</summary>
    [Display(Name = "Partner note")]
    [MaxLength(1000, ErrorMessage = "{0} cannot exceed {1} characters.")]
    public string? PartnerNote { get; init; }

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
