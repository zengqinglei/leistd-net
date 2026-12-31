using System.Text.Json;
using Leistd.Notifications.Teams.Messages;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Leistd.Notifications.Teams.Installations;

internal sealed class TeamsActivityReader(IHttpClientFactory httpClientFactory) : ITeamsActivityReader
{
    // Bot Connector 的固定元数据地址与签发方，见官方的连接器认证文档
    private const string MetadataAddress = "https://login.botframework.com/v1/.well-known/openidconfiguration";
    private const string Issuer = "https://api.botframework.com";
    private const string BearerPrefix = "Bearer ";

    private readonly ConfigurationManager<OpenIdConnectConfiguration> _metadata = new(
        MetadataAddress,
        new OpenIdConnectConfigurationRetriever(),
        new MetadataRetriever(httpClientFactory));

    private readonly JsonWebTokenHandler _tokenHandler = new();

    /// <inheritdoc />
    public async Task<TeamsInstallation?> ReadAsync(string? authorizationHeader, string body, string appId, CancellationToken ct = default)
    {
        var tokenServiceUrl = await ValidateTokenAsync(authorizationHeader, appId, ct);

        using var document = JsonDocument.Parse(body);
        var activity = document.RootElement;
        var serviceUrl = GetString(activity, "serviceUrl");
        if (serviceUrl is null || !string.Equals(serviceUrl.TrimEnd('/'), tokenServiceUrl?.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("The service URL of the Teams activity does not match its token.");
        }

        bool? installed = GetString(activity, "type") != "installationUpdate" ? null : GetString(activity, "action") switch
        {
            "add" or "add-upgrade" => true,
            "remove" or "remove-upgrade" => false,
            _ => null
        };
        if (installed is null)
        {
            return null;
        }

        var conversation = activity.GetProperty("conversation");
        var kind = GetString(conversation, "conversationType") switch
        {
            "channel" => TeamsConversationKind.Channel,
            "groupChat" => TeamsConversationKind.GroupChat,
            _ => TeamsConversationKind.Personal
        };
        return new TeamsInstallation(
            installed.Value,
            kind,
            conversation.GetProperty("id").GetString()!,
            serviceUrl,
            conversation.GetProperty("tenantId").GetString()!,
            GetDisplayName(activity, conversation));
    }

    // 返回令牌声明的服务地址
    private async Task<string?> ValidateTokenAsync(string? authorizationHeader, string appId, CancellationToken ct)
    {
        if (authorizationHeader?.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase) != true)
        {
            throw new UnauthorizedAccessException("The Teams activity has no bearer token.");
        }

        // 先取一次元数据：取不到时如实抛出，不当成签名不对；之后遇到未知密钥由校验器自行刷新
        await _metadata.GetConfigurationAsync(ct);
        var result = await _tokenHandler.ValidateTokenAsync(authorizationHeader[BearerPrefix.Length..].Trim(), new TokenValidationParameters
        {
            ConfigurationManager = _metadata,
            ValidIssuer = Issuer,
            ValidAudience = appId
        });
        if (!result.IsValid)
        {
            throw new UnauthorizedAccessException("The token of the Teams activity is not valid.", result.Exception);
        }

        // 官方文档写作 serviceUrl，令牌里多为全小写
        return result.Claims.FirstOrDefault(claim => string.Equals(claim.Key, "serviceUrl", StringComparison.OrdinalIgnoreCase)).Value as string;
    }

    private static string? GetDisplayName(JsonElement activity, JsonElement conversation)
    {
        var name = GetString(conversation, "name");
        var teamName = activity.TryGetProperty("channelData", out var channelData) && channelData.TryGetProperty("team", out var team)
            ? GetString(team, "name")
            : null;
        return teamName is null || name is null ? name ?? teamName : $"{teamName} / {name}";
    }

    private static string? GetString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // 读取器是单例，每次取元数据时新建客户端，连接随工厂轮换
    private sealed class MetadataRetriever(IHttpClientFactory httpClientFactory) : IDocumentRetriever
    {
        public Task<string> GetDocumentAsync(string address, CancellationToken cancel)
            => new HttpDocumentRetriever(httpClientFactory.CreateClient(TeamsMessageClient.HttpClientName)).GetDocumentAsync(address, cancel);
    }
}
