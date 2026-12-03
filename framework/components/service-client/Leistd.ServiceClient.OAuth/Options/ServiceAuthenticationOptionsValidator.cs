using Microsoft.Extensions.Options;

namespace Leistd.ServiceClient.OAuth.Options;

// 签发者是部署期必有的值，启动即校验；客户端凭据可能由运行期配置源（如宿主级设置）在启动后补上，取令牌时才校验。
internal sealed class ServiceAuthenticationOptionsValidator(string path) : IValidateOptions<ServiceAuthenticationOptions>
{
    // 选项绑定的配置节；重复注册时据此拒绝另一路径。
    public string ConfigSectionPath => path;

    public ValidateOptionsResult Validate(string? name, ServiceAuthenticationOptions value)
        => Uri.TryCreate(value.Authority, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail($"{path}:Authority must be an absolute HTTP(S) issuer URI.");

    // 取令牌前调用：缺凭据时按实际路径报键名
    public void EnsureCredentials(ServiceAuthenticationOptions value)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(value.ClientId)) errors.Add($"{path}:ClientId is required.");
        if (string.IsNullOrWhiteSpace(value.ClientSecret)) errors.Add($"{path}:ClientSecret is required.");
        if (errors.Count > 0)
            throw new OptionsValidationException(Microsoft.Extensions.Options.Options.DefaultName, typeof(ServiceAuthenticationOptions), errors);
    }
}
