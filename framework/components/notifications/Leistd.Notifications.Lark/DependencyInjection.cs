using Leistd.Notifications.Channels;
using Leistd.Notifications.Chats;
using Leistd.Notifications.Lark.Channels;
using Leistd.Notifications.Lark.Messages;
using Leistd.Notifications.Lark.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Leistd.Notifications.Lark;

/// <summary>Lark 发送客户端与通知渠道的注册入口。</summary>
public static class DependencyInjection
{
    /// <summary>只注册发送客户端 <see cref="ILarkMessageClient"/>，凭据由调用方每次传入。</summary>
    /// <remarks>
    /// 经命名客户端 <c>Leistd.Notifications.Lark</c> 发出请求，该客户端不跟随重定向，也不把请求写进日志与追踪数据：Webhook 地址本身就是凭据。
    /// 可重复调用，结果与调用一次相同；宿主已注册自己的 <see cref="ILarkMessageClient"/> 时保留宿主的。
    /// </remarks>
    public static IServiceCollection AddLarkMessageClient(this IServiceCollection services)
    {
        if (services.Any(descriptor => descriptor.ServiceType == typeof(ILarkMessageClient)))
        {
            return services;
        }

        services.AddMemoryCache();
        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient(LarkMessageClient.HttpClientName, client => client.Timeout = ChatHttp.RequestTimeout)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                // 出站追踪会记下地址里的路径
                ActivityHeadersPropagator = null
            })
            .RemoveAllLoggers();
        services.AddSingleton<ILarkMessageClient, LarkMessageClient>();
        return services;
    }

    /// <summary>注册发送客户端与通知渠道 <see cref="LarkNotificationChannel"/>：绑定配置节，再应用宿主的编程式配置（代码覆盖配置文件）。</summary>
    /// <remarks>
    /// <para>宿主还需注册 <c>INotificationRecipientResolver</c>（Lark 渠道返回工作邮箱）与后台任务队列（如 <c>AddInProcessBackgroundJobs()</c>）。
    /// 启用通知偏好时，渠道段取 <see cref="LarkNotificationChannel.ChannelName"/>。</para>
    /// <para>选项在启动期校验。可重复调用：服务只注册一次，<paramref name="configure"/> 每次都叠加。</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// builder.Services.AddLarkNotifications();
    /// builder.Services.AddScoped&lt;INotificationRecipientResolver, UserRecipientResolver&gt;();
    /// </code>
    /// </example>
    /// <param name="services">服务集合。</param>
    /// <param name="configure">编程式配置，在配置节绑定之后应用。</param>
    /// <param name="configSectionPath">配置节路径，默认 <c>Leistd:Notifications:Lark</c>；重复调用换用另一配置节时抛出 <see cref="InvalidOperationException"/>。</param>
    public static IServiceCollection AddLarkNotifications(
        this IServiceCollection services,
        Action<LarkNotificationOptions>? configure = null,
        string configSectionPath = LarkNotificationOptions.SectionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configSectionPath);

        // 选项只有一份：换用另一配置节的重复调用会让校验消息报错键名
        if (services.Select(descriptor => descriptor.ImplementationInstance).OfType<LarkNotificationOptionsValidator>().FirstOrDefault()
                is { } registered && registered.ConfigSectionPath != configSectionPath)
        {
            throw new InvalidOperationException(
                $"AddLarkNotifications() already binds '{registered.ConfigSectionPath}'; it cannot also bind '{configSectionPath}'.");
        }

        var options = services.AddOptions<LarkNotificationOptions>().BindConfiguration(configSectionPath);
        if (configure is not null)
        {
            options.Configure(configure);
        }

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<LarkNotificationOptions>>(
            new LarkNotificationOptionsValidator(configSectionPath)));
        options.ValidateOnStart();

        services.AddLarkMessageClient();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<INotificationChannel, LarkNotificationChannel>());
        return services;
    }
}
