using Leistd.Lock.Memory;
using Leistd.Security.Users;
using Leistd.Settings.Definitions;
using Leistd.Settings.Dtos;
using Leistd.Settings.Management;
using Leistd.Settings.Stores;
using Leistd.Settings.Tests.TestDoubles;
using Leistd.TestBase.Doubles;
using Leistd.UnitOfWork;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Xunit;

namespace Leistd.Settings.Tests.Core;

/// <summary>机密设置尾号：设置页对开启尾号的机密行下发解密后的尾 4 位，值本身仍不下发。</summary>
public class SettingSecretSuffixTests
{
    private const string ClientSecret = "Github.ClientSecret";
    private const string Password = "Email.SmtpPassword";

    private readonly IDataProtectionProvider _dataProtection = new EphemeralDataProtectionProvider();

    // 至少 8 个字符不可见才给尾号
    [Theory]
    [InlineData("0123456789abcdef1234", "1234")]
    [InlineData("abcdefgh1234", "1234")]
    [InlineData("abcdefg1234", null)]
    public async Task The_suffix_is_the_last_four_characters_of_a_long_enough_secret(string secret, string? expected)
    {
        var store = await StoreWithAsync(ClientSecret, secret);

        var row = Single(await Services(store, _dataProtection).GetRequiredService<ISettingManagementService>().GetAsync(), ClientSecret);

        Assert.Equal(expected, row.SecretSuffix);
        Assert.Equal((null, null, null), (row.UserValue, row.TenantValue, row.DefaultValue));
        Assert.True(row.IsSecret && row.HasSecretValue);
    }

    [Fact]
    public async Task Secrets_without_the_flag_or_without_a_value_have_no_suffix()
    {
        var store = await StoreWithAsync(Password, "abcdefgh1234");

        var settings = await Services(store, _dataProtection).GetRequiredService<ISettingManagementService>().GetAsync();

        Assert.Null(Single(settings, Password).SecretSuffix);
        var unset = Single(settings, "Google.ClientSecret");
        Assert.False(unset.HasSecretValue);
        Assert.Null(unset.SecretSuffix);
    }

    // 换了密钥环：这一行只是不给尾号，设置页照常加载；告警由解密处记一次，不重复记
    [Fact]
    public async Task An_undecryptable_secret_has_no_suffix_and_the_page_still_loads()
    {
        var store = await StoreWithAsync(ClientSecret, "abcdefgh1234");
        var services = Services(store, new EphemeralDataProtectionProvider());

        var row = Single(await services.GetRequiredService<ISettingManagementService>().GetAsync(), ClientSecret);

        Assert.True(row.HasSecretValue);
        Assert.Null(row.SecretSuffix);
        var record = Assert.Single(services.GetFakeLogCollector().GetSnapshot(), r => r.Id.Id == SettingLogEvents.DecryptionFailed);
        Assert.Contains(ClientSecret, record.Message, StringComparison.Ordinal);
    }

    // 经写入入口加密，读取端用的才是与写入相同的保护器
    private async Task<FakeSettingStore> StoreWithAsync(string name, string secret)
    {
        var store = new FakeSettingStore();
        await Services(store, _dataProtection).GetRequiredService<ISettingManagementService>()
            .SetForCurrentTenantAsync(new SetSettingInputDto(name, secret));
        store.Host[name] = Assert.Single(store.Writes).Value!;
        return store;
    }

    private static SettingOutputDto Single(IReadOnlyList<SettingOutputDto> settings, string name)
        => Assert.Single(settings, s => s.Name == name);

    private static IServiceProvider Services(FakeSettingStore store, IDataProtectionProvider dataProtection)
        => new ServiceCollection()
            .AddSettingsCore()
            .AddSingleton<ISettingDefinitionProvider, Definitions>()
            .AddSingleton<ISettingStore>(store)
            .AddSingleton(dataProtection)
            .AddSingleton<ICurrentUser>(new FakeCurrentUser(Guid.NewGuid()))
            .AddFakeLogging()
            .AddMemoryLocalLock()
            .AddSingleton<IUnitOfWorkManager>(new RecordingUnitOfWorkManager())
            .BuildServiceProvider()
            .CreateScope()
            .ServiceProvider;

    private sealed class Definitions : ISettingDefinitionProvider
    {
        public void Define(ISettingDefinitionContext context)
        {
            Secret(context, ClientSecret).WithSecretSuffix();
            Secret(context, "Google.ClientSecret").WithSecretSuffix();
            Secret(context, Password);
        }

        private static ISettingDefinition Secret(ISettingDefinitionContext context, string name)
        {
            var definition = context.Add(name, scopes: SettingScopes.Host);
            definition.IsEncrypted = true;
            definition.IsVisibleToClients = true;
            return definition;
        }
    }
}
