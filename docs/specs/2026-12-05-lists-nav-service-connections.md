---
status: 进行中
---

# 列表规范、导航错误处理与服务连接设置

## 1. 需求

来源是下游「服务客户端界面管理」主题的总结（开放应用调整，§5）。下面是评估结论，用户已确认（2026-12-05：页签铺满，一次做完不分批，端到端闭环）。

| 条目 | 处理 |
| --- | --- |
| 列表：破坏性动作 | 一律收进「…」，放在分隔线之后，作 destructive 项；桌面平铺的只剩非破坏性动作。按后果认定，不只看现有红色项：删除，以及撤销访问、使旧凭据失效或使待处理记录失败的动作（用户停用、重置两步验证，租户停用，开放应用重置密钥，Webhook 停用与密钥轮换，租户人员移除访问等） |
| 列表：整行点击 | 只保留给只读记录列表（打开只读详情）；可编辑实体的列表只从操作列打开；操作记录维持现状，用展开按钮 |
| 页签：页面级主页签 | 铺满一行：列表加 `w-full`（Helm 触发器已带 `flex-1`），外层保留 `border-b`；分布式事件页的带计数页签约束触发器最小宽度与标签布局，保证窄屏也能等宽铺满，不改全局组件 |
| 导航错误处理 | 使用官方 `withNavigationErrorHandler`；懒加载分块加载失败时整页重载一次，防循环；全局错误处理器跳过已处理的导航错误；排查组件销毁后 `firstValueFrom` 抛 EmptyError 的写法 |
| 服务连接设置样板 | 资源形态加「服务连接」宿主级设置分组，绑定 `Leistd:ServiceAuth:ClientId`、`ClientSecret`（加密、只写，界面显示是否已有覆盖值，不显示尾四位）与 Identity 客户端的 `BaseAddress`（写入时校验绝对 HTTP(S) 地址）；写系统设置要求近期多因素认证（框架 `[RequireStepUp]`） |
| 「首项 + N」组件、scope 冷启动 | 模板已有，不改 |
| i18n 类别豁免；可编辑抽屉 Tabs；抽屉 3xl；页脚跳转按钮 | 不采纳（理由见评估回执） |

### 验收（Given/When/Then）

1. Given 任一管理列表（含工作区形态的租户人员表）的操作列，Then 按后果认定的破坏性动作只出现在「…」菜单分隔线之后，作 destructive 项；`<sm` 时全部动作都在「…」里，顺序一致；只有查看权限的窄屏行仍正常。
2. Given 用户管理等可编辑实体的列表，When 点击行空白处，Then 不打开任何对话框或抽屉；投递日志与分布式事件记录点行仍打开详情，操作记录仍用展开按钮。
3. Given 有页面级主页签的页面（Webhook、分布式事件，宿主与租户两种），Then 页签列表占满内容宽度，触发器等宽平分，窄屏也成立。
4. Given 发版后旧的懒加载分块已不存在，When 导航到带查询参数的该路由，Then 页面整页重载一次到完整目标地址（Path 与 Hash 两种路由策略都成立）并加载新版本；重载后仍失败时不再循环，显示错误提示。
5. Given 导航错误已由处理器处理，Then 全局错误处理器不再弹通用错误提示。
6. Given 资源形态，When 管理员打开系统设置，Then 出现「服务连接」分组：机器客户端 ID、密钥（只写，显示是否已有覆盖值）、Identity 地址。保存后无需重启：换 ClientId 后下一次机器调用用新凭据；只换密钥时下一次实际取令牌用新密钥（已缓存令牌用到过期，框架既定行为）；之后新建的客户端用新地址。非法地址在保存时被拒。
7. Given 资源形态（带前端）中已配置第二因子、会话认证超过窗口的宿主管理员，When 保存系统设置，Then 弹「确认是你本人」，完成小窗验证后自动保存成功；读取设置不受影响。纯 API 资源形态的 Bearer 写入收到 RFC 9470 挑战。

## 2. 方案

- **规范**：`template/docs/standards/frontend-lists.md` §2 操作列规则、§3 整行点击、页签规则同步修改。读取成本按棘轮，同篇去重抵消，不抬上限。
- **页面**：按规范调整模板里平铺破坏性按钮的表格操作列（用户、角色、租户、租户人员、开放应用、Webhook 订阅等），以及可编辑实体列表的整行点击；只读记录列表不动。菜单用 Spartan 的分隔线与 destructive 项。两处主页签按铺满写法调整。
- **账户页 EmptyError**：沿用资料保存与设置口令已有的写法，即 `firstValueFrom(..., { defaultValue })` 在取消后提前退出；先定位会无值完成的调用点，保留请求失败的提示。
- **导航错误**：
  - 在 `app.config.ts` 的 `routerFeatures` 加 `withNavigationErrorHandler`，同时加官方 `withRouterConfig({ resolveNavigationPromiseOnError: true })`：导航失败统一解析为 `false`，不再以拒绝的 Promise 交给全局处理器；普通导航失败与重载后再次失败的提示都在这一个入口。
  - 识别分块加载失败（`ChunkLoadError`，或动态导入失败的消息），用会话存储记一次标记；在 Router 回滚后用 `Location.replaceState(event.url)` 设好完整目标（经当前路由策略与基路径，Hash 形态同样成立），再整页重载。标记存在时不再重载，显示错误提示；成功导航后清除标记。
  - `firstValueFrom` 在组件销毁后报 EmptyError 的地方，改为不把它当作错误；具体写法实施时按现有代码选择，例如 `firstValueFrom(x, { defaultValue })`，或识别 EmptyError 后跳过。
- **服务连接设置**（RemoteTokenAuth）：
  - 新增设置组 `ServiceConnections`，含 ClientId、ClientSecret（`IsEncrypted`）、Identity `BaseAddress`。
  - 在 `HostSettingBindings` 绑定到 `Leistd:ServiceAuth:*` 与 `Leistd:ServiceClients:Identity:BaseAddress`，做法同 ExternalLogin 的嵌套键直列，不参与整组校验。
  - 设置页的加密项沿用现有只写显示（`HasSecretValue`，表示库里是否已有覆盖值）。
  - 地址沿用 `ISettingValueValidator` 的写入校验（同遥测导出地址），只在写入入口校验一次绝对 HTTP(S) 基址。
  - 资源形态给设置写入端点加 step-up：`ComponentEndpoints.WithMetadataOn(SettingEndpoints.SetForCurrentTenantName, new RequireStepUpAttribute())`，不放进写入策略或分组策略（否则影响 GET 的 `CanManage`）。沿用现有的 403、小窗与重发链路；纯 API 形态走 Bearer 挑战。
  - 新增分组按设置规范补 Host 子权限、译文、图标与 Mock。
  - 无因子豁免的查询失败（例如刚保存了不配套的 ClientId 或连错的地址）时，按「有因子」处理，返回正常的 step-up 挑战，不报 5xx：仍不豁免，但管理员可经小窗完成多因素后改回设置（代码审查阻塞项 1；取代 2026-12-05 step-up 规格里「查询失败照常抛出」的写法）。
  - 首次配置由部署配置引导：部署提供可用的 Identity 连接、Authority 与 scope；`Leistd:ServiceAuth` 节在 API 构建前决定是否安装认证处理器，所以部署须先有这一节，UI 再覆盖三项。DbMigrator 的独立配置仍须提供回源所需的凭据与地址。宿主级设置优先于部署配置；多宿主共用一组凭据时引用 settings.md 的指引。

## 3. 计划

1. 本规格送 Codex 审方案。第一轮「不通过」，七条全部采纳，已写进 §1、§2；复审通过，两处细节（验证场景、地址值域）已补。
2. 三部分并行实施：列表与页签、导航错误、服务连接设置。每部分在受影响场景生成验证，测试随改动补。生成验证与真实联调统一用当前源码打包的同一套候选包（`.tmp/local-feed`，含运行期配置与 step-up），经现有候选包注入机制消费。受影响场景至少包含 resource、resource-api-webhooks、identity-workspace 或 standalone-workspace，以及同时开启工作区、Webhook 与分布式事件的 identity-workspace（identity-all-features 这两个开关是关的）。Hash 路由轮在本地身份产物显式开启 `useHash`。
3. 统一同步场景并跑受影响测试，送 Codex 审代码，开 PR。
4. 端到端闭环：本机暂停 CRM 演示栈，起认证中心与资源服务，用有头浏览器验证验收 1–7；测完恢复演示栈。
5. CI 全绿后合并，回执给反馈来源。

## 4. 验证

- 生成场景：`identity-workspace`（工作区 + Webhook + 分布式事件）、`resource`、`resource-workspace`、`resource-api-webhooks`、`identity`、`standalone` 均生成并构建；受影响 spec 与 lint 通过（identity-workspace 79 个文件 853 条、resource 前端全量 115 个文件）；resource 后端集成 272/272（含 `ResourceServiceConnectionTests`、`ResourceStepUpTests`）；读取成本闸门通过。
- 本机有头浏览器闭环（临时停本机演示栈，`identity-workspace` 作认证中心 + `resource`）：
  - 列表：角色行键盘打开「…」焦点直达唯一可见的破坏性项；用户、租户菜单的分隔线与 destructive 项；390 宽度下用户菜单非破坏性项在上、破坏性项在分隔线后。
  - 页签：分布式事件四个页签在 1440 与 390 宽度都等宽铺满。
  - 导航：拦截懒加载分块后整页重载一次、地址保留，仍缺分块时显示「应用加载失败」卡片且不再循环；闭环中发现卡片「重试」在同一文档内无法恢复（浏览器缓存失败的动态导入），已改为分块失败时整页重载并补 spec。
  - 服务连接：分组可见、密钥只写；带查询串的地址保存被拒（400）；改 ClientId 后下一次写入的因子查询失败 → 403 step-up → 小窗进登记页（文案不提组织要求）→ 启用验证器 → 回到授权 → 原写入自动重发 204；恢复默认值后清理。
  - 闭环中另发现非本地化形态的设置分组标题显示原始键名（`ServiceConnections`、`Retention`），已在系统设置页按英文标题表修正并补 spec。
- 合入前与 develop 上的 PR #352（另一条下游 UI 反馈，用户已确认效果图）合并：页签沿用其默认样式、满宽等分，另给分布式事件触发器加窄屏折行（320 宽不再溢出）；列表规范在其基础上补回破坏性动作与整行点击两条；服务连接密钥改用其新增的 `WithSecretSuffix` 显示尾 4 位（原评估因组件不支持而放弃，现已支持）。
- rebase 到 #355 后补一轮有头复验（`identity-workspace` + `resource`，同样临时停本机演示栈）：分布式事件页签中英文在 1440/390/320 宽均铺满、不溢出；英文 320 宽时 “Rejections” 曾在词中断开，触发器窄屏内边距改 `px-1`、标签加 `hyphens-auto` 后整词显示，多词标签在空格处折行；服务连接密钥保存后显示 `••••••••7a3f`，清除后回到「未设置」；只读角色的 Webhook 行在 390 宽收进「…」，悬停提示「操作」，菜单仅「查看投递」。
- 开放应用有头补验（`identity-workspace`，临时停本机演示栈）：1440 宽「编辑」平铺，「…」只含「重置密钥」「删除」两个 destructive 项、前无项不画线，键盘打开焦点落在「重置密钥」；390 宽「…」为「编辑」、分隔线、两个 destructive 项，三项分别打开编辑窗与两个确认框（均取消）；点行内其他单元格不开编辑。
- macOS 本机注意：新生成的可执行文件第一次用开发签名证书签令牌时，钥匙串授权对话框会让令牌请求一直等待；本机联调用 `dotnet <dll>` 启动 API 可避免。CI 在 Linux，不受影响。
