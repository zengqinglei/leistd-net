using Leistd.BackgroundJobs.Queues;
using Microsoft.Extensions.DependencyInjection;

namespace Leistd.Notifications.Tests.TestDoubles;

/// <summary>先收下工作项、由用例决定何时执行：断言“入队时尚未发送”需要把两步分开。</summary>
internal sealed class DeferredQueue : IBackgroundTaskQueue
{
    public List<Func<IServiceProvider, CancellationToken, ValueTask>> Items { get; } = [];

    public ValueTask QueueAsync(Func<IServiceProvider, CancellationToken, ValueTask> workItem, CancellationToken cancellationToken = default)
    {
        Items.Add(workItem);
        return ValueTask.CompletedTask;
    }

    public bool TryQueue(Func<IServiceProvider, CancellationToken, ValueTask> workItem)
    {
        Items.Add(workItem);
        return true;
    }

    public async Task DrainAsync(IServiceProvider provider)
    {
        foreach (var item in Items)
        {
            using var scope = provider.CreateScope();
            await item(scope.ServiceProvider, CancellationToken.None);
        }
    }
}
