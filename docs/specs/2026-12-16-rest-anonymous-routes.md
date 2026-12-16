# 匿名端点回归资源路径、默认拒绝由兜底授权策略保证、空响应统一 204

状态：已完成 · 风险档：中 · 关联：本分支 PR

来源：用户 2026-12-16 复盘上一轮（`2026-12-16-public-anonymous-routes.md`）的「匿名端点收口到 `/api/v1/public/`」：路径应只表达资源，是否需要登录属于端点元数据，遵循 REST 设计规范。用户确认：

- 撤销 `public` 前缀，服务信息与租户发现回到资源路径；
- 「默认拒绝」由运行时兜底授权策略保证（ASP.NET Core `FallbackPolicy`），不再靠路径白名单测试。

## 1. 需求

### 1.1 验收

- Given 服务信息，Then 匿名端点为 `GET /api/v1/service-info`（Client 包同步），诊断入口仍为需要登录的 `GET /api/v1/service-info/whoami`。
- Given 租户发现，Then 路径为 `GET /api/v1/tenants/by-host`、`POST /api/v1/tenants/by-email-domain`，与租户管理同在 `tenants` 资源下（管理路由带 `{id:guid}` 约束，不冲突）；框架 `MapTenantDiscovery` / `MapTenantManagement` 仍分开映射。前端、Mock、租户拦截器同步。
- Given `/api/v1/auth/`、`/api/v1/webhooks/{provider}/`、`/connect/`，Then 不变：按功能或协议命名，不是登录标记。
- Given 宿主，Then 兜底授权策略取默认策略（要求登录的自然人）：没有任何授权元数据的端点按此策略处理。
- Given 免登录的基础设施端点（SPA 回落、健康探针、开发环境接口文档），Then 显式 `AllowAnonymous`。未匹配路径与路由的 405 / 415 拒绝端点同受兜底策略约束：未登录答 401，登录后答 404 / 405 / 415（下游反馈后修订，见 §2）。
- Given 路由约定测试，Then 去掉匿名前缀白名单相关测试；新增断言兜底策略存在且要求已认证用户；版本前缀与机器/内部前缀的约定测试保留。
- Given 按邮箱域名查租户，Then 仍为 POST：邮箱不进 URL 与访问日志，文档写明这是有意偏离。

- Given 业务控制器动作返回无泛型 `Task`/`ValueTask`/`void` 且成功，Then 答 204、接口文档只登记 204；控制器写法不变。动作自己改过状态码或已开始写响应时不动。前端 Mock 无返回值时同样答 204。`api.md` §2.2、§3 同步。

- Given 起止日期列（如有效期），Then 列类型 `dateRange`（定宽 224px，实测最长写法含法语月份缩写放得下）一行写 `起 ~ 止`，与日期区间筛选同一写法；不拆两行。业界：微软/Material 用 en dash 单列一行，Ant Design 用两侧带空格的 `~`；`Intl.DateTimeFormat.formatRange` 在中文下按 CLDR 写斜杠，与模板中文日期写法不一致，不采用。

同轮审视（用户确认）：创建返回 200+DTO、`POST /{resource}/{id}/{action}`、租户发现 `by-host`/`by-email-domain`（匿名发现、邮箱不进 URL，理由在框架多租户文档）、`/auth/*` 维持现状。

### 1.2 不做

- 不加应用内限流、管理端口、幂等键、If-Match：用户判定通用框架与模板不为特定部署架构加机制。

## 2. 设计

- 兜底策略：`options.FallbackPolicy = options.DefaultPolicy`，与 `[Authorize]` 同一口径（各形态的认证方案与自然人判定一致），不另造策略。
- 现状探查（identity-all-features、resource-api-webhooks、standalone 实际映射的端点）：业务端点都已显式声明授权或匿名；无元数据的只有 SPA 回落与 `ServerPaths` 兜底，补 `AllowAnonymous`。
- 未匹配路径与拒绝端点（下游反馈后修订）：兜底策略作用于没有端点的请求，也作用于路由匹配阶段生成的 405 / 415 拒绝端点（不是 `RouteEndpoint`、不带元数据），匿名请求一律 401。这是 ASP.NET Core 的设计：dotnet/aspnetcore#35922 判为 working as intended，aspnet-api-versioning#1131 维护者确认 404/405/415 对匿名答 401 更安全、不改；官方没有让匿名请求得到 404/405 的推荐做法。最初在授权前加过「无端点答 404、拒绝端点直接执行」的中间件，用户复盘后撤销，回到官方行为：匿名 401，登录后 404 / 405 / 415；`auth.md` 写明测试须带登录态。
- 同进程托管前端时，服务端前缀原由全方法的兜底路由答 404，错方法时匹配到兜底，登录用户的 405 / 415 也被吞成 404。改为 SPA 回落路由用正则约束排除服务端前缀、删去这些兜底路由。路由约定测试加探针端点验证：匿名 401，登录后 405 / 415。测试夹具的替身认证同时替换兜底策略（生产里兜底策略就是默认策略对象）。已知限制：GET / HEAD 打到只有其他方法的服务端路径时，方法策略选中前端回落所在分支，回落再被正则排除，答 404 而非 405（DELETE、PUT、415 正确）。官方 .NET 7 把 `MapFallbackToFile` 限定为 GET / HEAD 时注明只部分解决（破坏性变更 Fallback file endpoints、dotnet/aspnetcore#41060 仍 open），接受此限制，不自造匹配策略；路由约定测试按形态记录现状。生产托管前端用 `MapFallbackToFile` 与官方 SPA 模板一致，开发期才用 Angular 代理。
- 操作列（同轮下游反馈）：`td[data-column-type=actions] > *` 的 `justify-content: flex-end` 作用到直放的按钮上，图标贴按钮右缘。收窄为 `> :not(button, a)`：包裹容器整组靠右，直放按钮由列的 `data-align='end'` 靠右、自身仍居中。不加「按钮必须包 div」的闸门与文档规则：两种写法都正确。
- 204：宿主登记应用模型约定 `NoContentConvention`，给无返回对象的动作加 204 响应元数据与结果过滤器（`EmptyResult` → `NoContentResult`），一处覆盖全部控制器。
- 文档：`template/docs/standards/auth.md` 写明默认拒绝与新端点须显式声明；`api.md` §2.2、§3 改为 204；部署 README 的匿名前缀清单改为按用途描述；框架 XML 与 `multi-tenancy.md` 示例改为 `/api/v1/tenants`。

## 3. 计划

1. 模板：路径回退（后端、Client、前端、Mock、测试），兜底策略与基础设施端点放行，无端点请求的 404，约定测试调整。
2. 框架：XML 示例与随包文档。
3. 文档：auth.md、部署 README。
4. 同步 standalone / resource-api-webhooks / identity-all-features 验证（后端单元+集成、前端 spec、prettier、tsc），check-all，送审，开 PR。

BREAKING CHANGE：模板匿名路由回到资源路径（`/api/v1/service-info`、`/api/v1/tenants/by-host|by-email-domain`）；宿主新增兜底授权策略，未声明授权元数据的端点从匿名变为要求登录；业务控制器无返回对象的成功响应由 200 改为 204。
