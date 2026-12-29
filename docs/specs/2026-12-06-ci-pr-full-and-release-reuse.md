# PR 预跑放行责任、develop 发版复用同树证据与执行组重新均衡

状态：进行中 · 风险档：高（发布流程） · 关联：

## 1. 需求

### 问题与背景

用户 2026-12-06 反馈「GitHub 每次发版效率太低」，并要求避免合并后重复跑相同结果。实测（2026-12-05 的 develop 发版与 PR CI，GitHub API 作业时间）：

- 一个改动从验证到 beta 发出要经过 PR CI 约 23 分钟（core 档），合并后 `release.yml` 再跑 35–45 分钟（full 档），与 PR 并发撞上 20 个并发作业上限时达 54 分钟（run 47400588824，完整阶段各片排队 5–12 分钟）。
- 发版关键路径：候选与打包 1.5 分钟 → 五个完整阶段执行组中最慢的一组 29–38 分钟 → 汇总 0.5 分钟 → `release` 与 `template-release` 约 4 分钟。
- 执行组负载：最近三次 full（run 47501196551、47498191041、47495327161）30 个场景的中位数合计约 138 分钟，每组准备中位 0.9 分钟；分组依据（`docs/template/quality-assurance.md#执行组与分组依据`）是早先合计约 66 分钟时测的。按最长处理时间优先重排：5 组时最长组约 29 分钟（与现状相当，重排本身几乎无收益），8 组约 19 分钟，10 组约 15 分钟。形态生成五个编号片加对照片，编号片 13–22 分钟。
- 重复执行：发版把 PR 已执行的形态生成（六片，约 80 runner 分钟）、文档同步、前端依赖闸门及 PR 选中的场景原样重跑；PR 测的是 GitHub 的测试合并提交，与随后的合并提交树相同，但现有复用只覆盖 main 正式版复用 develop。
- 工具准备（.NET、Node、Chromium 依赖缓存、NuGet 缓存）每组合计不到 1 分钟且各组并行，不在优化范围。

### 目标与非目标

目标：同一份代码只完整验证一次；放行责任不缩小；develop 发版在代码树已由 PR 完整验证时只做现场必需的事；完整执行按实测耗时均衡。

非目标：合并队列（个人账号仓库不提供，实施前再核实）；生成项目的 GitLab 流水线；工具链与浏览器缓存；放宽任何测试或放行判据。

### 功能要求与验收

| 编号 | 要求 | 验收（Given/When/Then） | 覆盖 |
| --- | --- | --- | --- |
| R1 | 完整阶段执行组按实测耗时重新分配为 8 组 | Given 最近三次 full 的场景区间中位数（末场景以本组测试阶段的结束标记计时，准备、容器与队列分开归类），When 按最长处理时间优先分配并计入每组准备成本，Then 最长组不超过均值的 1.3 倍，分组依据与数据更新到常驻文档 | 计划器与矩阵结果核对的现有自检（组成员唯一、覆盖全部场景）；人工核对实测 |
| R2 | 形态生成编号片由 5 个增为 6 个，保持现有取模分配与对照片职责 | Given 分片数变更，Then 生成器、生成文档归属检查、证明汇总与 CI 矩阵用同一分片定义，形态无缺号无重复、对照片的映射/等价/Ci 变体/verify/模板包职责不变；收益按切换后真实运行的分片耗时核对 | `check-quality-proof.ps1 -Kind generation/documentation` 全量证明与归错片反例 |
| R3 | 非草稿、目标为 develop 的同仓库 PR 执行放行候选的全部代码责任（full 全部场景、两个容器、全部框架测试与消费、PG/OIDC、形态生成、包与生成文档），计划标 `ReleaseGrade=true`，仍无发布权限；草稿与 fork PR 保持 core。文档规则优先：整单纯文档按现有文档责任；同 PR 的纯文档增量照旧承接前一 head，承接产生的计划不是 `ReleaseGrade`，合入后按 R4 回退 full | Given 非草稿代码 PR，Then 计划 `Tier=full`、`ReleaseGrade=true`、Jobs 全部适用、两个容器；Given 草稿或草稿转就绪（`ready_for_review`），Then 分别为 core 与放行级；Given 整单纯文档或代码 PR 的后续纯文档提交，Then 按文档规则且无 `ReleaseGrade`；Given 放行级计划缺一个容器或作业，Then 汇总拒绝 | `test-quality-validation-plan.py` 正反例 |
| R4 | develop push 复用 PR 的当场证据，条件全部成立才命中：候选是两父合并提交；第二父等于来源 PR 的 head；合并提交经 REST 对应唯一一个已合入 develop 的 PR（`merge_commit_sha` 等于候选、head 等于第二父）；来源是同仓库 `pull_request` 事件、head 分支为该 PR head 分支的 `ci.yml` 运行（PR 关闭后运行的 `pull_requests` 为空，以分支与计划构件绑定），取其中在这个 head 上的最新运行与最新 attempt，计划 `PullRequest.Number` 须为该 PR（关闭重开取更新的运行，部分重跑缺本 attempt 的计划或完整作业即回退）；来源计划 `ReleaseGrade=true` 且责任逐项等于放行责任；来源 `CandidateSha` 是该运行的 `github.sha`，其父提交为 `[PR.BaseSha, PR.HeadSha]`（沿用 `validate_pr_context`），从固定 SHA 读取的树等于候选树；来源计划记录的 `WorkflowSha`（`GITHUB_WORKFLOW_SHA`）等于其 `CandidateSha`；逐项作业（直接 PR 的作业名无 `quality / ` 前缀）与汇总成功。远端核验只在 `quality-plan` 做一次，汇总只核对冻结见证与本次状态 | Given 全部成立，Then `QualityExecution=reuse`，`QualityReuse` 另存来源测试合并 SHA 并按其树验收、`HeadSha` 绑定候选第二父，被复用作业实际 skipped，汇总后 `QualityValidated=true`；Given 树不同、草稿或 core 来源、来源候选或 workflow 错绑、较旧绿灯而最新失败、失败/取消/缺失、构件过期、fork、非两父、API 失败，Then 带原因回退 full 当场执行 | `test-quality-validation-plan.py` 正反例与汇总回归；真实 CI 一次命中、一次回退 |
| R5 | 复用时仍现场执行：依赖审计强制执行（`DependencyAudit=true`，汇总拒绝失败、跳过或关闭），以及按计划产物适用条件执行的最终 Framework/模板包打包、隔离消费、来源证明与发布；Release 正文写明复用的来源是 PR（修正现有正文把来源写成 develop 的格式） | Given 复用，Then 上述作业执行且成功；Given 复用但审计未执行或失败，Then 汇总拒绝；Given 纯模板 develop push（`ReleaseRequired=false`、模板变更），Then 仍执行模板包验证 | `test-quality-validation-plan.py` 审计拒绝用例；真实 CI |
| R6 | stable（main）只复用 develop 当场执行的证据，规则不变；develop 已复用 PR 时，main 同树发布回退为当场 full | Given develop 运行 `QualityExecution=reuse`，When main 同树发布，Then 当场执行 full，成本计入 R7 | `test-quality-validation-plan.py` 预期路径用例 |
| R7 | 成本按现行成本观测规则验收 | Given 切换后的观测窗口（7 天、每类至少 5 次合入，纳入全部 PR attempt 含失败、取消、重跑），Then 报告 PR 到交付的墙钟、runner 合计、复用命中率、排队时间；切换前后按同一现行采样规则取样，采用新的达标阈值：①放行级 PR 墙钟中位 ≤ 25 分钟；②应发布 beta 的合入，「从 PR 首次运行到 beta 发布完成」的墙钟中位低于切换前，应发布而未完成的运行单列；无需发布 beta 的合入（如纯模板 `ReleaseRequired=false`）不计入此项，但计入各自的成本统计；③每次合入的总交付成本（该 PR 全部 ci.yml attempt 加合并提交上 release.yml 的 runner 合计）中位不高于切换前的 1.2 倍（现行规则要求低于基线，本变更把 PR 预跑的成本前移，改为此阈值并同步常驻规则）。窗口内发生的 stable 发布，其同树全量的 runner 时长计入当期总成本并单列；草稿 PR 仍按 L2 的 510 秒目标 | 人工按 `ci-release-gates.md#成本观测` |

非功能要求：复用判据失败关闭（任何不确定都回退当场执行）；不新增跨运行缓存或外部状态；并发峰值不超过 20 个作业（计入 PR 与发版可能同时运行时的排队影响并在 §4 记录）。

### 已确认的决策

- 2026-12-06 用户同意：执行组与形态生成按实测重新均衡（B 方案）；PR 预跑放行责任、合并后复用同树证据，避免重复执行。
- 2026-12-06 方案审查后确定：stable 不追溯 PR 证据（R6），stable 发布频率低，同树全量一次的成本可接受，换取 stable 复用规则不变；形态生成只调片数、不改取模分配（缺少单形态耗时，按真实运行核对收益）；完整阶段 8 组作为试跑配置：候选包完成时，前置作业尚未结束的就绪上界是 8 组 + 7 个生成片（6 编号片与对照片）+ 2 个静态作业 + 6 个其他作业（前端闸门、依赖审计、框架测试、包消费、PG、OIDC）= 23，审计不适用时 22，超过 20 个实际占用上限的部分排队；按单跑及 PR 与发版重叠时的实测排队和关键路径决定保留或调整组数。
- 合并方式保持「Create a merge commit」：复用依赖两父合并提交的第二父与 PR head 对应；squash/rebase 合并得不到复用，回退 full，不报错。

## 2. 方案

### 现状事实

- `ci.yml` 的 `PLAN_SCOPE`：`pull_request` 且无 `candidate_sha` 时为 `core`，否则 `full`；PR 检出 `github.sha`（测试合并提交）。`pull_request` 未区分草稿。
- 同树复用：`scripts/plan-quality-checks.py` 的 `verified_release_quality` 只服务 main push，核对两父合并、第二父树相同、来源 develop 运行最新 attempt 的计划构件归属与 `full_quality_source`、`quality_job_names` 全部成功、核验期间 attempt 不变；失败一律 `no_quality_reuse()` 回退。
- 执行组：`scripts/template-matrix-scenarios.ps1` 每个场景的 `Slices.full` 静态指定 `full-01`…`full-05`；`execution_slices` 按登记逻辑组生成计划中的 Slices。形态生成分片由 `coverage.generation_shard_names()` 与 `ci.yml` 的 `shard` 矩阵给出。
- 发版 `release.yml` 的 `quality` 作业复用 `ci.yml`，同一候选与基线；`release`、`template-release` 依赖其汇总输出。

### 设计

1. **执行组均衡（R1、R2）**：完整阶段按三次中位数做最长处理时间优先分配为 8 组；形态生成编号片 5 → 6，生成器、生成文档归属、证明汇总与 CI 矩阵共用一个片数定义。只改登记与依据，不改场景内容。预估：未复用时发版关键路径约 25 分钟（候选与打包 1.5 + 最长组约 20 + 汇总与发布约 4.5）。
2. **PR 放行级计划（R3）**：`ci.yml` 的 `pull_request` 触发保留默认的 `opened`、`synchronize`、`reopened` 并显式加 `ready_for_review`；计划器先按现有分类处理文档例外与文档增量，其余非草稿、base 为 develop、head 仓库与本仓库相同的 PR 生成放行级计划：责任与 develop push 的 full 相同，`Event=pull_request`，`ReleaseChannel` 为空，`ReleaseGrade=true`，计划另记 `GITHUB_WORKFLOW_SHA`；放行责任校验对 `ReleaseGrade` 计划同样强制两个容器与全部作业。草稿与 fork PR 保持现有 core。
3. **develop 发版复用（R4、R5）**：新增 `verified_pr_quality(head)`，与 `verified_release_quality` 共用 `quality_attempt`、`verify_quality_attempt`；`full_quality_source` 按来源区分事件、通道与 `ReleaseGrade`，责任字段仍逐项比对；`quality_job_names` 区分直接 PR 的裸作业名与 release 调用的 `quality / ` 前缀。`Read-QualityValidationPlan` 接受 beta 复用：见证另存来源测试合并 SHA 并按其树验收，`HeadSha` 绑定候选第二父；复用命中时计划强制 `DependencyAudit=true`。release 中的 `quality` 按 `QualityExecution=reuse` 跳过代码质量作业，保留依赖审计与按产物适用条件的打包、消费、来源证明与发布；`release-commits.ps1` 的 Release 正文写明 PR 来源。
4. **文档**：`ci-release-gates.md` 新增「develop 发版复用 PR 同树证据」并调整 L2 预算表述（草稿 PR 保持 ≤ 510 秒目标，放行级 PR 单列）；`quality-assurance.md` 档位表同步；模板质量文档更新分组依据与数据。

### 备选与取舍

- **快进合并保持同一 SHA**：GitHub 网页的 rebase 合并会重写提交、SHA 改变；按树判定已能证明内容相同，无需改合并方式。
- **合并队列**：能保证主干始终是测过的提交，但个人账号仓库不可用；本方案在合并时 develop 未前移的常见情况下得到同样效果，前移时回退 full。
- **只在 PR 加标签时跑完整**：多一个人工步骤；本仓库通常验证与审查后才开非草稿 PR，用草稿状态区分即可。

### 兼容与回滚

复用失败一律回退当场 full，行为与现在相同。回滚为撤销 workflow 与计划器改动；执行组均衡独立可回滚。

## 3. 计划

| 任务 | 产物 | 验证 |
| --- | --- | --- |
| T1 测量 | 最近三次 full 运行的场景区间与形态生成分片耗时（`.tmp/` 脚本，不提交） | 数据写入模板质量文档的分组依据 |
| T2 完整阶段分组 | `template-matrix-scenarios.ps1` 的 `Slices.full` 与组标题；分组依据 | 计划器与矩阵结果核对脚本的现有自检；本地生成 full 计划核对成员 |
| T3 形态生成分片 | 片数定义（生成器、`check-generated-documentation.py`、`check-quality-proof.ps1`、`ci.yml` 矩阵共用） | `generation` 与 `documentation` 全量证明自检与归错片反例；对照片职责不变 |
| T4 PR 放行级计划 | `ci.yml` 触发与 `PLAN_SCOPE`；计划器 `ReleaseGrade`；文档增量来源校验接受放行级来源 | `test-quality-validation-plan.py` 新增正反例，含：前一 head 已成功执行 `ReleaseGrade=true` 的代码 PR，后续纯文档 `synchronize` 承接该结果并产出无 `ReleaseGrade` 的文档计划 |
| T5 develop 复用 | 计划器 `verified_pr_quality`；`quality-validation-plan.ps1` 接受 beta 复用；`release.yml` 接线；`release-commits.ps1` 正文 | 正反例：树不同、草稿与 core 来源、来源候选或 workflow 错绑、较旧绿灯较新失败、fork、失败作业、构件过期、attempt 变化、非两父；两条来源的汇总回归；beta 审计拒绝；stable 遇到已复用 develop 回退 full；满足 R4 的纯模板 develop push（`ReleaseRequired=false`）断言命中复用、现场审计成功且模板包验证运行；`test-workflow-change-scope.py` |
| T6 文档 | `ci-release-gates.md`（PR 文档增量与放行级计划的关系、develop 复用 PR、stable 规则不变、L2 预算拆分草稿与放行级、成本观测的 beta 墙钟样本范围与新的成本阈值）；`quality-assurance.md` 档位表及其上方责任说明；`docs/template/quality-assurance.md` 的档位与分片、PR 增量保证、分组依据 | `check-all.ps1` |
| T7 真实 CI 验收 | 本 PR 自身验证 R3 的入口与放行级计划；测试合并提交执行的是本 PR 更新后的 `ci.yml`，合并树相同且满足 R4 时首轮即可命中，只有实际发生 workflow、树或证据不匹配才记为回退并写明原因；首轮未覆盖的路径（命中或回退）在之后的 PR 补验，核对 REST 返回的 head、作业名、合并后仍能取得固定测试提交 | §4 对命中与回退记录 run 与 attempt、候选树、被跳过与现场执行的作业、汇总输出与产物结果；成本按 R7 |

不做的事：合并队列、GitLab 模板流水线、工具链缓存、修改测试内容或放行判据。

## 4. 结果

### 实际交付

- #365（develop `11354f3e`）：执行组 8 组、形态生成 6 片；放行级 PR 计划；develop 发版复用；两份 workflow 增加 `pull-requests: read`；常驻规则同步。同 PR 合入框架记录器修复（见 `2026-12-06-self-proving-actor.md`）。
- 复用绑定修正（本规格后续 PR）：见下方偏差。

### 与计划的偏差

- release.yml 的 `candidate` 作业会再执行一次远端核验（与 stable 复用现状一致，不影响其输出），未改为只做一次。
- T7 首轮实测（release.yml run 47574561093，合并 #365）回退 full，原因「Latest source PR run is not a successful same-repository run of the merged PR」：PR 关闭后 GitHub 把来源运行 47559254605 的 `pull_requests` 清空，实现要求运行列出被合入的 PR，合入后永远不成立。改为以被合入 PR 的 head 分支与运行自身计划构件的 `PullRequest.Number` 绑定，仍列出其他 PR 的运行不采用；夹具补「合并后列表为空仍复用」正例与「其他分支」「空列表但计划属于其他 PR」反例。

### 验收记录

- #365 自身 CI（run 47559254605）：放行级计划，26 项全部成功。
- 复用命中待修正合入后的下一次 develop 合入验证；成本按 R7 在观测窗口结束后记录。
