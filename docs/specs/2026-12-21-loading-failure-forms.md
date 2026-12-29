# 加载与失败形态统一（下游反馈评估）

状态：已完成（Codex 三轮审查通过） · 风险档：中

来源：下游 2026-12-21 反馈 1–5（四仓已按项目偏离落地）。

## 1. 现状与评估

| 项 | 模板现状（develop） | 评估 |
|---|---|---|
| 1a 切换器 busy、侧栏 disabled | 已无（租户选择器、系统切换器均不转圈、不置灰） | 无需改动 |
| 1b 路由 `withViewTransitions` | `app.config.ts` 开启，整页交叉淡化 | 采纳去掉：新旧页叠影与骨架重叠；主题切换 `startViewTransition` 保留 |
| 2 顶部细条 | `bg-primary/20` 底轨 + 2px 滑块，300ms 延迟，无出入淡化 | 采纳：去底轨，出现/消失 opacity 过渡，保留 300ms |
| 3 读取失败清空 | 七个列表已于 12-14 统一清空+原位重试；规范 §1 对非列表仍写「失败保留内容并提示」 | 采纳（用户裁决）：推广到所有读取；设置表单保留快照，筛选项工具栏原位提示，写操作仍 toast |
| 4 计数取法 | `frontend-lists.md` 写「Tab 计数与列表分开取」 | 采纳放宽：总数随列表同一响应；仅 Tab 异常计数/实时推送计数单独取，写清适用条件 |
| 5 首屏数据走 resolver | 模板页面内取数+骨架；resolver 只用于词条 | 不采纳，并回执建议下游撤回（见 §2） |

## 2. 第 5 项终局判断

- 导航只等代码与准入（分块、守卫、词条），不等业务数据：点击后立即切页给反馈，数据区出骨架，失败在原位重试。阻塞式取数在激活路由前必须等结果，慢接口时停在旧页或遮罩上；失败虽可在 resolver 内处理，但激活前无法按区域显示骨架与重试（激活后仍可按返回的错误状态局部重试），与第 3 项「无数据显示骨架、原位失败重试」相矛盾。
- 业界趋势是「导航时尽早发请求，但不阻塞渲染」：Angular 22.2 的路由 `resources`（`withRouterResources`，开发者预览）支持非阻塞资源；React Router/Next 用流式加 Suspense 骨架。预览期 API 模板不采用，稳定后再评估用它把取数提前到导航阶段。
- `withEnabledBlockingInitialNavigation` 只解决首屏外壳闪现（#412），不是让数据阻塞的理由。

## 3. 计划与实施

- 1b：`app.config.ts` 去掉 `withViewTransitions`。
- 2：`navigation-progress.html` 去底轨（`bg-transparent`），外包普通 `div` 承担 `transition-opacity` + `starting:opacity-0` 出现、`animate.leave="opacity-0"` 消失（Spartan 组件初始化首帧会写 `transition: none`），减少动效时不过渡；延迟不变。
- 3：规范 `frontend-ui.md` §1 改写；非列表读取逐个对齐：平台仪表盘统计、Webhook 统计与投递详情、分布式事件状态快照（计数「—」）与详情抽屉、租户员工抽屉、租户连接段、服务 API/客户端面板、账户页五个数据面板。两步验证与通行密钥的一次性恢复码移出状态区，避免随状态清空。
  - 不改：七个列表源（12-14 已统一）；编辑与授权弹窗（已原位重试）；通知（历史与实时推送合并，清空会丢实时条目，保留原位提示+重试）；筛选项、设置页（例外）；登录等流程；写操作 toast。
- 4：`frontend-lists.md` §3 改写计数取法。
- 词条：`webhooks.stats.refreshFailed` → `loadFailed`，删 `platform.dashboard.refreshFailed`，增 `distributedEvents.statusLoadFailed`。
- 读取成本 `fullstack-crud` 在同篇压缩措辞抵消。
