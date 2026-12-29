# 匿名端点收口到公开前缀

状态：已完成 · 风险档：中 · 关联：本分支 PR

来源：下游业务项目 2026-12-16 反馈「public 端点的租户解析与 CSRF 由端点元数据声明」。用户裁决：
- 租户按来源或品牌解析、`RequireSameOrigin` 元数据属项目自身需求，模板与框架不加；跨站写保护已由浏览器来源防护按端点 CORS 元数据处理，回执说明写法；
- 匿名端点（读写都算）只放在 `/api/v1/public/`、`/api/v1/webhooks/`、`/api/v1/auth/`、`/connect/` 下：服务信息挪到公开前缀，框架租户发现端点从租户管理中拆出单独映射。

同轮并入 #400、#402 的合并后补审（Codex）意见：锁前缀不被旧配置覆盖、锁选项随包示例去掉环境名、standalone 也检查内部前缀、未声明授权的端点按匿名算、探针前缀的未知路径返回问题详情。

## 1. 需求

### 1.1 验收

- Given 宿主映射的任何匿名端点（显式放行，或未声明授权），Then 路由在上述四个前缀或协议/基础设施白名单（`/.well-known/`、`/healthz/`、开发环境接口文档、SPA 与服务端路径兜底）下。路由约定测试检查，未声明授权的 POST 反例被报出。
- Given 服务信息，Then 匿名端点为 `GET /api/v1/public/service-info`，诊断入口仍为需要登录的 `GET /api/v1/service-info/whoami`；Client 包同步。
- Given 框架多租户 AspNetCore 包，Then `MapTenantManagement` 只映射需要授权的管理端点；新增 `MapTenantDiscovery(configure?)` 映射 `GET by-host` 与 `POST by-email-domain`，开关 `TenantDiscoveryEndpointOptions.MapEmailDomainDiscovery`（原 `TenantManagementEndpointOptions` 上的同名属性移除）。模板挂在 `/api/v1/public/tenants/`，前端、Mock 与拦截器同步；上一轮登记的 `by-email-domain` 例外删除。
- Given 不签发也不接受机器令牌的形态（standalone），Then `/internal/v1/` 下没有任何端点。
- Given 旧部署残留 `Leistd:Lock:Redis:KeyPrefix`，Then 锁前缀仍由 `Redis:KeyPrefix` 派生（编程式配置在绑定后应用）；配置文档注明旧键不再生效。
- Given 同进程托管前端时请求 `/healthz/x`，Then 404 带问题详情响应体（与 `/api/x`、`/internal/x` 一致）。

## 2. 设计

- 端点：框架拆分映射方法，路径与响应不变；模板 `api.MapGroup("public/tenants").MapTenantDiscovery()`。
- 判定：路由约定测试的匿名判据为「带 `IAllowAnonymous`，或没有任何 `IAuthorizeData`」（宿主无兜底授权策略），覆盖所有方法。
- 文档：框架多租户文档、部署 README（匿名前缀清单）、配置文档。

## 3. 计划

1. 框架拆分与测试、随包文档。
2. 模板端点、Client、前端与 Mock、集成测试、约定测试。
3. 补审意见修复。
4. 打包、同步 standalone / resource / identity-all-features 工作区验证，check-all，开 PR。

BREAKING CHANGE：`TenantManagementEndpointOptions.MapEmailDomainDiscovery` 移除，匿名发现需另调 `MapTenantDiscovery()`；模板匿名路由变更（`/api/v1/public/service-info`、`/api/v1/public/tenants/by-host|by-email-domain`）。
