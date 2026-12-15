# 表格列宽补充修复（下游 CRM 反馈 A–C）

- 状态：已完成
- 风险档：中
- 前序：`2026-12-15-table-column-widths.md`（PR #398）

## 1. 需求与验收

下游按 PR #398 对齐时发现三处模板缺陷：

| # | 问题 | 验收 |
|---|---|---|
| A | 手写表 `appColumn` 只收类型名，操作列槽数恒为 1；展开列另有 `appColumnExpander` 输入 | Given 手写表，When `[appColumn]="columnType('actions', { slots: 3 })"`，Then `--column-slots` 为 3；展开列同样经 `columnType(type, { expander: true })` |
| B | 全是定宽列的表，固定布局把表宽余量摊进定宽列，`TableFit` 量到的下限偏大，误降档 | Given 只有定宽列，When 量宽，Then 下限之和等于声明宽度之和 |
| C | 展开行里的子表继承外层单元格的列宽变量，列宽错乱 | Given 子表在带 `--column-size` 的单元格内，Then 子表单元格取不到该值 |

同轮裁决（不改模板）：粘性固定列的矩阵/对照表不挂 `appTableFit`/`appColumn`，固定列手写宽度，由业务仓保留；`status-badge` 不加可选 `label`。

## 2. 方案

- A：`[appColumn]` 接受 TanStack `Column`、`columnType(...)` 的结果或类型名，三者走同一换算；删除 `appColumnExpander`，入口只剩一个。
- B：量宽期间把表格内联宽度临时设为 0，固定布局下表宽即各列声明宽度之和，量完恢复（采纳 CRM 做法）。
- C：用 CSS `@property` 把 `--table-min-width`、`--column-flex-width`、`--column-size`、`--column-slots` 注册为不继承，子表无需逐个重置。

## 3. 计划

1. 实现 A/B/C 与单测（B、C 的测试已确认去掉修复后失败）。
2. 规范 `frontend-lists.md` 补手写表带选项的写法。

## 4. 结果

- 共享层 39 个测试文件、282 个测试通过；表格指令测试 23 个通过。
