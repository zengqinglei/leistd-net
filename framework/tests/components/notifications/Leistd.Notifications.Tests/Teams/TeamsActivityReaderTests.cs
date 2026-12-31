using System.Security.Cryptography;
using System.Text.Json;
using Leistd.Notifications.Teams;
using Leistd.Notifications.Teams.Installations;
using Leistd.Notifications.Teams.Messages;
using Leistd.TestBase.Doubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;
using static Leistd.Notifications.Tests.TestDoubles.ChatHttpResponses;

namespace Leistd.Notifications.Tests.Teams;

/// <summary>Teams 回调：先按 Bot Connector 的密钥校验令牌，再解析安装与移除事件。</summary>
public sealed class TeamsActivityReaderTests : IDisposable
{
    private const string AppId = "app-1";
    private const string ServiceUrl = "https://smba.trafficmanager.net/amer/";
    private static readonly RsaSecurityKey SigningKey = new(RSA.Create(2048)) { KeyId = "key-1" };

    private readonly ServiceProvider _provider;
    private readonly ITeamsActivityReader _reader;

    public TeamsActivityReaderTests()
    {
        var publicKey = JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(SigningKey.Rsa.ExportParameters(false)) { KeyId = "key-1" });
        var handler = new CapturingHttpMessageHandler
        {
            Responder = request => request.RequestUri!.AbsoluteUri switch
            {
                "https://login.botframework.com/v1/.well-known/openidconfiguration" => Json(
                    """{"issuer":"https://api.botframework.com","jwks_uri":"https://login.botframework.com/v1/.well-known/keys"}"""),
                "https://login.botframework.com/v1/.well-known/keys" => Json(JsonSerializer.Serialize(new
                {
                    keys = new[] { new { kty = "RSA", use = "sig", kid = publicKey.Kid, n = publicKey.N, e = publicKey.E } }
                })),
                _ => Json("{}", 404)
            }
        };
        var services = new ServiceCollection().AddTeamsMessageClient();
        services.AddHttpClient(TeamsMessageClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => handler);
        _provider = services.BuildServiceProvider();
        _reader = _provider.GetRequiredService<ITeamsActivityReader>();
    }

    public void Dispose() => _provider.Dispose();

    [Theory]
    [InlineData("add", true)]
    [InlineData("add-upgrade", true)]
    [InlineData("remove", false)]
    [InlineData("remove-upgrade", false)]
    public async Task Installing_and_removing_in_a_team_is_reported_with_its_channel(string action, bool installed)
    {
        var body = Activity(action, "channel", "19:x@thread.tacv2", "Alerts", "Ops");

        Assert.Equal(
            new TeamsInstallation(installed, TeamsConversationKind.Channel, "19:x@thread.tacv2", ServiceUrl, "tenant-1", "Ops / Alerts"),
            await _reader.ReadAsync(Bearer(), body, AppId));
    }

    [Theory]
    [InlineData("personal", TeamsConversationKind.Personal, null)]
    [InlineData("groupChat", TeamsConversationKind.GroupChat, "On call")]
    public async Task Other_conversations_keep_their_own_name(string type, TeamsConversationKind kind, string? name)
    {
        var installation = await _reader.ReadAsync(Bearer(), Activity("add", type, "a:1", name, teamName: null), AppId);

        Assert.Equal((kind, name), (installation!.Kind, installation.Name));
    }

    [Theory]
    [InlineData("installationUpdate", "upgrade")]
    [InlineData("message", null)]
    public async Task Activities_that_do_not_install_or_remove_return_null(string type, string? action)
    {
        var body = JsonSerializer.Serialize(new { type, action, serviceUrl = ServiceUrl });

        Assert.Null(await _reader.ReadAsync(Bearer(), body, AppId));
    }

    /// <summary>服务地址声明的大小写在官方文档与实际令牌里不一致，两种都接受。</summary>
    [Theory]
    [InlineData("serviceurl")]
    [InlineData("serviceUrl")]
    public async Task The_service_url_claim_is_read_regardless_of_case(string claim)
    {
        var installation = await _reader.ReadAsync(Bearer(serviceUrlClaim: claim), Activity("add", "personal", "a:1", null, null), AppId);

        Assert.Equal(ServiceUrl, installation!.ServiceUrl);
    }

    public static TheoryData<string, string?> InvalidTokens => new()
    {
        { "missing", null },
        { "not a bearer token", "Basic abc" },
        { "another key", Bearer(key: new RsaSecurityKey(RSA.Create(2048)) { KeyId = "key-1" }) },
        { "another audience", Bearer(audience: "app-2") },
        { "another issuer", Bearer(issuer: "https://login.test") },
        { "expired", Bearer(expires: DateTime.UtcNow.AddHours(-1)) },
        { "another service url", Bearer(serviceUrl: "https://attacker.test/") }
    };

    [Theory]
    [MemberData(nameof(InvalidTokens))]
    public async Task An_invalid_token_is_rejected(string reason, string? authorization)
    {
        var error = await Record.ExceptionAsync(() => _reader.ReadAsync(authorization, Activity("add", "personal", "a:1", null, null), AppId));

        Assert.True(error is UnauthorizedAccessException, $"A token with {reason} must be rejected, but the result was: {error}");
    }

    private static string Activity(string action, string conversationType, string id, string? name, string? teamName) => JsonSerializer.Serialize(new
    {
        type = "installationUpdate",
        action,
        serviceUrl = ServiceUrl,
        conversation = new { id, name, conversationType, tenantId = "tenant-1" },
        channelData = teamName is null ? (object)new { } : new { team = new { id = "19:team@thread.tacv2", name = teamName } }
    });

    private static string Bearer(
        SecurityKey? key = null,
        string audience = AppId,
        string issuer = "https://api.botframework.com",
        string serviceUrl = ServiceUrl,
        DateTime? expires = null,
        string serviceUrlClaim = "serviceurl")
    {
        var expiry = expires ?? DateTime.UtcNow.AddHours(1);
        return "Bearer " + new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            NotBefore = expiry.AddHours(-1),
            IssuedAt = expiry.AddHours(-1),
            Expires = expiry,
            Claims = new Dictionary<string, object> { [serviceUrlClaim] = serviceUrl },
            SigningCredentials = new SigningCredentials(key ?? SigningKey, SecurityAlgorithms.RsaSha256)
        });
    }
}
