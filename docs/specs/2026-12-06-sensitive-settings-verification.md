# 只有敏感设置的写入要求近期验证

状态：已完成 · 风险档：中 · 关联：2026-12-05-resource-step-up.md、2026-12-05-recent-verification.md

## 1. 需求

来源：下游适配回执（2026-12-06）。资源服务形态给设置写入端点整体挂了 `[RequireStepUp]`，有第二因子的管理员改任何一项日常设置（显示、上限、联系人）超过有效期都要先验证；设置页本来就是连着改多项，频繁弹框。业界做法（GitHub sudo 模式、Okta step-up）只对敏感操作要求再验证。下游已改为只对敏感项要求。

决定（用户 2026-12-06）：在模板实现、补充规范，不改框架。哪些设置敏感是项目的安全策略；若在设置组件的定义上加敏感度标记并由设置端点发验证挑战，通用组件就要承担二次验证的回应格式，超出它的职责。

要求：

- 敏感设置在模板 `SensitiveSettings` 一处声明：机密设置（`IsEncrypted`）一律算；另按分组列出登录与会话安全策略（含敏感操作二次验证本身）、发信、第三方登录、服务连接，按设置名列出遥测导出地址。显示、运维开关、数据保留不算。
- 判定放在设置写入端点（敏感设置唯一的写入入口）的过滤器 `SensitiveSettingVerification`，按请求的设置名判定，写入与清除一样；没有该分组管理权时放给端点按原规则拒绝。原来只保护「敏感操作二次验证」两项的值校验器删除：清除后没有回落值（机密设置）时设置组件不调用值校验器，会漏掉清除。
- 本地身份形态：过滤器走近期验证守卫，始终要求（不受开关影响）。
- 资源服务形态：去掉写入端点整体的 `[RequireStepUp]`，过滤器评估同一个 `StepUpRequirement`（无因子豁免、受开关控制），不满足时交给宿主的授权结果处置，回应与授权阶段一致。写入端点显式叠加「当前用户」策略：原先 `[RequireStepUp]` 作为无名授权元数据顺带合并了默认策略，去掉后本服务停用的成员只剩普通 403。

验收：

- Given 资源服务形态、有第二因子未近期验证的管理员，When 写服务连接 ClientId，Then 403 `Security:StepUpRequired`；When 写请求日志开关，Then 204（`ResourceStepUpTests`）。
- Given Bearer 调用方，When 写服务连接，Then RFC 9470 的 401，多因素令牌放行（现有用例保持）。
- Given 没有服务连接分组权限，When 写 ClientId，Then 403 且不带二次验证码（新用例）。
- Given 本地身份形态、有效期外，When 写登录安全策略（记住设备天数），Then `Auth:ReauthenticationRequired`；When 写时区，Then 成功（`RecentVerificationTests`）。
- Given 本地身份形态、已保存 SMTP 口令、有效期外，When 清除它，Then `Auth:ReauthenticationRequired` 且原值仍在（`RecentVerificationTests`；值校验器方案下失败）。
- Given 资源服务形态、本服务停用的成员，When 写设置，Then 403 `User:LocalAccessDisabled`（`ResourceMemberAccessTests`）。

## 4. 结果

- 交付：`SensitiveSettings`（声明）、`SensitiveSettingVerification`（两种形态共用的写入端点过滤器）、`IAuthAppService.EnsureRecentVerificationAsync`；删除 `RecentVerificationSettingChangeValidator`；资源服务形态写入端点显式叠加「当前用户」策略。常驻文档同步 `template/docs/standards/auth.md`、`settings.md`（含清除只在有回落值时经值校验器的既有表述）。
- 审查：Codex 首轮指出清除机密值绕过值校验器（P1）、去掉 `[RequireStepUp]` 后停用成员丢失错误码（P2），两项按上文修正，复审通过。
- 验证：`resource-capabilities-03` 后端单测 204、集成 221 通过；`identity-all-features` 后端单测 411 通过，集成 886 项中 885 通过，唯一失败的换人登录审计用例依赖本地包源尚未包含的框架修复（已在 develop 的框架里，CI 用当前框架）。反例：回到整体 `[RequireStepUp]` 时资源服务两条新用例失败；去掉「当前用户」元数据时成员停用断言失败；去掉过滤器时本地形态三条用例失败。读取成本闸门与文档引用检查通过。
- 只改模板，不出框架 beta；随下次模板发布生效。下游已自行落地同口径，可按需对齐到 `SensitiveSettings` 声明方式。
