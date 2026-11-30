# 状态原因徽章：触屏可查看、补齐 Webhook 表格、状态列不折行

状态：已完成 · 风险档：中 · 关联：[PR #338](https://github.com/zengqinglei/leistd-net/pull/338)

## 1. 需求

### 问题与背景

#337 已新增共享组件 `app-status-badge`（`template/frontend/src/app/shared/components/status-badge/`）：有记录原因的非正常状态传 `reason`，整枚徽章成为可聚焦按钮，尾部 i 图标，悬停或聚焦显示 Tooltip，读屏经 `aria-describedby` 读到同一段文字；规则写在 `template/docs/standards/frontend-ui.md` §2.3（"不另设原因列；详情完整原因放正文顶部 `hlmAlert`"）。已接入：分布式事件表（`distributed-event-table`，发件箱、收件箱、拒收共用）、操作记录表、用户表（锁定原因）。分布式事件的单独"错误"列已移除（用户 2026-11-30 确认保持）。

仍有三处缺口：

1. **触屏看不到原因**：Spartan Tooltip 只在鼠标/笔悬停与 `:focus-visible` 时打开，手指点按不会弹出；组件注释也写明"Tooltip 不响应触摸"。
2. **Webhook 两张表未接入**：投递记录失败只显示"最后状态码"（无响应时"无响应"），原因只在抽屉；订阅已停用的原因只在展开行。
3. **状态可能被截断或折行**：组件内标签 `truncate`，窄列下状态文字会被截断；用户要求状态列不折行、完整显示。

另外，分布式事件现按徽章颜色决定是否带原因（`distributed-event-table.ts` 约 199–204 行），"重试中"也会带，与"进行中不带原因"的约定不一致。

### 目标与非目标

- 目标：触屏点按可查看原因；两张 Webhook 表接入；状态单元格一行完整显示；分布式事件按状态语义决定是否带原因。
- 非目标：不恢复原因列；不改后端（投递 `lastError`/`lastStatusCode`、订阅 `disabledReason` 已随行返回）；不改详情抽屉。

### 功能要求与验收

| # | Given | When | Then | 覆盖 |
| --- | --- | --- | --- | --- |
| B1 | 有原因的徽章，鼠标或键盘 | 悬停 / Tab 聚焦 | 显示 Tooltip（现有行为不变） | 组件 spec |
| B2 | 同上，粗指针（触屏） | 点按徽章；再点或点别处 | 原因浮层锚定在徽章旁弹出；再点或点别处关闭；所在行不触发打开详情 | 组件 spec（粗指针）+ 各表 spec |
| B3 | 无原因 | — | 普通徽章，不可聚焦、无图标（现有行为不变） | 组件 spec |
| B4 | 任一宽度（含 390px 与伪语言） | — | 状态单元格文字完整、只占一行，不截断不折行 | 组件 spec + 各表 spec |
| E1 | 分布式事件：死信、失败、拒收（待处理、待重新解码） | — | 带原因 | 表格 spec |
| E2 | 分布式事件：重试中、待发送/待处理、已发送/已处理、已重新解码 | — | 不带原因 | 表格 spec |
| W1 | Webhook 投递失败 | — | 失败徽章带原因：有 `lastError` 用其摘要，否则按 `lastStatusCode` 说明；"最后状态码"列保留 | 表格 spec |
| W2 | Webhook 订阅已停用且有 `disabledReason` | — | 已停用徽章带原因，复用展开行现有的本地化文案与时间格式 | 表格 spec |
| D1 | 规范 | — | `frontend-ui.md` §2.3 补"触屏点按查看、进行中不带原因、状态不截断不折行"，读取成本不超上限（同篇压缩抵消） | 闸门 |

### 方案

- 扩展现有 `StatusBadge`（保留命名、输入与状态圆点）：粗指针下用 Spartan 官方 Popover 组合（参照仓库内 `readonly-list-popover` 的 `hlmPopoverTrigger` + portal 写法）显示同一段原因；细指针保持 Tooltip。点按在徽章内消化，不冒泡到行（先核对各表的行点击入口：分布式事件行已忽略来自按钮的点击，Webhook 两表按其入口决定）。标签去掉 `truncate`，徽章 `whitespace-nowrap`；必要时给状态列留足最小宽度。
- 分布式事件改为按状态语义传 `reason`（E1/E2），不再按颜色。
- Webhook 投递、订阅两张表改用 `app-status-badge`。
- 规范只改 `frontend-ui.md` §2.3（规则唯一来源），不在 `frontend-lists.md` 重复。
- 用户表锁定原因随组件改动自动获得触屏查看，不另改。
- 验证：组件 spec（细/粗指针、点别处关闭、不冒泡、不截断）、分布式事件与两张 Webhook 表 spec、前端 lint、受影响场景定向生成；有头浏览器桌面与移动仿真各实拍一张。全量交 PR CI。

## 4. 结果

- 共享状态徽章已支持桌面悬停或聚焦与触屏点按，状态标签完整显示在同一行。触屏浮层锚定到徽章，再次点按或点外部关闭，点按徽章不打开行详情。
- Webhook 两张表已显示失败或停用原因，投递表保留最近状态码列。分布式事件按状态语义呈现原因，并保留 #337 的列布局。
- 通过定向场景生成、两种本地化形态的前端 lint 与 Chromium 检查、桌面和移动 Mock 验证及读取成本闸门。全仓验证见 [PR #338 的检查](https://github.com/zengqinglei/leistd-net/pull/338/checks)。
- 长期规则收在 `template/docs/standards/frontend-ui.md` §2.3。
