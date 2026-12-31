using Leistd.Notifications.Recipients;

namespace Leistd.Notifications.Tests.TestDoubles;

/// <summary>只认识一个渠道的收件地址解析。</summary>
internal sealed class FixedRecipientResolver(string channel, string? address) : INotificationRecipientResolver
{
    public Task<string?> ResolveAsync(string userId, string requestedChannel, CancellationToken ct = default)
        => Task.FromResult(requestedChannel == channel ? address : null);
}
