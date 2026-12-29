# Tooltip 与宿主 aria-describedby 冲突

状态：已实施

来源：下游反馈（2026-12-05）。`@spartan-ng/brain` 1.11.2 的 Tooltip 显示时把宿主的 `aria-describedby` 覆盖成提示 id，收起时整个删掉，宿主绑定的描述被永久删除。上游 issue #1915 未关闭，修复 PR #1922（改用 CDK `addAriaReferencedId`）尚未发版。

## 1. 需求与验收

- Given `status-badge` 带原因，When 悬停前、悬停中、收起后，Then 按钮的可访问名称都含原因，按钮上不残留 `aria-describedby`。
- 前端列表规范写明：禁用原因的 `aria-describedby` 挂在不会弹出提示的元素上。

## 2. 设计

- **`status-badge` 桌面分支**：去掉 `aria-describedby`，原因作为视觉隐藏文字并进按钮的可访问名称。键盘聚焦照样弹出可视提示；悬停时读屏可能多读一遍，可以接受。
- **触屏分支**：Popover 不改 `aria-describedby`，保持原写法。
- **禁用控件**：维持「提示挂外层、描述挂内层」（Spartan 官方 Disabled Button with Tooltip 示例）。用户表按钮只在禁用时带描述，而禁用按钮不会弹出提示，不需要改。
- **不采用 `aria-description`**：VoiceOver 下 Safari 不朗读（WebKit 260835），且与 `aria-describedby` 同在时被它覆盖。
- 上游修复发版后可以放宽这条规则（不强制回改）。

## 3. 计划

1. 改 `status-badge` 模板、注释与 spec。
2. 在 `frontend-lists.md` §2 补一句；读取成本保持在上限内。
3. 验证后开 PR，CI 通过后合并。

## 4. 验证

- `identity-workspace`：status-badge 两个 spec 文件 7 条用例通过；首轮 CI 暴露 6 个消费方 spec（操作记录表、分布式事件表、Webhook 投递与订阅表、用户表）仍读 `aria-describedby`，改为断言可访问名称后前端全量 198 个文件 2329 条通过，lint 通过。
- 新用例在旧写法下会失败（旧写法的可访问名称只有标签，不含原因）。
- 读取成本 `fullstack-crud` 70691，上限 70700。
