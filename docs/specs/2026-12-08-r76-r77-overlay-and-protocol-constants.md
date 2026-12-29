# 信息弹层与一级开关恢复默认；协议常量不做部署配置键（R76/R77 反馈）

档位：中（模板前端 + 框架破坏性公共 API）。

## 1 需求与验收

R76（模板前端）：
- 窄视口（320/360px）下信息弹层与长回落值 Tooltip 留 8px 视口边距并在越界时推入；brain 无输入可调，在 helm 层绕过（上游 spartan-ng/spartan#1959）。
- 信息弹层 Escape：模板内四种序列均不能复现，只加回归用例，待下游给复现步骤。
- 外观：模板 `Display.Theme` 默认空即沿用设备（规范成立）；本人恢复默认时切到跟随系统（修复恢复后停在旧值）。
- 一级开关有覆盖时也给恢复默认，走关闭一级开关同一确认；外部登录卡片同。

R77（框架，破坏性）：
- `AddStepUp()` 不绑定配置节，删 `configSectionPath` 与 `StepUpOptions.SectionName`；`Acr` 只经代码覆盖（对接非 Leistd 认证中心时），按租户取值走 `IStepUpPolicyProvider`。
- 租户提示头与查询参数改为常量 `MultiTenancyOptions.TenantHeader`、`TenantQueryParameter`，删除 `HeaderName`、`QueryStringParameterName`、`DefaultHeaderName`。
- 开发规范补一条：协议常量与代码契约不做部署配置键。
- 排查其余 28 个绑定配置的 Options：关联 ID 头名、消息拓扑名、Scope/Audience 等属部署互通参数，保持不变。

## 2 计划

实施、定向验证（框架 Security/MultiTenancy 测试、两场景前后端定向测试、full GenerateOnly、check-all），送 Codex 审查，PR 合入发 beta，包全部上 nuget.org 后通知下游（附 BREAKING 迁移说明）。
