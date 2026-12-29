# 路由暴露口径与 step-up 新标签页

状态：已实施

来源：下游两条反馈（2026-12-05）。
- 路由暴露口径：部署文档写明哪些路径对外，并加路由前缀架构测试。
- step-up 改为在新标签页验证，不再弹小窗。

用户确认机器接口统一迁到 `/api/v1/internal/` 下，接受框架的破坏性变更；同时确认调整版本规则：破坏性变更只递增次版本，主版本只由维护者显式抬（本次发布为 2.x 次版本，不升 3.0）。

## 1. 需求与验收

1. **机器接口统一在 `/api/v1/internal/` 下**
   - Given 端点要求机器 scope 策略，Then 路由必须以 `/api/v1/internal/` 开头。
   - Given 路由在 `/api/v1/internal/` 下，Then 端点必须要求机器策略。
   - 路由约定测试双向检查，并带夹具用例证明判据能报出违规。
2. **模板的机器端点迁移**
   - 工作区租户查询迁到 `/api/v1/internal/workspace-tenants/*`。
   - 租户连接的 `runtime`、`databases`、`migration` 迁到 `/api/v1/internal/tenant-connections/*`。
   - 资源服务回源与跨服务 e2e 随之改用新路径。
3. **部署文档新增「对外暴露」**
   - 对外只转发前端、`/api`、`/hubs`；Identity 另加 `/connect`、`/.well-known`。
   - 边缘拦截 `/api/v1/internal/` 与 `/api/health/`。
   - 附 ingress-nginx 示例（正则路径，不区分大小写）；Gateway API 的正则支持与优先级由实现决定，不给通用示例，按所用控制器确认或在前置代理拦截。
4. **服务调用规范写明划分规则**
   - 只允许机器主体调用的端点放在 internal 下。
   - 员工、用户及代表用户的交换令牌调用的端点放在 `/api/v1/` 下。
   - 同一端点不同时服务这两类主体。
5. **step-up 改为新标签页**
   - When 点「验证」，Then 以命名标签页 `step-up` 打开登录入口：不带 `popup` 窗口特性，也不加 noopener。
   - When 验证完成，Then 回调页通知发起页并关闭自己，原请求自动重发。
   - When 浏览器拦截新标签页，Then 仍整页跳转。
   - 文案「新窗口」改为「新标签页」。
   - 资源服务登录入口去掉 `popup` 参数，不再向认证中心传 OIDC `display=popup`（模板 Identity 没有紧凑布局）。

## 2. 设计

### 2.1 框架

- `MapTenantConnections` 只映射管理端点。
- 新增 `MapTenantConnectionMachineReads`，用于映射三个机器读端点。
  - 选项类为 `TenantConnectionMachineReadEndpointOptions`，含 `RuntimeReadPolicy` 与 `MigrationReadPolicy`。
  - 策略为空的端点不映射。
- `TenantConnectionEndpointOptions` 删除这两个策略属性。
- `RemoteTenantConnectionClientOptions.DefaultRoutePrefix` 改为 `/api/v1/internal/tenant-connections`。
- 属于破坏性变更。宿主要把机器读端点挂到内部前缀下，远程客户端的默认前缀已同步修改；Identity 与 Resource 需要同时升级。

### 2.3 Codex 代码审查后的补充

- 系统目录拆成两个端点：`GET /api/v1/systems` 只给本人会话；资源服务回源改走 `GET /api/v1/internal/systems`（`ApiPolicies.IdentityMachine`），删掉同时放行两类主体的 `SystemDirectoryPolicies.Read`。
- 机器策略改用 `MachineScopeRequirement`（要求与判定合一，同 ASP.NET Core `AssertionRequirement`）。路由约定测试逐端点、逐方法判定「有机器要求 ⇔ 在 `/api/v1/internal/` 下」，任何经 `AddMachineScopePolicy` 登记的策略都能识别；Identity 与 Resource 两种形态都运行。
- 部署示例改为不区分大小写的拦截（ingress-nginx 正则路径），因为应用路由不区分大小写；Gateway API 的正则优先级由实现决定，第二轮审查后去掉通用示例，改为按控制器确认或前置代理拦截。
- 框架 XML 注释与组件文档同步到 `MapTenantConnectionMachineReads`。

### 2.4 版本规则

- `scripts/release-commits.ps1` 的 `Get-ReleaseBump`：破坏性与 `feat` 都返回 minor，主版本不由提交推算。
- `docs/framework/versioning.md`、`docs/template/versioning.md` 同步说明这是对 SemVer 的有意偏离与代价；`scripts/test-workflow-change-scope.py` 的 1.x 用例改为破坏性提交只升 minor。

### 2.2 模板

- `ComponentEndpoints` 的 `internal/tenant-connections` 组只在 `OpenIddictServer` 形态下映射。
- `WorkspaceTenantController` 的路由，以及它对应的 Refit 接口与 Mock 一起改。
- step-up：
  - `StepUpService` 调用 `open(url, 'step-up')`。
  - `ResourceStepUpChallenge` 去掉 popup 项。
  - `ResourceAuthController.LoginAsync` 去掉 `popup` 参数。

## 3. 计划

1. 框架拆分映射，更新测试与组件文档。
2. 模板迁移路由，补路由约定测试，同步文档与 e2e 脚本。
3. 修改 step-up 前端、后端与文案。
4. 验证（见 §4），送 Codex 审查代码，CI 全绿后合并；合并后按实际 Release 回复下游 beta 版本号。

## 4. 验证

- **审查修订后**：identity-workspace 单测 370/370、集成测试 911/911；resource 定向测试（路由约定、系统目录、服务调用、机器策略）通过；两种形态 Release 构建 0 错误。
- **框架**：多租户测试 458/458 通过；`python scripts/test-workflow-change-scope.py` 全部通过（含 1.x 破坏性提交只升 minor）。
- **`identity-workspace` 生成工作区**：
  - Release 构建开启警告即错误，0 错误。
  - 路由约定、组件端点认证、OIDC 租户流程、会话绑定等定向集成测试 41/41 通过；路由约定 5/5 通过。
- **`resource` 生成工作区**：
  - Release 构建 0 错误。
  - 路由约定、资源会话、step-up、工作区相关集成测试 48/48 通过。
  - step-up 前端 spec 2 个文件共 5 条通过，Prettier 与 ESLint 通过。
- **本机有头闭环**（临时停本机演示栈，`identity-workspace` + `resource`，近期窗口调为 20 秒）：
  - 管理员登记验证器后，在资源服务修改用户角色，弹出「Confirm it is you」，文案为新标签页。
  - 点「Verify」打开的是同一窗口里的新标签页：与原页尺寸相同，工具栏可见，`opener` 存在。
  - 输入验证码后标签页自动关闭，原页的角色修改自动重发成功。
  - 测完关闭浏览器，恢复演示栈。
