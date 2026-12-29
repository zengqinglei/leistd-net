# 首次导航完成后再撤启动遮罩

状态：已完成（Codex 审查通过） · 风险档：中 · 关联：本分支 PR

## 1. 需求

下游反馈三项启动与登录闪烁，对照模板：

| 项 | 模板情况 | 取舍 |
| --- | --- | --- |
| 首屏遮罩撤早，刷新先露外壳与空白 `router-outlet` | 存在：`main.ts` 在 `bootstrapApplication` 完成后撤遮罩，Router 默认 `enabledNonBlocking`，首次导航（分块、守卫、解析器）尚未结束 | 采纳 |
| 待完成登录重试页在正常收尾时闪现 | 模板的重试界面（`two-factor-login`）只在没有提示且加载失败时显示，正常收尾保留原提示并标记收尾中，不进入该分支 | 不适用 |
| 登录后侧栏三变（工作区列表落地后才补取） | 模板启动时随会话取工作区列表（`WorkspaceContextService.loadForStartup`），没有落地后补取 | 不适用 |

- Given 已登录用户刷新任一受保护页，When 启动遮罩撤去，Then 页面内容已渲染，不出现空白外壳。
- Given 资源服务形态的匿名访问，When 守卫整页跳转签发方，Then 跳走前不撤遮罩、不露空白页。
- 启动失败、登录页、回调页等路径行为不变。

### 1.1 依据

Angular `withEnabledBlockingInitialNavigation()`：首次导航完成后才结束应用启动（angular.dev/api/router/withEnabledBlockingInitialNavigation）。首次导航与其他初始化器并行，所以首次导航经过的守卫、解析器须自己等启动落定。

## 2. 方案

- `app.config.ts` 的 `provideAppRouter` 追加 `withEnabledBlockingInitialNavigation()`；不放进单测复用的 `routerFeatures`。`main.ts` 不改。
- 并行前提核对：
  - 受保护路由的 `authGuard`、`workspaceGuard`、`permissionGuard` 各自先等 `StartupService.settled()`（同一数组里的守卫可并行，不靠排列顺序）。
  - 词条解析器 `resolveTranslationScopes` 经 `LanguageService.loadScopes()`，后者先 `await this.initialized`。
  - 启动流（`StartupService.load`）不改地址栏、不导航；`retry()` 只在首次导航结束后由用户触发。
- 资源服务形态 `authGuard` 匿名分支：`startLogin()` 后返回 `NEVER`（原为 `false`），首次导航保持未决直到整页离开。

## 3. 验证

- identity-all-features（本地身份）与 resource-workspace（资源服务）：lint、tsc、前端全量 spec；`auth-guard.spec` 资源分支改为断言导航保持未决。
- 本机真实后端有头验证：刷新受保护页时，遮罩撤去那一刻页面内容已在（改动前后对照）；登录、启动失败卡片路径照常。
- `-Tier full -GenerateOnly`。
