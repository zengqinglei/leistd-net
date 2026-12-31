# 通知

站内通知：业务代码经 `INotificationPublisher` 发布，框架定案这条记录的身份、写入收件人历史（`INotificationStore`），再逐个外发渠道送出（`INotificationChannel`）。

## 何时使用

| 场景 | 推荐 |
| --- | --- |
| 需要给用户展示"通知历史"（铃铛列表、未读数） | 引入 `Leistd.Notifications.EntityFrameworkCore`，注册 `INotificationStore` |
| 需要通知到达即时弹出/刷新，无需等待用户刷新页面 | 引入 `Leistd.Notifications.AspNetCore.SignalR`，它注册一个 `INotificationChannel` |
| 同时需要历史记录 + 实时推送（最常见） | 两个实现包都引入，业务只注入 `INotificationPublisher` |
| 仅编写业务代码（发布通知），不关心底层持久化/传输 | 只引用 `Leistd.Notifications.Core` 中的接口 |
| 前端的通知中心（列表、未读数、标记已读、清空） | 引入 `Leistd.Notifications.AspNetCore`，路由组上调 `MapNotifications(configure)` |
| 旧通知要定期清理 | `AddNotificationRetention<TDbContext>()`，默认开启：已读保留 90 天、未读保留 365 天 |
| 用户可以按类型、渠道关闭通知 | 引入 `Leistd.Notifications.Settings`，`AddNotificationPreferences(...)` |
| 通知同时发邮件 | 引入 `Leistd.Notifications.Email`，`AddEmailNotifications()` 并实现收件人地址解析 |
| 通知同时发到 Lark 或 Teams 的个人与群 | 引入 `Leistd.Notifications.Lark` / `Leistd.Notifications.Teams`，`AddLarkNotifications()` / `AddTeamsNotifications()` 并实现收件人地址解析 |
| 凭据由业务自己保管（多个机器人、按需取用），只要发送能力 | 引入上面两个包，只注册 `AddLarkMessageClient()` / `AddTeamsMessageClient()` |
| 一条通知发给一组人及其外部群 | 实现 `INotificationGroupResolver`，调用 `PublishToGroupAsync` |

## 安装

```bash
# 抽象 + 默认发布器（业务代码引用；实现包已传递引用，通常无需单独添加）
dotnet add package Leistd.Notifications.Core

# 持久化（存历史通知、未读数）
dotnet add package Leistd.Notifications.EntityFrameworkCore

# 实时推送（基于 SignalR）
dotnet add package Leistd.Notifications.AspNetCore.SignalR

# 通知中心 HTTP 端点
dotnet add package Leistd.Notifications.AspNetCore

# 按用户设置决定投递；邮件、Lark、Teams 渠道
dotnet add package Leistd.Notifications.Settings
dotnet add package Leistd.Notifications.Email
dotnet add package Leistd.Notifications.Lark
dotnet add package Leistd.Notifications.Teams
```

## 注册

在 `Program.cs` / DI 配置中按需注册：

```csharp
// 前置：发布器要给每条通知盖创建时刻，IClock 由宿主注册
// （Leistd.Core 不提供 DI 扩展；DDD 基础设施包已代为注册）
builder.Services.AddSingleton<IClock, UtcClockProvider>();

// EF 包同时接上 Core 的发布器：只要历史、不要实时推送时装它一个就成立
services.AddNotificationsEfCore<MyProjectDbContext>();

// 实时推送是可选关注点，另外装
builder.Services.AddNotificationsSignalR();
```

保留期清理的逐库遍历（`ITenantDatabaseRunner`）由 `AddMultiTenancyCore()` 提供，不分库时只有宿主库；组件不代为注册。

在 `OnModelCreating` 中应用通知实体的 EF Core 配置：

```csharp
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    modelBuilder.ConfigureNotifications();
}
```

映射通知 Hub 端点（需登录）：

```csharp
app.MapNotificationHub();
```

`AddNotificationsSignalR()` 会同时注册 Core 发布器与 SignalR 传输，但不注册持久化，也不映射业务实时 Hub。`MapNotificationHub()` 默认映射到 `/hubs/notifications` 并要求登录：握手按 `HubIdentityOptions.PolicyName`（未设置时为默认策略）授权，与调用期复评同一策略。

同时使用[实时通信](./realtime.md)时，可以让通知与业务事件共用一个 Hub、一条客户端连接（ASP.NET Core 一个 Hub 对应一条连接）：把上面的 `AddNotificationsSignalR()` 换成以实时通信的 Hub 为类型参数的 `AddNotificationsSignalR<RealTimeHub>()`，并只映射实时通信的 Hub，完整注册见[与通知共用一个 Hub](./realtime.md#与通知共用一个-hub)。

此时通知的接收授权就是该 Hub 的授权要求。通知只经一个 Hub 推送：同一个 Hub 重复注册是幂等的，已选定一个 Hub 后再指定另一个（包括先调用无泛型版本）在注册时抛 `InvalidOperationException`。

`AddNotifications()` 已登记本组件错误码的非默认 HTTP 状态（具体映射见[接口参考](#接口参考)），宿主不需要另行组合。

`INotificationChannel` 可注册多个；`INotificationStore` 必须且只能注册一个。只要瞬态推送而不要历史时使用[实时通信](./realtime.md)。

映射通知中心端点（只作用于当前用户）。端点把参数越界与不可操作的身份以异常报告，宿主须接入[全局异常处理](./exception-handling.md#注册)（`AddGlobalExceptionHandler()` 与 `UseGlobalExceptionHandler()`），它们才会按约定成为 400 与对应状态码，否则是 500：

```csharp
// 策略名必填：组件不内置默认策略，也不在路由组上套宿主默认策略
app.MapGroup("/api/v1/notifications").MapNotifications(options => options.AccessPolicy = "App.CurrentUser");
```

启用保留期清理（需要后台作业调度器与分布式锁，见[后台作业](./background-jobs.md)）。`Leistd:Notifications:Retention:Enabled` 关闭时任务照常排期、到点跳过且不记完成，作业状态显示为 `SwitchedOff`：

```csharp
builder.Services.AddMultiTenancyCore();            // 提供逐库遍历；不分库时清单只有宿主库
builder.Services.AddNotificationRetention<MyProjectDbContext>();
```

登记通知类型与级别。级别只有普通、紧急两级，跟随类型、不入库；没有登记的类型按普通处理，可以多次调用、逐处叠加：

```csharp
builder.Services.AddNotifications(options =>
{
    options.Types.Add(new NotificationTypeDefinition("Security", NotificationUrgency.Urgent));
    options.Types.Add(new NotificationTypeDefinition("System"));
});
```

增加外部渠道，按用户偏好过滤投递：

```csharp
using Microsoft.Extensions.DependencyInjection.Extensions;

builder.Services.AddInProcessBackgroundJobs();     // 外部渠道经后台队列发送
builder.Services.AddEmailNotifications();
builder.Services.AddLarkNotifications();
builder.Services.AddTeamsNotifications();
builder.Services.TryAddTransient<INotificationRecipientResolver, UserEmailRecipientResolver>();

builder.Services.AddNotificationPreferences(options =>
{
    options.SettingGroup = "Notifications";
    options.Channels.Add(new NotificationChannelPreference(EmailNotificationChannel.ChannelName));
    options.Channels.Add(new NotificationChannelPreference(LarkNotificationChannel.ChannelName));
    options.Channels.Add(new NotificationChannelPreference(TeamsNotificationChannel.ChannelName, EnabledByDefault: false));
    options.MandatoryDeliveries.Add(new NotificationDelivery("Security", INotificationChannel.InAppName));
});
```

`INotificationRecipientResolver` 由宿主实现，按渠道返回收件人的地址，没有时返回 `null`，这一次不投：邮件是已验证的邮箱，Lark 是工作邮箱，Teams 是微软账号的对象标识。

设置了 `SettingGroup`（设置分组标识）并登记了类型时，组件定义下表的用户级布尔设置，宿主不再手写；它们对客户端可见，英文显示名可由宿主词条 `Setting:{设置名}` 覆盖：

| 设置 | 默认 |
| --- | --- |
| `Notifications.{类型}.InApp` | 开 |
| `Notifications.{类型}.{外部渠道}` | 紧急类型开，普通类型关 |
| `Notifications.{类型}.{渠道}`，在 `MandatoryDeliveries` 里 | 开，只读：写入与清除返回 `Setting:ReadOnly` |
| `Notifications.Channels.{外部渠道}` | 渠道总开关，按登记时的 `EnabledByDefault` |

前缀 `Notifications` 可用 `SettingNamePrefix` 换掉。投递时依次判断：必达 → 渠道总开关 → 该类型的选择；没有定义对应设置的一律视为开。站内没有总开关，关闭外部渠道不影响站内。

没有登记类型时只为必达组合定义设置，不设分组时不定义任何设置，其余由宿主自己定义。设置分组后宿主不得再定义同名设置，否则首次解析设置定义时抛 `InvalidOperationException`。

前置：宿主须已注册 `AddUnitOfWork()` 与 `AddUnitOfWorkEfCore()`，EF 存储经 `IDbContextProvider<TDbContext>` 取得本工作单元已解析连接的上下文。

## 使用

**发布通知**——注入 `INotificationPublisher`，发布给指定用户：

`Title` 和 `Content` 保存为发布时的文本快照，由调用方按收件人语言渲染后传入。

```csharp
public class OrderNotifier(INotificationPublisher notificationPublisher)
{
    public async Task ApproveOrderAsync(string userId, string orderNo)
    {
        await notificationPublisher.PublishToUserAsync(userId, new NotificationInputDto
        {
            Title = "订单已通过审批",
            Content = $"订单 {orderNo} 已通过审批",
            Type = "Approval", // 类别由业务项目自己定义
            Link = $"/orders/{orderNo}",
            RelatedEntityId = orderNo,
            RelatedEntityType = "Order",
        });
    }
}
```

**发给一个组**——组由业务定义，解析器给出成员与外部群：

```csharp
public class OpsGroupResolver : INotificationGroupResolver
{
    public Task<NotificationGroup> ResolveAsync(string groupKey, CancellationToken ct = default)
        => Task.FromResult(new NotificationGroup(
            MemberUserIds: ["user-1", "user-2"],
            Chats: [new NotificationChat(LarkNotificationChannel.ChannelName, "oc_ops")]));
}

public class OpsAlertNotifier(INotificationPublisher notificationPublisher)
{
    public Task AlertAsync(string summary, CancellationToken ct = default)
        => notificationPublisher.PublishToGroupAsync(
            "ops",
            // 每个成员各渲染一次，userId 是收件人；外部群共用一份，userId 为 null，只发标题与链接
            (userId, token) => Task.FromResult(new NotificationInputDto { Title = summary, Type = "OpsAlert", Link = "/ops" }),
            NotificationGroupTargets.All,
            ct);
}
```

解析器注册为 `INotificationGroupResolver`；没有注册时 `PublishToGroupAsync` 抛 `InvalidOperationException`。

查询通知历史只需注入 `INotificationStore`：

```csharp
public class MessageCenter(INotificationStore notificationStore)
{
    public async Task<IReadOnlyList<NotificationOutputDto>> GetLatestAsync(
        string userId,
        CancellationToken ct = default)
        => (await notificationStore.GetByUserAsync(userId, new PageRequest { Limit = 50 }, ct: ct)).Items;
}
```

**只用发送客户端**——凭据每次由调用方传入，失败以 `ChatDeliveryException` 报告：

```csharp
public class LarkGroupSender(ILarkMessageClient client)
{
    public async Task<bool> TrySendAsync(LarkAppCredentials app, string chatId, string deliveryId, CancellationToken ct)
    {
        try
        {
            await client.SendToChatAsync(
                app, chatId, new ChatMessage("支付服务不可用", "请立即处理", Urgency: NotificationUrgency.Urgent), deliveryId, ct);
            return true;
        }
        catch (ChatDeliveryException ex) when (ex.Failure == ChatDeliveryFailure.Retryable)
        {
            return false; // 确定没有发出：等 ex.RetryAfter 之后可以重发
        }
    }
}
```

**接收 Teams 机器人的安装事件**——端点由宿主映射，身份由 `ITeamsActivityReader` 按回调签名校验：

```csharp
app.MapPost("/teams/messages", async (HttpRequest request, ITeamsActivityReader reader, CancellationToken token) =>
{
    using var body = new StreamReader(request.Body);
    var installation = await reader.ReadAsync(
        request.Headers.Authorization,
        await body.ReadToEndAsync(token),
        app.Configuration["Leistd:Notifications:Teams:AppId"]!,
        token);

    // installation.Installed 为真时保存 ConversationId 与 ServiceUrl，为假时删除；与安装无关的事件为 null
    return Results.Ok();
}).AllowAnonymous();
```

签名不符时抛 `UnauthorizedAccessException`。

## 接口参考

`Leistd.Notifications` 命名空间（`Leistd.Notifications.Core` 包）：

| 成员 | 说明 |
| --- | --- |
| `INotificationPublisher` | 通知发布器，业务层唯一入口，不感知底层传输 |
| `INotificationPublisher.PublishToUserAsync(userId, notification, ct)` | 推送给指定用户；`userId` 为 `string`，`notification` 为 `NotificationInputDto` |
| `INotificationPublisher.PublishToGroupAsync(groupKey, render, targets, ct)` | 发给一个组：成员去重后逐人投递，外部群每群一条；`targets` 取 `Members`、`Chats` 或 `All`（默认） |
| `INotificationGroupResolver.ResolveAsync(groupKey, ct)` | 宿主实现：返回 `NotificationGroup`（成员用户标识、外部群 `NotificationChat(Channel, Address)`） |
| `AddNotifications(configure?)` / `NotificationOptions` | `Types` 登记 `NotificationTypeDefinition(Name, Urgency)`；`UrgencyOf(type)` 取级别，没有登记的为 `Normal` |
| `INotificationChatChannel.DeliverToChatAsync(address, notification, ct)` | 能发到外部群的渠道在实现 `INotificationChannel` 的同一个类上附加实现，不单独注册；只发标题与链接 |
| `INotificationRecipientResolver.ResolveAsync(userId, channel, ct)` | 宿主实现：收件人在该渠道的地址，没有时返回 `null` |
| `NotificationLinks.Resolve(link, publicBaseUrl)` | 站外渠道附链接用：绝对 http(s) 地址原样返回，`/` 开头的站内链接拼上站点地址，其余返回 `null` |
| `INotificationChannel` | 通知外发渠道，只负责把已定案的通知送出去，由具体介质实现（如 SignalR）；业务代码用 `INotificationPublisher` |
| `INotificationChannel.Name` | 渠道名，投递过滤按它区分；站内实时推送用 `INotificationChannel.InAppName` |
| `INotificationChannel.DeliverAsync(userId, notification, ct)` | 投递给指定用户；`notification` 已由发布器补齐 `Id`/`CreationTime` |
| `INotificationDeliveryFilter.ShouldDeliverAsync(userId, notification, channel, ct)` | 这条通知是否经该渠道投给该用户；默认一律投递，宿主按用户偏好替换 |
| `INotificationChannel.InAppName` | 站内渠道名（`"InApp"`）：通知历史与实时推送共用这一个开关 |
| `INotificationStore` | 通知持久化接口；必需且只能有一个实现 |
| `INotificationStore.SaveAsync(notification, userId, ct)` | 保存通知 |
| `INotificationStore.GetByUserAsync(userId, page, unreadOnly, ct)` | 按创建时间倒序分页获取用户通知，`unreadOnly` 只取未读；返回 `PagedResult<NotificationOutputDto>` |
| `INotificationStore.DeleteAsync(notificationId, userId, ct)` / `DeleteAllAsync(userId, ct)` | 删除用户自己的一条 / 全部通知；删除账号时调用后者清理孤儿行 |
| `MapNotifications(configure)` | AspNetCore 包：`AccessPolicy` 必填；`GET /`（`offset` / `limit` / `unreadOnly`，按 `GetNotificationsInputDto` 校验，越界抛 `ValidationException`、经全局异常处理为 400；返回 `PagedResult<NotificationOutputDto>`）、`GET /unread-count`、`PUT /{id}/read`、`PUT /read-all`、`DELETE /`、`DELETE /{id}` |
| 默认 HTTP 状态 | 组件默认状态：`NotificationErrorCodes.IdentityCannotOperate` → 403。由 `AddNotifications()` 自动登记；宿主 `MapCode` 可覆盖 |
| `AddNotificationRetention<TDbContext>(configure?, configSectionPath?)` | EF 包：绑定 `configSectionPath`（默认 `Leistd:Notifications:Retention`）并启动期校验，校验消息按实际路径报键，重复调用换用另一配置节时抛出；登记集群周期任务 `notifications.retention` |
| `AddNotificationPreferences(configure?)` | Settings 桥接包：以 `NotificationPreferenceOptions`（前缀、必达组合、外部渠道 `Channels`、设置分组 `SettingGroup`）替换默认投递过滤器，并按[注册](#注册)中的表定义设置 |
| `AddNotificationsSignalR()` / `AddNotificationsSignalR<THub>()` | SignalR 包：通知经 `NotificationHub`（配 `MapNotificationHub`）或宿主指定的 Hub 推送；客户端方法名 `NotificationClientMethods.Received`（`Notifications.Received`） |
| `AddEmailNotifications(configure?, configSectionPath?)` | Email 桥接包：绑定 `Leistd:Notifications:Email`（`EmailNotificationOptions.PublicBaseUrl` 可选，配置时启动期校验为绝对 http(s) 地址），登记 `EmailNotificationChannel`，重复调用换用另一配置节时抛出；经后台队列异步发送 |
| `AddLarkNotifications(configure?, configSectionPath?)` / `AddTeamsNotifications(configure?, configSectionPath?)` | Lark、Teams 包：发送客户端加通知渠道，渠道名见 `LarkNotificationChannel.ChannelName`、`TeamsNotificationChannel.ChannelName`；重复调用换用另一配置节时抛出 |
| `AddLarkMessageClient()` / `AddTeamsMessageClient()` | 只注册发送客户端（Teams 另含 `ITeamsActivityReader`），不读配置；宿主先注册了自己的实现时保留宿主的 |
| `ILarkMessageClient` | `SendToUserAsync`（工作邮箱）、`SendToChatAsync`（群编号）、`SendToWebhookAsync`（群自定义机器人，可带签名密钥）、`ListChatsAsync`（机器人所在的全部群） |
| `ITeamsMessageClient` | `SendToUserAsync`（用户对象标识）、`SendToConversationAsync`（会话编号；`serviceUrl` 为 `null` 时用公有云的全局地址）、`SendToWebhookAsync`（Workflows） |
| `ITeamsActivityReader.ReadAsync(authorizationHeader, body, appId, ct)` | 校验 Bot Connector 回调并返回 `TeamsInstallation`（安装或移除、会话类型与编号、服务地址、租户、名称）；与安装无关的事件返回 `null` |
| `ChatMessage` | 两个客户端共用的消息：`Title`、`Text?`、`LinkUrl?`、`LinkText?`（默认 `View details`）、`Urgency` |
| `ChatDeliveryException` | 发送失败：`Failure` 为 `Rejected`（平台明确拒绝）、`Retryable`（确定没有发出，可带 `RetryAfter`）或 `Unknown`（结果未知，重发可能重复）；`Code` 为平台错误码。消息不含地址、令牌与密钥 |
| `INotificationStore.MarkAsReadAsync(notificationId, userId, ct)` | 标记单条通知为已读 |
| `INotificationStore.MarkAllAsReadAsync(userId, ct)` | 标记用户所有通知为已读 |
| `INotificationStore.GetUnreadCountAsync(userId, ct)` | 获取用户未读通知数量 |
| `NotificationInputDto` | 发布输入：`Title`（必填）、`Content?`、`Type`（业务自定义字符串，默认 `"System"`）、`Link?`、`Icon?`、`RelatedEntityId?`、`RelatedEntityType?`、`Metadata?`；`Id`、`CreationTime`、`IsRead` 由发布器按收件人定案 |
| `GetNotificationsInputDto` | 通知列表查询入参，派生 `PageRequest`：`Limit` 默认 `DefaultLimit`（50）、取值 1–`MaximumLimit`（100），`UnreadOnly` 只取未读；`Sorting` 不生效 |
| `NotificationOutputDto` | 读取与实时传输输出：在 `NotificationInputDto` 的字段上加 `Id`、`IsRead`、`CreationTime`、`Urgency`；`Urgency` 按当前登记的类型得出，JSON 恒为 `"normal"` / `"urgent"`；`Id` 是该用户那条记录的标识，标记已读时使用 |

## 实现行为

### Leistd.Notifications.Core（`NotificationPublisher` 默认发布器）

- `PublishToUserAsync` 先写入 Store，再依次调用所有渠道（`INotificationChannel`）；Store 写入失败终止发布。
- 投不投由 `INotificationDeliveryFilter` 决定：先问站内（`INotificationChannel.InAppName`），不投则既不写 Store、也不调用站内渠道；其余渠道逐个按 `Name` 问。
  默认过滤器一律投递；要按用户偏好过滤时，在 `AddNotifications` 之前注册自己的实现（或之后用 `Replace`）。过滤器抛出的异常会让本次发布失败。
- 创建时刻只来自 `IClock.Now`，发布输入不能指定。
- 通知按用户寻址并保留历史；realtime 按客户端订阅的资源寻址。两个组件默认使用各自的 Hub、可独立安装，也可经 `AddNotificationsSignalR<THub>()` 共用一个 Hub。
- 业务代码只注入 `INotificationPublisher`；直接调用 `INotificationChannel` 会绕过历史写入。
- `PublishToGroupAsync` 对每个成员走与 `PublishToUserAsync` 相同的路径。外部群不写历史、不经投递过滤器，每个群拿到的通知 `Id` 各不相同。
  单个成员或单个群失败只记 `LogError`，其余继续；调用方取消照常传播。日志不写群地址。
- 多个 `INotificationChannel` 按注入顺序串行 `await`，非并行、非后台任务。

### Leistd.Notifications.AspNetCore.SignalR（实时推送）

- `NotificationHub` 没有可供客户端调用的方法，也不做分组；它只是接收端点。
- 渠道用 `Clients.User(userId)` 寻址，经注册时选定的 Hub 推送；客户端方法名为 `NotificationClientMethods.Received`（`Notifications.Received`）。
  业务事件不要使用 `Notifications.` 前缀。
- `DeliverAsync` 不吞异常；`NotificationPublisher` 逐个渠道捕获、记 `LogError`、继续下一个，一个渠道送不到不会让 `PublishToUserAsync` 失败。
  调用方取消（`OperationCanceledException` 且 `ct` 已取消）如实向上传播。
- `AddNotificationsSignalR` 内部调用 `AddNotifications()` 与基座的 `AddSignalRAmbientContext()`，不碰 `HubOptions`。
- `MapNotificationHub` 只映射通知自身的 Hub；同时需要业务实时事件时另行调用 `AddRealTimeSignalR` 与 `MapRealTimeHub`，或用 `AddNotificationsSignalR<RealTimeHub>()` 共用一个 Hub。

### Leistd.Notifications.EntityFrameworkCore（持久化）

- `EfCoreNotificationStore<TDbContext>` 经 `dbContext.Set<NotificationRecord>()` 操作，宿主 DbContext 需在 `OnModelCreating` 调用 `ConfigureNotifications()`。
- `CreationTime` 由发布器定好、经 `FromDto` 带入，不依赖审计拦截器；`CreatorId` 仍由审计拦截器填充。
- `GetByUserAsync` 按 `CreationTime` 倒序、同刻按 `Id` 倒序排序；`PageRequest.Sorting` 不生效。
- 级别不入库：读取时按类型补上，改了类型的级别，历史随之变化。
- 保留期清理按物理库逐个执行，每批一个事务；已读与未读都按创建时间计，未读的保留天数不得短于已读。
- `MarkAsReadAsync` 幂等：`notificationId` 不是 `Guid`、查不到记录或已读时直接返回；仅在从未读变为已读时更新 `IsRead` 与 `ReadAt` 并保存。
- `MarkAllAsReadAsync` 只批量标记未读记录；没有未读时不保存。
- 索引：`(UserId, CreationTime)`（通知列表）、`(UserId, IsRead)`（未读数）、单列 `CreationTime`（保留期清理整库按时间扫）。表名沿用 EF Core 默认约定。

### Leistd.Notifications.Email（邮件渠道）

- 邮件渠道按纯文本发送正文，链接另起一段附上：绝对 http(s) 地址原样附上，以 `/` 开头的站内链接在配置了 `PublicBaseUrl` 时拼成绝对地址，其余不附；需要定制邮件版式时实现自己的 `INotificationChannel`。队列满时丢弃这一封并记警告，站内通知不受影响。
- 站点地址直接拼在链接前：带路径前缀的站点写 `https://example.com/portal`，前端用哈希路由时写 `https://example.com/#`；不从请求推导。Lark、Teams 渠道的 `PublicBaseUrl` 相同。

### Leistd.Notifications.Lark、Leistd.Notifications.Teams（聊天渠道）

- 消息是一张卡片：标题（紧急红色、普通蓝色）、正文、打开链接的按钮；没有正文或链接时不出对应部分。正文按纯文本显示，不解析 Markdown。
- 渠道发给个人时带正文；发到外部群时只有标题与按钮，不带 `Content`，因为群里的人不一定有权看详情。直接使用发送客户端时由调用方决定是否填 `ChatMessage.Text`。
- 外部群的地址以 `https://` 开头时按 Webhook 发送，否则作为 Lark 群编号或 Teams 会话编号，由配置的应用发送。
- 渠道经后台队列发送：队列满时丢弃这一条并记警告，发送失败由队列记日志，不重试。
- 客户端缓存令牌，按整套凭据区分、到期前 5 分钟换新；不重试、不限流、不熔断，由调用方按 `ChatDeliveryException.Failure` 决定。单次请求的时限是 30 秒。
- 失败归类：限流为 `Retryable`；建立连接前失败、取令牌或 Teams 建会话时中断也为 `Retryable`；消息请求发出后超时、断开或返回 5xx 为 `Unknown`，Lark 回报同一幂等键的上一次请求仍在发送时也为 `Unknown`；其余为 `Rejected`。
- Lark 应用消息带幂等键时，同一个键 1 小时内最多发出一条，键不超过 50 个字符；渠道以通知 `Id` 为键。Lark 与 Teams 的 Webhook、Teams 机器人没有幂等键。
- Teams 的 Webhook 返回成功只表示工作流已受理，是否发到频道以工作流的运行记录为准。

## 配置项（`Leistd:Notifications:Lark`）

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `AppId`、`AppSecret` | 空 | 应用凭据，同时配置。不配时不投个人，外部群只能用 Webhook 地址 |
| `WebhookSigningSecret` | 空 | 群自定义机器人的签名密钥，本渠道的全部 Webhook 共用；没有启用签名校验时不配 |
| `PublicBaseUrl` | 空 | 站点对外地址，绝对 http(s) 地址；不配时站内链接不出按钮 |
| `LinkText` | `View details` | 按钮文字 |

## 配置项（`Leistd:Notifications:Teams`）

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `AppId`、`AppSecret`、`TenantId` | 空 | 单租户机器人的凭据，同时配置。不配时不投个人，外部群只能用 Webhook 地址 |
| `PublicBaseUrl` | 空 | 站点对外地址，绝对 http(s) 地址；不配时站内链接不出按钮 |
| `LinkText` | `View details` | 按钮文字 |

## Lark 与 Teams 的平台前置条件

| 平台 | 发给个人 | 发到群 |
| --- | --- | --- |
| Lark（国际站 `open.larksuite.com`） | 应用启用机器人能力、开通 `im:message:send_as_bot` 权限，收件人在应用的可用范围内 | 应用机器人须已进群；或在群里添加自定义机器人，使用它的 Webhook 地址 |
| Teams（公有云） | 单租户 Bot，收件人已安装该应用（通常由管理员统一安装） | 应用已安装到团队或群聊，会话编号取自安装事件；或用 Workflows 的“收到 Webhook 请求时”触发器生成地址 |

用 `ILarkMessageClient.ListChatsAsync` 列出机器人所在的群时，应用还须开通 `im:chat:readonly`、`im:chat:read`、`im:chat.group_info:readonly`、`im:chat` 之一。

Webhook 地址本身就是凭据，按密钥保存。两个客户端不把请求写进日志与追踪数据，宿主另加的出站日志也不能记录这些地址。

## 非 Hub 进程发布

独立的 Worker 经 `INotificationPublisher` 发通知时，历史照常写入，站内推送经背板送到连在 API 节点上的收件人。Worker 的组合与 API 相同，只是不映射 Hub：

- 发布器的前提照旧：`IClock` 与唯一的 `INotificationStore`（用 EF 存储时连同它的数据库、工作单元与租户组合，见[注册](#注册)）；投递偏好、邮件等渠道按 API 的组合注册。
- `AddNotificationsSignalR<THub>()` 选与 API **同一个** Hub：API 让通知与实时通信共用实时通信的 Hub 时，Worker 也要以那个 Hub 为类型参数。
- 注册同一背板与同一通道前缀，不调用 `MapNotificationHub()`。

```csharp
using StackExchange.Redis;

// Worker：与 API 选同一个 Hub（这里 API 用的是通知自己的 Hub）
builder.Services.AddNotificationsSignalR();
builder.Services.AddSignalR().AddStackExchangeRedis(redisConnectionString, options =>
    options.Configuration.ChannelPrefix = RedisChannel.Literal("my-app:production:"));
```

背板、前缀、会话粘滞与失败语义见 [SignalR 基座](./aspnetcore-signalr.md#多实例部署)；推送失败按渠道隔离，不影响历史写入。

## 注意事项

- 本组件只面向人：每条通知都有归属用户、写入历史、计入未读数。推给订阅了某资源的连接（无历史）用[实时通信](./realtime.md)的 `IBusinessEventPublisher`。
- SignalR 包无独立 Options；心跳、超时用 `AddSignalR(o => ...)` 配，`UserIdentifier` 的 claim 解析顺序见 [SignalR 基座](./aspnetcore-signalr.md)。
- 通知 `Type` 与渠道名（`INotificationChannel.Name`，如 `"InApp"`、`"Email"`）是开放标识符，按定义原样传输与存储，不随 JSON 命名策略改写：
  它们落在 `NotificationRecord.Type` 并拼进偏好设置名（`{SettingNamePrefix}.{Type}.{Channel}`），改写法等于换身份，须迁移历史与偏好。
- 组的成员与外部群由业务的 `INotificationGroupResolver` 决定，组件不保存组。成员在当前调用里逐人投递，全员公告这类大批量发布放到后台任务里执行。
- `PublishToUserAsync` 为每次发布生成 `Id`（`Guid.CreateVersion7().ToString("N")`）与 `CreationTime`（`IClock.Now`），并把同一个对象先交给 Store、再交给所有渠道，
  库里与推送里的 ID 一致。`NotificationRecord.FromDto` 遇到不是 Guid 的 `Id` 抛 `ArgumentException`。
- 传给 `PublishToUserAsync` 的 `userId` 必须等于该客户端的 SignalR `UserIdentifier`（按 `ClaimTypeOptions.UserIds` 解析），否则推送静默落空。
- `PublishToUserAsync` 成功返回不代表实时推送送达（客户端可能未连接）；需要送达保证时依赖持久化历史与客户端拉取未读数。
- `NotificationHub` 要求登录；它没有客户端可调用的方法，授权只在握手时执行：账号之后被禁用或会话被撤销，既有连接不会被关闭，照常收到推送，直到断线重连（握手按 Hub 策略重新授权）或页面关闭。
  经 `AddNotificationsSignalR<RealTimeHub>()` 共用实时 Hub 时，连接还会在下一次 `Subscribe`/`Unsubscribe` 复评失败时中止，前提见[实时通信](./realtime.md#注意事项)。
- 发布方负责建立租户上下文：`NotificationRecord` 实现 `IMultiTenant`，`TenantId` 按实体进入跟踪时的当前租户落值。后台作业、消息消费者须先
  `ICurrentTenant.Change(tenantId)`（或 `IAmbientContext.Begin`）再发布，否则通知落成宿主行，表现为“推送收到了、未读数却是 0”。
- 多副本部署须配置 SignalR 背板，否则推送只到达连在本节点的客户端，见 [SignalR 基座](./aspnetcore-signalr.md#多实例部署)。
- 令牌到期不会自动断开连接（未配置 `CloseOnAuthenticationExpiration`）；确需到期即断时显式开启，并用真实 SignalR Client 验证。它只按认证到期断开，不感知账号禁用或撤销。
- 用 Bearer 认证时，浏览器客户端的令牌只能放进查询串，宿主须在认证之前接入 SignalR 基座的 `UseHubAccessToken()`，见 [SignalR 基座](./aspnetcore-signalr.md#注册)。

## 相关

- [当前用户与身份信息](./security.md)
