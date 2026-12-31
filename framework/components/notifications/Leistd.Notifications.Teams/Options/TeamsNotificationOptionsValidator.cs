using Leistd.Notifications.Channels;
using Microsoft.Extensions.Options;

namespace Leistd.Notifications.Teams.Options;

// 报错里的键名按实际绑定的配置节给出
internal sealed class TeamsNotificationOptionsValidator(string sectionPath) : IValidateOptions<TeamsNotificationOptions>
{
    // 选项绑定的配置节；重复注册时据此拒绝另一路径
    public string ConfigSectionPath => sectionPath;

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, TeamsNotificationOptions options)
    {
        var failures = new List<string>();
        string?[] credentials = [options.AppId, options.AppSecret, options.TenantId];
        if (credentials.Any(string.IsNullOrWhiteSpace) && !credentials.All(string.IsNullOrWhiteSpace))
        {
            failures.Add($"{sectionPath}:AppId, {sectionPath}:AppSecret and {sectionPath}:TenantId must be configured together.");
        }

        if (!string.IsNullOrWhiteSpace(options.PublicBaseUrl) && NotificationLinks.Resolve(options.PublicBaseUrl, null) is null)
        {
            failures.Add($"{sectionPath}:PublicBaseUrl '{options.PublicBaseUrl}' must be an absolute http(s) URL.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
