# R69 模板前端反馈：确认身份框高度、设置写入守卫、恢复默认口径

风险档：中。只影响 Template 前端与 `template/docs/standards/settings.md`。

## 1. 需求与验收

1. 确认身份框方式列表每项约 46px，触屏命中不低于 44px；四种方式在桌面定高 h-96 内展开不滚动。
   - Given 四种方式、真实中文文案，When 展开方式列表，Then 每项 44–46px、弹窗 384px、正文不滚动。
   - Given 粗指针，Then 每项是不小于 44px 的触屏目标，名称与说明两行完整落在按钮内容区内。
2. 确认身份框采用方案 B：`min-w-[min(32rem,calc(100vw_-_2rem))] sm:max-w-lg`，文案不变。
   - Given 四种方式、真实英文文案，When 桌面展开方式列表，Then 说明单行、页脚不折行、弹窗 384px、正文不滚动；sm 以下不受影响。
3. 每个自带 `SettingsPageState` 的外壳经 `provideSettingWriteGuard()` 提供 `SETTING_WRITE_GUARD`。
   - Given 系统设置面板写入要求近期验证，When 本人取消确认身份且该行退出「保存中」，Then 开关回到原值、只写一次、不显示失败。
4. 恢复默认：本层有覆盖且回落值非空就显示，不再要求与回落值不同；带下级的一级控件与机密行仍不给。
   - Given 本层值等于回落值，Then 显示「恢复默认（回落值）」。

## 2. 方案

- 方式列表项 `py-1.5` → `py-1`，加 `pointer-coarse:h-auto pointer-coarse:min-h-11`（`hlmBtn` 触屏定高 `h-11` 会压住两行内容）。
- 新增 `features/settings/setting-write-guard.ts`：`provideSettingWriteGuard()` 按形态返回 providers——LocalIdentity 下创建确认身份状态 `SETTING_REAUTHENTICATION` 并以它包装写入，外壳注入它交给 `app-reauthenticate-dialog`；ResourceBrowserSession 下把 `Security:StepUpRequired` 当取消。系统设置与个人设置外壳都改用它。
- `restoreLabelOf` 去掉「回落值等于本层值不给」的判断。

## 3. 计划

1. 改模板源与测试，`template-dev-workspace.ps1 -Sync` 到 identity-all-features，跑受影响 spec。
2. 对 1、3、4 各做一次变异确认测试变红。
3. prettier/eslint 在 identity-all-features 与 standalone 两种形态检查改动文件；check-i18n；读取成本闸门。
4. Mock 前端测量第 2 项并出对比图；用户选定方案 B 后改宽度、同步 `frontend-ui.md` 宽度表，高度用例中英文都断言不滚动。

## 4. 结果

- 受影响 spec：reauthenticate-dialog（16）、system-settings 与 setting-section（138）通过；standalone 形态 reauthenticate-dialog（15）通过。
- 变异：列表项改回 `py-1.5` → 高度用例红（50px）；`SETTING_WRITE_GUARD` 不提供 → 4 条守卫用例红（含新增取消用例）；恢复「等于回落值不给」→ A6 用例红。
- 第 2 项测量（Mac Chrome，h-96，已含第 1 项）：中文桌面标题区 44、页脚 36、正文 216；英文桌面标题区 64（说明两行）、页脚 36（三按钮 395/400px）、正文 196；页脚折行时页脚 76、正文 156；窄屏 390px 页脚 120、不定高不滚动。
  - 方案 A：说明改短为一行、「Can't use any? Sign in again」改「Sign in again」：标题区 44、页脚余 121px，正文 216。
  - 方案 B：弹窗 `sm:max-w-md` → `sm:max-w-lg`，文案不变：说明一行、页脚余 69px，正文 216。
  - 用户选定方案 B 并已实施：`min-w-[min(32rem,…)] sm:max-w-lg`，同步 `frontend-ui.md` 宽度表（确认身份 `lg`，同篇压缩措辞抵消读取成本）。高度用例恢复中英文都断言正文不滚动（英文四种方式需 204px，现有 216px）。
  - 变异：`min-w` 与 `max-w` 同时改回 28rem/md 时英文用例红（204 > 196）。只改回 `sm:max-w-md` 不红：`min-w` 32rem 优先于 `max-w`，宽度仍为 512px。
  - 窄屏：sm 以下宽度由 `w-[calc(100vw-2rem)]` 决定；544–640px 时它已不小于 32rem，544px 以下两者相同，`min-w` 改动不影响窄屏。
- 审查修订：方式列表加粗指针用例（`setCoarsePointer` + `expectTouchTarget`，内容不越过内边距）；取消用例等确认框或行结果、再等行退出「保存中」后断言；方式列表用例的 `providers` 按本地化与否给两条完整分支，去掉 `prettier-ignore`。
  - identity-all-features：reauthenticate-dialog 17、system-settings 9 通过；standalone：reauthenticate-dialog 16 通过；两形态 prettier/eslint 通过。
  - 变异：删 `pointer-coarse:h-auto pointer-coarse:min-h-11` → 粗指针用例红（内容挤进内边距）；守卫不提供 → 取消用例在「无失败提示」断言处红（`hlm-field-error` 出现）。

