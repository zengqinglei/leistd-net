using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using OpenIddict.Client;

namespace Leistd.ServiceClient.OAuth.Options;

// 工作负载身份变化后让官方客户端选项重算。订阅身份选项自己的变更通知，而不是转发底层配置的重载令牌：
// 通知在身份选项重算完成之后才发出，客户端注册据此取到的一定是新值（同一重载令牌上的回调按逆注册顺序执行，客户端选项可能先于身份选项重算）。
internal sealed class ServiceAuthenticationChangeTokenSource : IOptionsChangeTokenSource<OpenIddictClientOptions>, IDisposable
{
    private readonly IDisposable? _subscription;
    private CancellationTokenSource _changed = new();

    public ServiceAuthenticationChangeTokenSource(IOptionsMonitor<ServiceAuthenticationOptions> identity)
        => _subscription = identity.OnChange((_, name) =>
        {
            if (name != Microsoft.Extensions.Options.Options.DefaultName) return;
            using var previous = Interlocked.Exchange(ref _changed, new CancellationTokenSource());
            previous.Cancel();
        });

    public string Name => Microsoft.Extensions.Options.Options.DefaultName;

    public IChangeToken GetChangeToken() => new CancellationChangeToken(Volatile.Read(ref _changed).Token);

    public void Dispose() => _subscription?.Dispose();
}
