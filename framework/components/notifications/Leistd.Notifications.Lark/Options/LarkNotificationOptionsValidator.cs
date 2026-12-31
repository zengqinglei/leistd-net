using Leistd.Notifications.Channels;
using Microsoft.Extensions.Options;

namespace Leistd.Notifications.Lark.Options;

// 报错里的键名按实际绑定的配置节给出
internal sealed class LarkNotificationOptionsValidator(string sectionPath) : IValidateOptions<LarkNotificationOptions>
{
    // 选项绑定的配置节；重复注册时据此拒绝另一路径
    public string ConfigSectionPath => sectionPath;

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, LarkNotificationOptions options)
    {
        var failures = new List<string>();
        if (string.IsNullOrWhiteSpace(options.AppId) != string.IsNullOrWhiteSpace(options.AppSecret))
        {
            failures.Add($"{sectionPath}:AppId and {sectionPath}:AppSecret must be configured together.");
        }

        if (!string.IsNullOrWhiteSpace(options.PublicBaseUrl) && NotificationLinks.Resolve(options.PublicBaseUrl, null) is null)
        {
            failures.Add($"{sectionPath}:PublicBaseUrl '{options.PublicBaseUrl}' must be an absolute http(s) URL.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
