# 路由隔离与服务连接兼容

状态：已完成 · 风险档：中 · 关联：本分支 PR

来源：下游业务项目 2026-12-16 反馈（路由与网络隔离、`/internal/v1` 修订、`/healthz` 再修订、实施补充三条、服务连接默认地址与「只换镜像」兼容）。用户裁决：
- 内部接口与健康检查挪出 `/api`；
- 第三方回调沿用 `/api/v1/webhooks/{provider}`，模板出站 Webhook 管理接口改名；
- `external-auth` 并入 `/api/v1/auth/external`；
- 不做路径大小写守卫：作为通用框架与模板，要保留业务项目的个性化空间；
- 健康检查不加输出缓存与请求超时：边缘已拒绝，只有集群内探针访问，收益小于就绪翻转滞后的代价。

## 1. 需求

### 1.1 验收

- Given 机器端点，Then 路由都在 `/internal/v1/` 下，并且该前缀下只有机器端点；`/api/` 下没有机器端点。路由约定测试检查。
- Given 匿名的非 GET 端点，Then 只出现在 `/api/v1/public/`、`/api/v1/webhooks/`、`/api/v1/auth/`、`/connect/` 下。路由约定测试检查。
- Given 健康检查，Then 只有 `/healthz/live`、`/healthz/ready`；遥测过滤、探针、compose、脚本同步修改。
- Given 请求 `/internal/x`、`/healthz/x` 等未匹配的服务端路径，Then 返回 404 问题详情，不落到前端外壳。服务端前缀（`api`、`internal`、`healthz`、`hubs`、`connect`、`.well-known`）在一处定义，前端回退、状态码页等按前缀判断的地方都引用它。
- Given 出站 Webhook 管理接口，Then 路由为 `/api/v1/outbound-webhooks/*`，前端、Mock 同步修改。
- Given 外部登录，Then 路由为 `/api/v1/auth/external/*`，回调地址 `/api/v1/auth/external/{provider}/signin`，前端、Mock 同步修改。
- Given 框架客户端，Then `SharedSettingsClientOptions.Path` 默认 `internal/v1/shared-settings`，`RemoteTenantConnectionClientOptions.DefaultRoutePrefix` 为 `/internal/v1/tenant-connections`。
- Given Production 环境，只给 `.env.example` 的必填部署键、不填任何设置，Then 宿主能启动并通过全部启动校验。
- 文档：
  - 入口按白名单转发（`/api`、`/hubs`、认证端点、前端）；同进程托管前端的宿主对 `/internal/*`、`/healthz/*` 加拒绝规则，示例用 ALB 和 Gateway API，并注明 Gateway API 不带后端的规则返回 500；
  - `/internal/v1` 端点由提供方客户端包覆盖；
  - 对等服务地址在基础配置里写集群服务名（不带端口），`localhost` 只写在 Development；
  - 新版本须能在旧配置上启动：只在设置里提供的值不做启动期校验，新增的必填部署键给代码默认值或在发布说明写明；
  - 部署清单只放指向 Identity 的启动引导地址。

同轮并入另一条反馈：用户表行内按钮的 `hlmTooltip` 与 `aria-describedby` 同挂一元素，Brain Tooltip 收起时删掉该属性，禁用原因丢失；改为把原因并进按钮的可访问名称（同 status-badge），规范补一句。全模板只此两处。

同轮并入：远端租户连接存储的客户端名由裸 `Identity` 改为 `IdentityTenantConnections`，共用配置节 `Leistd:ServiceClients:Identity`，避免与 Identity 自家客户端包的默认服务名冲突；`service-client.md` 写明「服务+用途」命名规则。

不做：路径大小写守卫；健康检查输出缓存与超时；客户端包覆盖率的自动检查。

## 2. 方案

- 框架：改两个默认值及其 XML 注释、随包文档与测试；`webhooks.md` 的示例路径改为 `/api/v1/outbound-webhooks`。
- 模板 Api：新增 `ServerPaths`（服务端前缀常量与判断方法）；`MapMyProjectSpaFallback` 对全部服务端前缀返回 404；`UseStatusCodePages` 作用于 `/api` 与 `/internal`。
- 破坏性：
  - 内部接口、健康检查、出站 Webhook 管理、外部登录四处路径变更；
  - 外部登录回调地址变更，需要在 OAuth 提供方更新登记的回调；
  - 探针与入口规则同步修改；
  - 框架两个客户端默认路径变更，服务端与客户端须同轮升级。

  以上写在提交的 `BREAKING CHANGE` 脚注。

## 3. 计划

1. 框架默认值、文档与测试。
2. 模板代码、测试、前端、Mock、部署资产、脚本中的路径改名；服务端前缀常量；匿名写接口路由约定。
3. Production 最小配置的启动测试。
4. 文档：部署、配置、服务调用、API 规范。
5. 验证：框架相关测试；模板 identity-all-features、resource、standalone 三个场景构建与单元、集成测试；check-all；read-cost。

## 4. 结果

- 框架 settings 238、多租户 502、webhooks 177 个测试通过。
- 模板三场景（standalone、resource、identity-all-features）`-warnaserror` 零警告，单元与集成测试全部通过；用户表 spec 39 例通过，lint 通过；check-all 与读取成本闸门通过。
- 匿名写白名单之外只有框架的 `POST /api/v1/tenants/by-email-domain`：只读查询，用 POST 让输入不进 URL，登记为带理由的例外。
- 子 agent 新增类型：`ServerPaths`（Api/Hosting，服务端前缀常量）、`SpaServerPathFallbackTests`（仅 SpaFrontend），已核对命名。
- 客户端改名后 resource、resource-workspace 构建零警告，单元 207/212、集成 284/326 通过。
