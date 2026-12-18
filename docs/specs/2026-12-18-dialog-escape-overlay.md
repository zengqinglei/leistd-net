# 弹窗内浮层的 Esc 先关最上层；放弃确认补标题

状态：已完成（Codex 审查通过） · 风险档：低 · 关联：本分支 PR

## 1. 需求

下游反馈：业务弹窗或抽屉里展开日期、Select、Combobox、Popover 后，焦点在触发器上按 Esc，浮层不关，而是弹窗直接弹出放弃确认；放弃确认只显示通用标题「确认」。

- Given 业务弹窗里展开了 Popover/Select/日期等浮层，When 按 Esc，Then 只关最上层浮层，弹窗不动；再按一次才走弹窗的 `requestClose()`。
- Given 有修改的业务弹窗，When 经 Esc、遮罩、✕ 或取消退出，Then 放弃确认带标题「未保存的修改」；路由离开的放弃确认同一标题。

### 1.1 根因

模板在 `hlm-dialog-content`/`hlm-sheet-content` 上绑 `(keydown.escape)="closeGuard.requestClose($event)"`。Brain 1.11 的浮层（`BrnOverlayService`、`BrnDialogService`）经 CDK `OverlayRef.keydownEvents()` 处理 Esc，CDK `OverlayKeyboardDispatcher` 在 body 上监听、晚于内容元素上的冒泡监听；守卫先 `preventDefault()` 并打开确认框，Brain 随后按 `!defaultPrevented` 过滤且自己已不在栈顶，浮层不关。

### 1.2 依据

CDK 键盘分派器只把按键交给最上层有订阅的浮层（`OverlayKeyboardDispatcher`），Brain 浮层与对话框都据此判断「最上层」并以 `preventDefault()` 标记已处理。由 `DialogRef.keydownEvents` 接收 Esc 即与 Brain、CDK 的嵌套语义一致，不需要按触发器类型特判。

## 2. 方案

- `app-dialog-close` 构造时订阅 `DialogRef.keydownEvents`，只把无修饰键的 Esc 交给 `requestClose(event)`；与已有的 `backdropClick` 订阅同一处。保留 `defaultPrevented` 与输入法组字判断（`appImeGuard` 在捕获阶段已拦组字键）。
- 删除 14 处弹窗/抽屉内容上的 `(keydown.escape)` 绑定。确认框自身的 `onEscape`（`ConfirmDialog` 及其派生）是叶子层，不涉及嵌套，保留。
- 放弃确认传 `header: common.unsavedChangesTitle`（关闭闸门与路由离开两处；详情页切页签经 `requestClose(_, action)`，同一入口）。
- 规范 `frontend-ui.md` §2.7 写明：Esc 先交最上层浮层，内容上不绑 `(keydown.escape)`。

## 3. 计划与验证

- `dialog-close.spec.ts`：干净弹窗 Esc 关闭；弹窗内展开 Popover、焦点在触发器上，第一次 Esc 只关 Popover、不弹确认，第二次弹出带标题的放弃确认。变异验证：在内容上加回 `(keydown.escape)` 绑定后该用例失败。
- 生成场景 identity-all-features：lint、tsc、前端全量 spec；`-Tier full -GenerateOnly` 与读取成本闸门。
