using Leistd.ExceptionHandling;
using Leistd.Security.Users;
using Leistd.Settings.Definitions;
using Leistd.Settings.Errors;
using Leistd.Settings.Exceptions;
using Leistd.Settings.Resolution;
using Leistd.Settings.Stores;
using Leistd.Settings.Dtos;
using Leistd.Settings.Options;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Leistd.Settings.Management;

// 按层取原始覆盖值而不是 ISettingProvider 的回落结果，设置页才能分层编辑
internal sealed class SettingManagementService(
    ISettingStore settingStore,
    ISettingDefinitionManager definitionManager,
    ISettingManager settingManager,
    ICurrentUser currentUser,
    IOptions<SettingManagementOptions> options,
    IStringLocalizerFactory? localizerFactory = null,
    IDataProtectionProvider? dataProtectionProvider = null,
    IOptions<SettingEncryptionOptions>? encryptionOptions = null,
    ILogger<SettingManagementService>? logger = null) : ISettingManagementService
{
    // 至少 8 个字符不可见，尾号才不至于暴露密钥的大半
    private const int SecretSuffixMinimumLength = 12;
    private const int SecretSuffixLength = 4;

    // 与写入入口同一判定、同一用途，写入的密文这里才解得开
    private readonly IDataProtector? _protector =
        DefaultSettingProvider.CreateProtector(encryptionOptions, dataProtectionProvider);

    public async Task<IReadOnlyList<SettingOutputDto>> GetAsync(CancellationToken cancellationToken = default)
    {
        var tenantValues = await settingStore.GetAllAsync(SettingScopes.Tenant, userId: null, cancellationToken);

        var isHost = settingStore.CanAccessHostScope;
        var definitions = definitionManager.GetAll()
            .Where(definition => definition.IsVisibleToClients)
            .Where(definition => isHost || !definition.Scopes.HasFlag(SettingScopes.Host))
            .ToList();

        var hostValues = isHost && definitions.Any(definition => definition.Scopes.HasFlag(SettingScopes.Host))
            ? await settingStore.GetAllAsync(SettingScopes.Host, userId: null, cancellationToken)
            : new Dictionary<string, string>();

        var userId = currentUser.Id?.ToString();
        var userValues = userId is null
            ? new Dictionary<string, string>()
            : await settingStore.GetAllAsync(SettingScopes.User, userId, cancellationToken);

        var localizer = SettingDisplayNames.CreateLocalizer(localizerFactory, options.Value);
        return [.. definitions.Select(definition => ToOutput(definition, userValues, tenantValues, hostValues, localizer))];
    }

    public async Task SetForCurrentUserAsync(SetSettingInputDto input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var userId = currentUser.Id?.ToString()
            ?? throw new BusinessException(SettingErrorCodes.IdentityCannotOperate, "Only a user can change personal settings.");

        _ = EnsureVisibleToClients(input.Name);

        await settingManager.SetAsync(input.Name, input.Value, SettingScopes.User, userId, cancellationToken);
    }

    public async Task SetForCurrentTenantAsync(SetSettingInputDto input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var definition = EnsureVisibleToClients(input.Name);

        // 进程级设置只有宿主那一行，租户上下文下由写入入口拒绝
        var scope = definition.Scopes.HasFlag(SettingScopes.Host) ? SettingScopes.Host : SettingScopes.Tenant;
        if (scope == SettingScopes.Host && !settingStore.CanAccessHostScope)
        {
            var displayName = SettingDisplayNames.Resolve(
                definition, SettingDisplayNames.CreateLocalizer(localizerFactory, options.Value));
            throw new BusinessException(SettingErrorCodes.HostOnly, $"Setting '{displayName}' is process-wide and can only be changed on the host.")
                .WithData("Name", displayName);
        }

        await settingManager.SetAsync(input.Name, input.Value, scope, cancellationToken: cancellationToken);
    }

    private SettingOutputDto ToOutput(
        ISettingDefinition definition,
        IReadOnlyDictionary<string, string> userValues,
        IReadOnlyDictionary<string, string> tenantValues,
        IReadOnlyDictionary<string, string> hostValues,
        IStringLocalizer? localizer)
    {
        var userValue = definition.Scopes.HasFlag(SettingScopes.User) ? userValues.GetValueOrDefault(definition.Name) : null;
        var tenantValue = definition.Scopes.HasFlag(SettingScopes.Host)
            ? hostValues.GetValueOrDefault(definition.Name)
            : definition.Scopes.HasFlag(SettingScopes.Tenant) ? tenantValues.GetValueOrDefault(definition.Name) : null;

        // 只读设置的生效值恒为默认值，库中留存的旧覆盖值不下发
        if (definition.IsReadOnly)
        {
            userValue = null;
            tenantValue = null;
        }

        var group = string.IsNullOrWhiteSpace(definition.Group) ? options.Value.DefaultGroup : definition.Group;
        var secret = definition.IsEncrypted;
        var storedSecret = secret ? tenantValue ?? userValue : null;

        return new SettingOutputDto(
            definition.Name,
            SettingDisplayNames.Resolve(definition, localizer),
            group,
            SettingDisplayNames.Localize(localizer, $"SettingGroup:{group}") ?? group,
            secret ? null : userValue,
            secret ? null : tenantValue,
            secret ? null : definition.DefaultValue,
            definition.Scopes.HasFlag(SettingScopes.Tenant),
            definition.Scopes.HasFlag(SettingScopes.User),
            definition.Scopes.HasFlag(SettingScopes.Host),
            definition.ValueType == SettingValueType.Integer ? definition.Minimum : null,
            definition.ValueType == SettingValueType.Integer ? definition.Maximum : null,
            definition.ValueType == SettingValueType.Boolean,
            secret,
            storedSecret is not null,
            definition.AllowedValues)
        {
            // 开启尾号的定义不允许用户层（定义阶段已校验），尾号只来自租户层或进程级的值
            SecretSuffix = definition.IsSecretSuffixVisible && tenantValue is not null
                ? SecretSuffixOf(definition.Name, tenantValue)
                : null,
            IsReadOnly = definition.IsReadOnly
        };
    }

    private string? SecretSuffixOf(string name, string storedValue)
    {
        string plain;
        try
        {
            plain = DefaultSettingProvider.Decrypt(_protector, name, storedValue, logger);
        }
        catch (SettingDecryptionException)
        {
            // 解密处已记 4201；这一行只是不给尾号，设置页其余照常
            return null;
        }

        return plain.Length >= SecretSuffixMinimumLength ? plain[^SecretSuffixLength..] : null;
    }

    private ISettingDefinition EnsureVisibleToClients(string name)
    {
        var definition = definitionManager.GetOrNull(name);
        if (definition is null || !definition.IsVisibleToClients)
        {
            throw new BusinessException(SettingErrorCodes.NotAvailable, $"Setting '{name}' is not available.")
                .WithData("Name", name);
        }

        return definition;
    }
}
