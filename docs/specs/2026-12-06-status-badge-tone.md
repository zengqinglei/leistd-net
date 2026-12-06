# 状态徽章收敛为三档

- 状态：已完成
- 风险档：中（规范改写 + 约 20 个模板文件，跨 6 个参数条件块）
- 来源：下游运行监控反馈第 5 条（`2026-12-06-ops-monitoring-feedback.md`），用户 2026-12-06 确认同步、单独 PR，并经对比页裁决取舍

## 1. 需求

状态徽章的颜色只提示需要处理的事。规范 `frontend-ui.md` §2.3 允许 `success` 表示「启用、已验证、成功」，各页的状态 → 变体映射分散（4 张表、9 个模板里的行内三元），同一语义在不同页颜色不一致（如「当前设备」一处绿一处灰）。

三档口径（与下游一致）：

| 档 | 渲染 | 含义 |
| --- | --- | --- |
| `neutral` | `secondary` | 正常、进行中、完成、启用、已验证 |
| `muted` | `outline` | 未启用、停用、已丢弃、未知等中性终态 |
| `warning` | `warning` | 需要人处理：待审核、待配置、即将到期、可手动重试的失败、系统重试中 |
| `destructive` | `destructive` | 终局异常：确定失败、被拒、锁定、连接不健康 |

用户对待定项的裁决：重试中保持 `warning`；死信、入站处理失败、Webhook 投递失败（页面可重新投递/发送）改 `warning`；传输「不健康」改 `destructive`（「降级」仍 `warning`）；开放应用服务 API 启用/停用纳入（补状态圆点，停用 `muted`）。

盘点范围：29 处已有组件或带圆点的状态徽章，加 4 组 5 处语义是状态但没圆点的（同样纳入验收扫描）：服务 API 列表启停、服务客户端编辑弹窗里 scope 与交换目标的「已停用」（`muted`）、服务客户端列表「已启用（目标数）」（`neutral`）、Webhook 统计卡「需关注」（`warning`）。

### 1.1 验收

- Given 任一状态徽章，When 渲染，Then 不出现 `success` 变体；颜色与上表一致，逐项见对比页清单（29 处）。
- Given 页面代码，When 搜索状态徽章，Then 只经 `app-status-badge` 的 `tone` 输入给档位，不再直接写 `variant`，也不再有 `hlmBadge appStatusDot` 行内状态徽章。
- Given 领域状态，When 求档位，Then 多值状态来自该领域一张「状态 → tone」表，二值状态在模板里直接传 `tone`；旧映射（`STATE_VARIANTS`、`stateVariant`、`healthVariant`、`DELIVERY_STATUS_VARIANTS`、`SUBSCRIPTION_STATE_VARIANTS` 及局部 `*BadgeVariant` 类型）删除。
- 分类、计数、趋势、属性徽章（如 PKCE）不变；`hlmBadge` 的 `success` 变体保留。

## 2. 方案

- `app-status-badge`：`variant` 输入换成 `tone = input<StatusTone>('neutral')`，`StatusTone = 'neutral' | 'muted' | 'warning' | 'destructive'`，组件内一张常量表换算成徽章变体；导出 `StatusTone` 类型。`reason` 行为不变。
- 领域表：分布式事件、Webhook 各在既有 `*-display.ts` 里把变体表改成 `Record<状态, StatusTone>`。分布式事件保留 `displayState`（有尝试的 `pending` 显示为重试中）和按视图判断 `pending` 的逻辑（发件箱/收件箱 `neutral`，拒收 `warning`），其他显示状态查表，未识别状态兜底 `muted`；传输健康在同一文件按 `DistributedEventTransportStatus` 另一张表。租户/用户、账户、仪表盘的二值状态在模板里直接写 `tone`（`tone="neutral"` / `[tone]="x ? 'neutral' : 'muted'"`），不为两值建表。
- 行内 `<span hlmBadge appStatusDot ...>` 状态徽章全部改用 `<app-status-badge>`；之后若 `appStatusDot` 只剩组件内部使用则保持原样（不改指令）。
- 规范 §2.3 第一段改写为页面调用契约：状态统一用 `app-status-badge`，圆点由组件提供，四个 `tone` 的语义与变体，例子覆盖进行中、重试中与可人工恢复的失败；写明「颜色只用于提示需要处理的情况，状态徽章不用 success」，`success` 只留给属性与趋势；分类、计数与第二段 `reason` 约定保留。`frontend-spartan.md` 徽章条目与 `StatusDot` JSDoc 同步。
- spec：组件 spec 覆盖四档到变体的换算，桌面与触屏宿主改用 `tone`；页面 spec 按新档位改断言（含死信 `destructive`→`warning`、拒收已丢弃 `secondary`→`outline`）；Webhook 投递详情在原位置核对组件宿主并保留 `data-testid`；用户表「邮箱未验证」保留窄容器隐藏规则（注意组件宿主自带 `inline-flex`）。

## 3. 计划

1. 组件与规范。
2. 分布式事件、Webhook 领域表与模板。
3. 其余页面二值状态、服务 API 补圆点。
4. 三个工作区（`identity-all-features`、`identity`、`identity-workspace`）lint / tsc / prettier / 相关 spec；`git grep` 自查 `variant="success"`、绑定形式 `[variant]` 与 `appStatusDot` 只剩组件与非状态用法，及 5 处无圆点入口；full 档形态循环；有头对比截图。

## 4. 结果

- `app-status-badge` 改为 `tone` 输入；分布式事件（`STATE_TONES`、`stateTone`、`TRANSPORT_STATUS_TONES`）与 Webhook（`DELIVERY_STATUS_TONES`、`SUBSCRIPTION_STATE_TONES`）各一张表，旧变体映射与类型删除；29 处状态徽章与 5 处无圆点状态徽章改用组件，档位与 §1 一致。
- 用户表「邮箱未验证」窄容器隐藏改用 `@max-2xl:hidden`（组件宿主自带 `inline-flex`，与无前缀 `hidden` 冲突）。
- 规范：`frontend-ui.md` §2.3 改为三档调用契约并保留 `hlmBadge` 不用 `ghost`、`link` 的变体范围；为不超读取成本上限，同篇几处与相邻条目重复的措辞压缩（不改语义）。`frontend-spartan.md` 徽章条目、`StatusDot` 注释同步。
- 验证：`identity-all-features`、`identity`、`identity-workspace` prettier / lint / 类型检查 / status-badge 与 features spec 通过（69 / 65 / 82 个文件）；静态闸门 52 道通过；有头（Mock）Webhook 订阅「启用」灰、「需要关注」琥珀，投递日志「成功」灰、「重试中」「失败」琥珀，用户「启用」灰。
