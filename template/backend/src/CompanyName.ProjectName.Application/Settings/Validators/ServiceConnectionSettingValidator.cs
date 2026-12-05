#if (RemoteTokenAuth)
using CompanyName.ProjectName.Application.Settings.Errors;
using CompanyName.ProjectName.Application.Settings.Provider;
using Leistd.ExceptionHandling;
using Leistd.Settings.Validation;

namespace CompanyName.ProjectName.Application.Settings.Validators;

/// <summary>服务连接的 Identity 地址必须是可用的基地址（值域同遥测导出地址）。</summary>
/// <remarks>
/// 只在写入入口校验一次，出站客户端照常按当前值构造：存进去的拼错地址会让账户偏好、管理员投影与二次验证的因子查询全部失败。
/// 不回显原值，被拒的地址可能夹带凭据。机器凭据不校验：错了只是取令牌失败，清除覆盖即回到部署配置。
/// </remarks>
internal sealed class ServiceConnectionSettingValidator : ISettingValueValidator
{
    public Task ValidateAsync(SettingValueValidationContext context, CancellationToken cancellationToken = default)
    {
        if (context.Definition.Name == SettingConstant.ServiceConnections.IdentityBaseAddress && !HttpBaseAddress.IsValid(context.Value))
        {
            throw new BusinessException(AppSettingErrorCodes.ServiceConnectionAddressInvalid,
                "The address must be an absolute http or https address without credentials, query or fragment.");
        }

        return Task.CompletedTask;
    }
}
#endif
