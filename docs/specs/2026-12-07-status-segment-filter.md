# 状态筛选统一为带「全部」的分段

- 状态：已完成
- 风险档：中（5 处筛选控件与 URL 映射，规范改写）
- 来源：用户 2026-12-07 走查 Webhook 页提出：分段筛选与虚线分面不一致、缺少「全部」；裁决「分段加全部」，状态类筛选全站用分段，其他分类仍用虚线分面

## 1. 需求

现状：`frontend-lists.md` 第 35 行规定「状态用单选 `hlm-toggle-group variant="outline"`，再点回到全部」，但「回到全部」是隐藏操作；用户页的「状态」、操作记录的「结果」又用虚线分面，同一类筛选两种控件。

### 1.1 验收

- Given 列表的主状态筛选（Webhook 订阅状态、Webhook 投递状态、分布式事件状态、用户状态、操作记录结果），When 渲染，Then 是单选描边分段，第一项「全部」，未筛选时选中「全部」。
- Given 选中某状态，When 再点它，Then 不取消（`[nullable]="false"`）；点「全部」才清除，URL 去掉该参数。
- Given 地址栏带状态参数打开或前进后退，Then 分段选中项与 URL 一致；无效值按「全部」处理：分段、请求、导出与「筛选激活」判断用同一解析规则（Webhook、用户已有回退；分布式事件按当前页签候选、操作记录按结果候选在 URL 入口解析一次）。
- 其他分类（事件类型、角色、邮箱状态、应用类型等）不变，仍用虚线分面。
- 窄屏沿用现有写法：分段独占一行、放不下时组内横滑。

## 2. 方案

- 用 Spartan 官方输入：`hlm-toggle-group type="single" variant="outline" [nullable]="false"`，首项 `hlmToggleGroupItem value="all"`，组件把 `'all'` 与「无筛选」互相映射（URL 不写 `all`）。新增通用词条 `common.all`（根 `en.json`、`zh-CN.json` 与关闭本地化的英文文本）。
- 用户「状态」、操作记录「结果」从 `app-faceted-filter` 改为同样的分段；选项与 URL 参数沿用现有值，只换控件。用户的 `isActive=false` 是有效选项，与无筛选（`null`）区分。操作记录分段放在搜索之后、类别与动作之前，放在类别/动作候选加载与失败的条件块之外。
- 点「全部」以 `null` 删除该 query key，沿用各页分页重置与其他筛选合并；PR #378 的空态清除与工具栏清除照旧清掉状态，分段随 URL 回到「全部」。
- 规范 `frontend-lists.md` 第 35 行改为：主状态（含操作结果）用单选描边分段，首项「全部」且不可取消选中，「全部」只清本组；窄屏独占一行可横滑；邮箱验证等附加条件与其他分类用分面筛选。
- spec：各页把「再点取消回到全部」改为「点全部只清本组、保留其他筛选」；带参进入一次（用户 `isActive=false` 时 `false` 对应按钮为选中态，并扩展 #378 的清除用例断言回到「全部」）；重按已选项不取消、不重复请求；分布式事件、操作记录各一条无效值回退（请求不带该参数）。操作记录三组旧断言迁移：结果操作改为按组定位并点真实按钮，候选加载、失败、重试时结果分段可用，类别与动作就绪后为两个分面。

## 3. 计划

1. 词条与 Webhook、分布式事件三处分段加「全部」。
2. 用户状态、操作记录结果改分段。
3. 规范与 spec；工作区 `identity-workspace`（本地化开，五组筛选）、`identity-capabilities-08`（本地化关：分布式事件、用户、操作记录，`englishText` 能解析 `common.all`，分布式事件英文表在 `distributed-event-display.ts`）、`resource-capabilities-09`（本地化关：Webhook，用户状态分段按 `LocalIdentity` 裁掉）；lint / tsc / prettier / 相关 spec；有头截图 Webhook 与用户页。

## 4. 结果

- Webhook 订阅与投递、分布式事件、用户状态、操作记录结果五组改为带「全部」的 `[nullable]="false"` 分段；`common.all` 进根词条与四张英文表。分布式事件按当前页签候选、操作记录按结果候选在 URL 入口解析一次，分段、请求、导出与筛选激活判断共用；用户选项值用字符串 `'true'`/`'false'` 再映射回布尔，与无筛选区分。
- 偏差：规范一行为守读取成本上限写得更短（不写 `[nullable]` 字面与邮箱验证示例）；用户、操作记录的分段去掉选项图标，与现有纯文字分段一致；绑定值的分段项在测试里从 `BrnToggleGroupItem.value()` 读值。
- 验证：`identity-workspace`、`identity-capabilities-08`、`resource-capabilities-09` prettier / lint / 类型检查 / platform 与 shared spec 通过（86 / 72 / 53 个文件）；静态闸门 52 道通过；有头（Mock）Webhook 订阅分段首项「全部」，重按已选「已停用」URL 保持 `status=disabled`，用户页 `isActive=false` 带参进入选中「禁用」。
