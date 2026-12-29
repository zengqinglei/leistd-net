#if (OpenIddictServer)
using Microsoft.Extensions.Options;

namespace CompanyName.ProjectName.Application.Auth.Options;

/// <summary>校验本服务 API 的资源标识。</summary>
public sealed class OAuthResourceOptionsValidator : IValidateOptions<OAuthResourceOptions>
{
    public ValidateOptionsResult Validate(string? name, OAuthResourceOptions options) =>
        string.IsNullOrWhiteSpace(options.Resource)
            ? ValidateOptionsResult.Fail("OAuth:Resource is required.")
            : ValidateOptionsResult.Success;
}
#endif
