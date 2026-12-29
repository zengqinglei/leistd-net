# 模板质量验证

本文只记录模板维护相对[质量检查与本地验证](../framework/quality-assurance.md)的差异，不进入生成项目。

- 闸门、删除与替换的验收、审查与失败重跑以该文为准。
- CI 计划、回执、源码预检与 docs-only 规则见[CI 质量计划与放行](../framework/ci-release-gates.md)。
- 生成项目自身的测试规则见模板 [`testing.md`](../../template/docs/standards/testing.md)；生成与条件裁剪入口见[模板开发规范](./development-guide.md)。

## 本地与 CI 的执行位置

本地配方以[本地验证配方](../framework/quality-assurance.md#本地验证配方)为准，本文不另列一份。

| 阶段 | 验证责任 |
| --- | --- |
| 编辑中 | [模板开发工作区](./development-guide.md#5-模板开发工作区)里的目标测试类或 spec；真实依赖变化做目标集成 |
| 完整改动形成后 | 工作区 `-Sync` 后按配方执行目标测试、lint 与必要的浏览器验证；多场景完整阶段、全量 spec 与端到端交给 CI |
| PR CI | 按实际候选计划完成必过责任；用户要求审查时可并行 |
| 合入与发布 | 代码/共享输入和发布保持完整档；已验证基线的非发布文档推送按[文档例外](../framework/ci-release-gates.md#pr-的内部文档例外)选择责任；develop 与正式版同树的推送按[同内容判据](../framework/ci-release-gates.md#develop-与正式版内容相同)整体跳过 |

静态条件覆盖证明不了产物能编译、lint 或运行，条件分支与裁剪由 CI 在登记场景上实际生成验证。审查与失败重跑规则引用根质量规范，不重复维护场景清单。

## 测试层级与接替边界

UnitTests 验证隔离规则和边界、注册生命周期/幂等；IntegrationTests 用 `WebApplicationFactory` 组合真实 HTTP 管道。后者是进程内宿主，替换外部依赖后不能认证真实网络、OIDC 跨服务链路或 PostgreSQL 语义。浏览器模式组件测试验证类、注入和 DOM，HTTP mocks 与 TestBed 仍是测试替身，不等于完整应用 E2E。纯函数不启动 TestBed；需要 DOM/注入上下文时才创建 fixture，不以固定数量比例削减测试。

测试宿主的口令工作因子与宿主复用口径见生成项目 `testing.md` §2.1；PostgreSQL 与 OIDC 端到端使用生产默认工作因子。

集成测试与矩阵运行时冒烟都跑在真实 PostgreSQL 上（选型依据见[模板开发规范 §9](./development-guide.md#9-测试与开发只用-postgresql为什么不用-inmemory-或-sqlite)，集成测试的建库方式见 `testing.md` §2.1）。

- 冒烟在本次矩阵运行共用的容器里为每个场景建库，先用该场景构建出的 `DbMigrator --apply` 迁移（Resource 用 `MigrationTarget` 单目标，不回源 Identity），再启动 API。
- 矩阵与集成测试因此都需要本机 Docker 引擎（数据库端口绑定在 127.0.0.1，远端上下文不适用），CI 的 ubuntu runner 自带。
- 设计时快照比对仍保留在单元测试里，它不需要 Docker、几毫秒给出结论。
- PostgreSQL 端到端承担跨进程与多库拆分；真实库集成测试覆盖了某个路由断言，不代表端到端里的对应断言都能删除：删除前逐条指出覆盖同一行为的测试，属于安全判据的另做变异验证。
- 不能为了测试新建只有测试调用的生产 Provider 选择抽象。

条件 using 守卫覆盖 9216 个原始符号赋值（含 `Ci`），生成矩阵覆盖登记场景，范围不同。默认前端保留真实 Chromium、隔离与完整 spec 发现；未经等价反例验证，不关闭隔离、改 jsdom 或删除发现/翻译/形态断言来提速。新增场景要验证特性组合，不能只测 Identity/Resource 正常路径。

OIDC 端到端（`scripts/test-template-oidc-e2e.ps1`）只放跨进程才能证明的 HTTP 链路：多个 Resource 共用的框架实现只验 orders 一个服务，协议规则的变体（令牌交换的各条拒绝、Resource 验签的签发方/受众/有效期/未签名）在生成项目集成测试里。

浏览器认证不另建仓库级浏览器闭环。

- 生成项目的 Playwright E2E 承担两条主路径：组织要求两步验证时在页面上完成设置并登录，以及会话不够新时在对话框里确认身份后保存（`template/frontend/e2e/`，tag 为 `@auth`）。后者借模拟登录的会话达到"不够新"，不等真实时间，也不加只给测试用的服务端入口，因此只在能模拟登录的形态（多租户且开启操作记录）生成。它们计入回执的 `E2ETests`，见[放行责任](../framework/ci-release-gates.md#放行责任)。
- CI 上失败用例最多重试两次，首次重试时抓 trace；重试后才通过的标为 flaky，不阻断，但矩阵日志和运行摘要会给出警告，报告与 trace 在本片的 `e2e-report-<片>` 产物里，成功时也保留。flaky 不说明失败来自环境，也可能是产品竞态，需要排查。本地不重试。
- `identity-workspace` 登记 `Verify`，由生成项目的 `workspaces.e2e.ts` 验证从公共根地址进入并登录时没有额外整页加载、宿主平台和工作区平台的直接打开及整页刷新，以及切换和人员授权；只发现前端 spec 不代表执行了这些浏览器用例。
- 其余浏览器语义按层下沉：Cookie、服务端票据、续期与拒绝、退出与确认页、外部登录协议由生成项目集成测试承担，界面交互由前端浏览器模式组件测试承担，逐项去向见 [浏览器认证维护规则](browser-authentication.md#测试分工)。Google、GitHub 真实登录改为手工验证。

默认 HTTP 端到端还生成启用业务实时的纯 API Resource，以正式管理员命令授予权限，再由独立 .NET SignalR 客户端通过真实 Bearer/WebSocket 订阅宿主角色列表。实际创建角色后验证提交后的事件，并拒绝跨作用域、未知资源及无作用域资源键的订阅；同时验证没有前端目录且根路径不提供 SPA。该用例认证外部客户端消费能力；浏览器里的列表刷新与断线后补查由前端组件测试承担（`roles.spec.ts`、`signalr-service.spec.ts`）。

## 模板矩阵

场景、`core`/`full` 档位及具名分片唯一定义在 `scripts/template-matrix-scenarios.ps1`，定义、全集与分片必须一致；场景数量不在文档里重复维护。场景设计与覆盖口径见[模板开发规范 §3.5](./development-guide.md#35-标准场景矩阵)，本节写矩阵在 CI 中如何执行与验收。

### 档位与分片

- **`core`**：草稿、fork 及目标为 main 的同仓库 PR 的代表场景，即默认产物 `identity`、Verify 场景 `identity-all-features`、出站 Webhook 场景 `webhooks`，以及两个容器场景（含前端的 `standalone-external-login`、纯 API 的 `resource-capabilities-03`）。每片恰好一个场景；两个容器场景必须属于每一档。
- **`full`**：执行登记全集、真实集成及适用容器，发布等待同 SHA 的完整结果。每片至少一个场景。
- **全局覆盖只由 `full` 证明**：`check-template-scenario-coverage.py` 对全部模板文件求值文件级 modifiers、嵌套条件与 computed 符号，要求 `full` 登记场景生成每个可达条件行，并覆盖有效能力的全部可达两两组合；走 `core` 的 PR（草稿、fork，以及目标为 main 的 PR）不承担这两项，放行级 PR 与发布前的 `full` 承担。新增条件分支让闸门变红时，补登记场景或改写条件，不删除闸门；场景一个不删。
- **执行方式**：人工复现 CI 失败只用 `scripts/test-template-matrix.ps1 -Scenarios <失败场景>`；CI 每片一个作业，使用计划的 `-Tier <档位> -Slice <片名>`，不能与 `-Scenarios` 混用。
- **阶段**：默认人工及 full 档每个入选场景保留生成形态、还原/构建、运行时冒烟、后端单测/集成测试、lint、前端构建、全部 spec 发现与浏览器测试。直接 PR 的局部计划按[同候选输入计划](../framework/ci-release-gates.md#同候选输入计划)选择必要阶段，不能用手动跳过代替计划。Resource 纯 API 的 Lint/Frontend/Test 阶段明确记为 not-applicable，汇总按场景元数据核对，拒绝伪造 pass。
- **容器**：容器检查由 `-ContainerSmoke` 挂到两档共有的含前端 Standalone 与纯 API Resource 场景，清单使用 `$ContainerScenarios`；PR 按完整 base→head 差异判定，范围不明时执行容器验证。

### 执行组与分组依据

CI 执行组：`core` 档每个选中场景一组（含选择器从 core 之外追加的场景），按登记顺序；`full` 档取登记逻辑组与所选场景的交集，保留成员及顺序，空组不创建。候选计划明确列出各组的实际成员，检查标题展示成员摘要、阶段和容器责任，编号仅作内部ID。

full 的八个逻辑组按最近三次 full 运行（release.yml run 47501196551、47498191041、47495327161）中各场景的耗时区间静态分配：

- 方法：取每个场景在矩阵日志里从生成命令到下一场景生成命令的间隔（每组末场景到本组收尾步骤开始），按中位数做最长处理时间优先分配。
- 数据：单场景中位约 90–440 秒，合计约 8170 秒；每组另计作业准备中位约 54 秒（作业开始到第一个场景生成，含 checkout、SDK、Node、Chromium 与候选包下载）。
- 组数：五组时最长组约 1750 秒，重排本身几乎无收益；八组时计入准备后各组中位负载约 1053–1134 秒，最长组为均值的 1.05 倍（门槛 1.3 倍）。候选包完成时就绪作业上界为八组加七个生成片加八个其他作业，超过 GitHub Free 的 20 个并发占用上限的部分排队；八组是试跑配置，按单跑与 PR、发版重叠时的实测排队与关键路径决定保留或调整（见[规格](../specs/2026-12-06-ci-pr-full-and-release-reuse.md)）。
- 成员调整时按同一方法重测，并在这里更新依据。不保留成本登记或实验开关。

分片均衡同时计入实际承担的容器阶段、生成准备和浏览器安装，不只按场景数量划分。关键片可能随实测改变，调整前先核对各场景命令区间和准备阶段；准备阶段变快、未产生 lint 热缓存或另一片提前完成，都不能当作删减测试的依据。

### PR 增量保证

草稿 PR 有意不承担全局覆盖，放行候选必须完整：这是责任迁移，不是等价接替。非草稿、目标为 develop 的同仓库 PR 执行放行级计划（`ReleaseGrade=true`，责任与 develop 发版的 full 相同），合入后 develop 发版按[同树规则](../framework/ci-release-gates.md#develop-发版复用-pr-同树证据)复用它，不再重复执行；本节的选择规则只适用于走 `core` 的 PR（草稿、fork 及目标为 main 的同仓库 PR）。

- 只在非代表场景出现的缺陷可能到 develop 的 full 才被发现，它们不会进入任何发布物。同一文件里几处分支只在某个非 `core` 场景里同时出现时（例如外部登录与非本地化的两段登录页代码），二者的组合交互同样要到合入后的 `full` 才验证。
- 草稿 PR 不退回 `full`；放行级 PR 执行全集后，合入时树相同则 develop 发版复用，不重复执行；树不同（合入前 develop 已前移）时 develop 当场执行 full。手动与失败重跑另有完整执行。
- 选择规则只在 `plan-quality-checks.py` 实现，条件求值复用 `check-template-scenario-coverage.py` 的求值器（文件级 sources/modifiers、嵌套 `#if/#elif/#else` 与 computed 符号），不另写第二套。

选择规则：

- **场景**：`core` 与受影响产品的交集。受影响产品是 base 树和 head 树里改动文件的文件级生产场景的并集，删除和重命名计入两端。
- **追加的最小场景集合**：每个改动文件至少生成一次；有文件级条件的文件，被裁掉的一侧也至少生成一次；被改动的每个顶层条件块，其每一臂（含嵌套块、每个 `elif` 臂，以及没有 `#else` 时的空臂）在开启侧至少生成一次。只计当前模式下阶段适用的场景（前端模式只计含前端的场景）；`core` 已满足的不再追加，其余取最少的追加场景，`core` 优先，再按登记顺序。
- **代表场景冒烟**：下列情况计划仍是 `core` 档，`ScenarioSelection=representative`、`Mode=full`：
  - 触发条件：`template.json` 有任何变化（含 sources、modifiers、symbols、computed）、共享构建配置、未建模或未知输入、无效基线、选择为空，以及任何证明过程出错。
  - 执行内容：`core` 全部场景跑完整阶段（不沿用前端/后端的阶段裁剪），适用时含容器；`template.json` 未变时追加可证明的条件分支补选；框架测试与包消费取全集，形态生成与静态闸门照常，PostgreSQL/OIDC 仍按登记路径。
  - 承诺范围：只承诺代表场景冒烟，不承诺每个改动分支都被生成。代价是 CI 脚本或共享配置改坏时，可能合入 develop 后才在 full 暴露；develop 推送挂着 beta 发布，坏候选不会发布。
  - 计划验证拒绝缺少代表场景、阶段裁剪或框架/消费收窄的代表计划；脏树仍完整验证，本地先形成提交。
- **无条件源码**（不含条件块、也没有文件级条件的文件）只保证 `core` 内的消费者。共享声明可能破坏只存在于非 `core` 场景的消费者，这类缺陷由 develop 的 full 发现，是接受的代价；夹具 `selector-shared-declaration` 写明了这一点。
- **只改框架**（`core` 路径）：取 `core` 全部场景作为下游冒烟，不跑形态生成；放行级 PR 仍执行 `full` 与形态生成。
- **PostgreSQL/OIDC**：只在改动命中计划器登记的路径时运行，登记范围见[同候选输入计划](../framework/ci-release-gates.md#同候选输入计划)。

反例在 `scripts/test-quality-validation-plan.py`：嵌套叶子、`elif` 各臂、computed 符号与 computed 变化、被裁掉的一侧、删除与重命名、sources/modifiers/symbols 变化，每例都选中正确的场景或改跑代表场景冒烟，并按行独立复算选择是否满足保证；同一未知输入在直接 PR 上是代表场景冒烟，在各发布通道上是 full，降档后的发布计划被拒绝。develop 的 full 失败沿用 Actions 的失败通知，不另建 issue 机制。

### 形态生成

全部有效形态生成作业按模型配置分片：六个形态片（`SHAPE_SHARDS`，生成器、生成文档归属检查、证明汇总与 CI 矩阵共用这一个片数）按序号取模生成模型中的全部有效形态，对照片承担默认 Ci 的全部原始输入映射、角色等价、Ci 变体与全部 `verify.ps1` 变体的检查，并自行重新生成所需的代表形态。生成器与证明汇总共用 `check-template-scenario-coverage.py` 的形态模型，可用 `python3 scripts/check-template-scenario-coverage.py --generation-space` 查看规模。生成检查同时解析生产与开发 Compose，拒绝重复键、非服务层级的服务和缺失的依赖目标；形态生成与矩阵共用 `test-template-generation.py` 的结构判据。所有分片都必须在同候选汇总中成功，汇总核对分片同一候选与源码、形态无缺号无重复、对照片证明齐全。`core` 路径只改框架时不跑形态生成（放行级 PR 仍跑）；内部文档变更时按既有范围规则记为不适用。

### 矩阵回执

矩阵验收读取同一次 run 各分片的 artifact，使用 `scripts/check-template-matrix-results.ps1 -Tier <档位> -CandidateVersion <候选版本>` 核对：

- 候选 SHA、候选包版本（CI 取 `framework-pack` 的 `candidate.json`）、收据档位；
- 独立预期计划的准确场景归属与 Backend/Runtime/Lint/Frontend/Test 状态（CI 传 `-ValidationPlanPath`；默认要求完整档）；
- 登记 `Verify` 的场景在完整模式下 `Verify=pass`，缺失或其他值即失败；其余为 `not-run`；
- 要求容器验证时传入 `-ContainerSmoke`。

回执另记录两个用例数：

- `BrowserTests`：真实 Chromium 执行的前端用例数，前端测试为 pass 时须大于 0。
- `E2ETests`：verify 内 Playwright 端到端最终通过的用例数（passed 加重试后通过的 flaky，每个用例计一次；命令非零退出仍失败）。本地身份（非 Resource）场景 `Verify=pass` 时须大于 0，其余为 0（纯 API 与 Resource 前端没有浏览器端到端）。

后端测试确有用例执行仍须核对日志，不能仅凭作业名称或退出码推定。放行候选须满足的全部责任以[放行责任表](../framework/ci-release-gates.md#放行责任)为准。

容器检查的范围：

- Standalone 容器检查构建 API 与 Migrator 镜像，并在两种镜像内执行 `dotnet --info`；它认证镜像构建与 .NET 运行时可用，不代表 API 已按部署配置启动或已连接数据库。
- 纯 API Resource 另外在镜像内实际迁移并启动 API，验证 liveness、无 SPA 与无 Node；跨服务认证及完整 PostgreSQL 隔离仍由各自独立作业承担，未执行的可选场景另行注明。

## 业务维护 Job

框架的调度循环测试见[覆盖分工](../framework/quality-assurance.md#定时任务的覆盖分工)。模板只验证业务职责：清理汇总的失败/未解析数据库传播放无宿主单测；SQL 翻译、全局过滤器、共享租户与真实 DI 接线放现有 PostgreSQL 集成测试类。

测试写法见生成项目 `testing.md` §2.3；默认测试工厂仍启动调度器。模板当前的截止契约：通知读/未读分别按保留期清理，`CreationTime < cutoff`（等于保留），且覆盖宿主和共享租户；会话是 `LastSeenTime <= cutoff`（等于删除），同时核对领域 `IsExpired`。断言按本用例标识筛选。

不为每个 Job 新建容器、独立场景或协议 E2E，不以有 HTTP 集成测试为由删除上述边界。代表性生成覆盖 LocalIdentity 与 RemoteTokenAuth 通知、LocalIdentity 无通知侧；全集 CI 继续覆盖所有适用形态。新用例首先解决覆盖缺口，耗时同时披露入口与方法体，不把增加测试宣称为提速。

## 源码预检、CI 计划与局部 PR

源码预检、CI 接替、docs-only 例外、同候选输入计划与回执的唯一规则见[CI 质量计划与放行](../framework/ci-release-gates.md#同候选输入计划)。`template/` 下的文档和 Skill 属于生成载荷，须验证全部有效形态的实际文档契约；Spartan 登记表额外触发前端依赖闸门。文档与局部源码同改叠加文档责任，保留已证明的场景与阶段选择。

## 模板包与来源标记

模板以 `Leistd.Templates` 包分发，打包项目是 `template-package/Leistd.Templates.csproj`，发布规则见[模板版本与发布](./versioning.md)。

- **来源标记** `template/.leistd/template.json` 是模板载荷里的普通文件，由 `dotnet new` 的符号替换写入：
  - 字段：`package`（`id`、`version`、`sourceSha`）、`sdkVersion`、`name`（`-n`）、`parameters`（全部 `parameter` 符号的取值，布尔为 JSON 布尔）、`userSecretsIds`（各项目文件相对路径 → 实际生成的 GUID，与 csproj 引用同一个 `guids` 符号）。
  - 版本与源提交是 `template.json` 的两个 constant 符号（`TemplatePackageVersion`、`TemplateSourceSha`），源码里保留占位 `0.0.0-source` 与全零 SHA，打包时写入本次版本与源提交；SDK 由 bind 符号 `host:dotnet-cli-version` 取得。
  - 每个参数在标记里有对应的 `Marker<参数名>` 派生符号（布尔取小写）；新增参数时同时加派生符号与标记字段，生成作业逐形态核对标记的参数集合与取值，漏加即失败。
- **形态断言**：`test-template-generation.py` 在每个形态上解析标记并核对身份、名称、原始参数取值、UserSecretsId 与 SDK；比较产物字节（角色等价、Ci 变体、形态摘要）时把标记的 GUID 与 `parameters` 归一化，原始输入由逐项核对承担。矩阵的 `Assert-ScenarioShape` 把标记并入每个场景的 Present 与 RequiredTokens，`Assert-ScenarioMarker` 再逐项核对。
- **重建确定性**：同一模板版本、相同输入重建的产物，把 UserSecretsId 换回标记记录的值后与原产物零差异；由模板包验证的重建零差异测试承担，同步时不再重复检测。`template/scripts/template-marker.ps1`（随生成项目分发）提供读取标记、按标记重建（隔离模板目录）与目录比较。
- **模板包验证** `pwsh template-package/test-template-package.ps1`：
  - 打包（或检查给定 nupkg），核对包内文件集合等于 `git ls-files template`、包内 `template.json` 只改了两个身份符号。
  - 装进隔离模板目录后在仓库之外生成 `identity-all-features` 与 `resource-capabilities-03`，核对标记（含改动标记、缺少标记的反例），按标记重建并要求零差异（反例：不归一化时差异恰好是 UserSecretsId 所在文件，改动任一文件被检出）。
  - CI 在模板生成对照片里运行它；发布时加 `-NuGetOrgRestore`。首个模板版本只验收这条本地 nupkg 链路，不提前公开发布。
  - 脚本开头先跑 nuget.org 还原重试分类器的夹具（NU1102/NU1103 指向默认版本与 NU1301 重试，NU1101、非默认版本、非 Leistd 包、混合与无错误码失败）。
- **三方同步** `template/scripts/sync-template.ps1`（随生成项目分发，用法由项目 Skill 的“同步模板”意图承载）：
  - 按标记在隔离模板目录分别生成旧版基线与新版目标，新版不接受标记里的参数或取值时指向该版本 Release 失败。
  - 基线与目标记成项目仓库里两个不挂分支的提交，由 `git cherry-pick --no-commit` 合并进工作区与暂存区，文本、二进制、删除/修改与改名（含只改大小写）都按 git 的合并规则处理，冲突即 git 的未合并路径。git 合并会覆盖被忽略的本地文件，所以目标新增的路径上已有被忽略的文件时在合并前失败。依赖清单合并后重新生成 npm 锁文件。
  - 无冲突退出 0 并写目标标记；有冲突退出 2，目标标记暂存在 `.leistd/` 下的 template.pending.json，没有未合并路径、改动的文件里也没有冲突标记时 `-Complete` 才写入。
  - 无标记的存量项目用 `-Adopt` 从某个提交的模板源码一次性接入，基线须与项目生成那次提交（`-BaselineCommit`，缺省为唯一根提交）一致（差异逐项确认），项目改过的规范基线（生成项目的 docs/standards）迁到 docs/project 下同名文件，只写目标包版本的标记。
- **升级闸门** `pwsh template-package/test-template-upgrade.ps1 -PreviousVersion <上一版> -CandidatePackage <候选 nupkg>`：从第二个模板版本起是模板发布的前提，发布时以 verify Full 运行（见[模板版本与发布](./versioning.md#验证与推送)）；每个工作日的定时检查另以 verify Fast 对 develop 运行，提前暴露问题。
  - 上一版在仓库之外用旧版支持的固定参数生成 `identity-all-features` 与 `resource-capabilities-03`，提交项目定制（新增 npm 依赖，纯 API 为 NuGet 依赖；一处源码修改；替换一个图片，纯 API 没有图片时不适用），定制只放在上一版与候选之间稳定的位置。
  - 再用生成项目自带的同步脚本同步到候选，三类分开验收：无冲突自动合并、与候选重建的差异恰好是定制文件、verify 通过；在候选改动的同一行另做修改时退出 2、该文件是唯一的未合并路径且保留双方内容、标记未更新，未解决或只 `git add` 而留着冲突标记时 `-Complete` 被拒绝；按候选一侧解决并 `git add` 后 `-Complete`、verify 通过。
  - `-LocalFeedPath` 给出候选 Framework 包源时 verify 只用这批包。
- **同步本地验收** `pwsh template-package/test-template-sync.ps1`：把 `template/` 副本打成 0.1.0、0.1.1（改一行、换图片、删文件、加文档、改依赖清单与锁文件）、0.1.2（只改文件名大小写）与 0.2.0（参数改名）几个本地包，不改动模板源码；跑升级闸门，再跑诊断反例（工作区不干净、缺少标记、源码生成、参数不兼容、已是目标版本、没有待完成同步时的 `-Complete`、`-ProjectRoot` 不是工作树根目录）、二进制与删除/修改冲突在 git 里的解决与 `-Complete`、新增路径上有被忽略的本地文件、只改大小写的改名，以及从首个模板包之前的真实提交存量接入、再同步到下一版。改同步脚本、标记库或闸门时运行，verify 缺省 `-Fast`。
- **SDK**：模板不带 `global.json`，生成项目用任意 .NET 10 SDK 即可还原和构建，实际使用的 SDK 记录在标记里。仓库内生成到 `.tmp/` 下的项目会继承仓库根 `global.json`，与真实用户不同；模板包验证因此在仓库之外生成。

## 前端依赖维护

默认与本地化载荷的 Angular 运行时、CDK、编译器和构建工具须按官方 peer 范围配套更新，并同时更新两套锁文件。先在隔离副本验证安装、生产依赖审计、lint、构建与真实浏览器测试，再同步依赖文件；完整条件矩阵由 CI 执行，不能因依赖改动免除。不得用 `--force`、`--legacy-peer-deps` 或降低审计阈值绕过依赖冲突与安全门禁。

两套清单的 `dependencies` 与 `devDependencies` 按 npm 的顺序排列，由前端依赖闸门运行 `node scripts/check-frontend-dependency-order.mjs` 检查。这样 npm 添加依赖时只插入新条目，避免重排旧条目与模板升级发生冲突。

本仓和生成项目的 GitHub CI、GitLab CI 与本地验证共用前端的 `node scripts/audit-dependencies.mjs`。脚本读取 `npm audit --json --omit=dev --package-lock-only` 的报告。生产依赖的 high/critical 公告在 `fixAvailable` 为 `true`，或建议版本大于等于建议包在锁文件中的版本时阻断。暂无修复版本或建议降级时输出公告编号、包名和受影响区间。GitHub 使用工作流警告，其他环境打印警告。查询或解析报告失败会阻断，只有查询遇到网络错误才有限重试。生成项目的 `verify` 不含审计，CI 只在前端锁文件变化、定时和手动时运行；本仓同理：模板发布放行（stable）必须审计，PR 与 develop 只在依赖闭包或审计输入有改动时审计，依赖未变时新出的公告由每个工作日的定时检查发现（触发规则与覆盖核对见 [CI 与发布闸门](../framework/ci-release-gates.md)）。生产审计通过不代表工具链或部署产物没有漏洞。

开发工具链和生产依赖中暂无修复版本的公告须逐条记下：哪个工具引入、用途、相关输入能否到达、为何暂时接受、何时复查。"没有可达路径"与"没有兼容修复"是两种理由，分开写；没有修复不能单独证明不可达，dev 标记也不等于安全。2026-12-29 两套锁文件的生产依赖审计均为零。以下公告来自开发工具，按相同的引入路径和处理方式合并列出。仓库文件、生成器参数和依赖元数据都可能成为工具输入，审查外部贡献时也要检查这些输入。

| 依赖与公告 | 引入路径与输入 | 暂时接受的理由与复查时机 |
| --- | --- | --- |
| `css-what` 6.2.2（[GHSA-4x64-245j-54h4](https://github.com/advisories/GHSA-4x64-245j-54h4)、[GHSA-2xp8-p559-r942](https://github.com/advisories/GHSA-2xp8-p559-r942)、[GHSA-9j36-46c5-8qff](https://github.com/advisories/GHSA-9j36-46c5-8qff)） | Spartan CLI → `node-html-parser` → `css-select`。组件迁移解析项目模板，复杂选择器可耗尽栈，含结构分隔符的选择器可能改变匹配范围 | 迁移使用工具内的选择器，未接收业务请求中的选择器。`css-select` 5 限定 6.x，待解析链支持 8.1.0 以上时复查 |
| `domutils` 3.2.2（[GHSA-42h4-gpjh-8xhf](https://github.com/advisories/GHSA-42h4-gpjh-8xhf)、[GHSA-qx47-vpjg-465w](https://github.com/advisories/GHSA-qx47-vpjg-465w)、[GHSA-f3vc-4w2g-4762](https://github.com/advisories/GHSA-f3vc-4w2g-4762)、[GHSA-5pwf-qwq7-cwxj](https://github.com/advisories/GHSA-5pwf-qwq7-cwxj)、[GHSA-pvqx-4ghw-x6gp](https://github.com/advisories/GHSA-pvqx-4ghw-x6gp)、[GHSA-67qx-9g9r-35qr](https://github.com/advisories/GHSA-67qx-9g9r-35qr)） | 同一 HTML 解析链。深层或宽树可耗尽栈或占用大量 CPU，嵌套 feed 可放大结果集 | 组件迁移只处理项目 HTML，不解析外部 feed。恶意模板仍可能中断迁移。`css-select` 5 限定 3.x，待支持 4.1.0 以上时复查 |
| `minimatch` 9.0.9（[GHSA-g3hv-75wg-m249](https://github.com/advisories/GHSA-g3hv-75wg-m249)、[GHSA-c859-jr93-m5j4](https://github.com/advisories/GHSA-c859-jr93-m5j4)） | Spartan CLI → `ts-morph` → `@ts-morph/common`，本地化构建还经 `@jsverse/transloco-optimize` → `glob` 引入。复杂模式可能放大计算量，转义结果可能错配 | 文件匹配范围由项目和工具指定。两条路径均限定 9.x，待父包支持同时修复下列缓存问题的 11.0.10 或更高版本时复查 |
| `minimatch` 11.0.8（[GHSA-3924-r96c-gp9w](https://github.com/advisories/GHSA-3924-r96c-gp9w)） | Spartan CLI 引入的 `nx`、`@nx/devkit` 精确指定，ESLint 也复用该版本。特制模式可能绕过缓存权重限制 | 只在工具进程中匹配项目文件，进程结束即释放缓存。Nx 将 `minimatch` 升至 11.0.10 或更高版本时复查 |
| `glob` 10.5.0（[GHSA-3g3m-2fjr-6pw4](https://github.com/advisories/GHSA-3g3m-2fjr-6pw4)） | 仅本地化构建的 `@jsverse/transloco-optimize`。取消后文件遍历仍可能继续 | 构建只遍历生成的翻译目录，不依赖取消信号限制目录访问。工具限定 10.x，待支持 13.0.7 以上时复查 |
| `semver` 7.5.4（[GHSA-rfgr-cjwv-66j6](https://github.com/advisories/GHSA-rfgr-cjwv-66j6)） | Spartan CLI 生成与健康检查解析项目依赖的版本范围，特制范围可能耗尽 CPU | 清单版本受审查，健康检查也查询注册表，不能排除全部外部输入。CLI 精确指定该版本，待它将 `semver` 升至 7.8.6 或更高版本时复查 |
| `zod` 3.25.76（[GHSA-mrhx-c7xc-m3w5](https://github.com/advisories/GHSA-mrhx-c7xc-m3w5)） | Spartan CLI 校验项目配置和样式映射，超大集合可能耗尽内存 | 输入来自项目文件和 CLI 自带样式，构建不处理用户提交的集合。CLI 限定 3.x，待支持 4.6.6 以上时复查 |

清零方式按本项目的维护取舍：不用 `npm audit fix --force` 降级 Angular/Spartan/Nx，不加未经验证的 `overrides` 强行替换父工具链钉住的版本，优先等上游后配套升级；确需 override 时按上一段的隔离验证执行并写明退出条件。这是控制维护成本的决定，不是 npm 的规定。

`@angular/build` 22.3.2 的 Oxc WASM 绑定在 npm 发布包里要求 `@napi-rs/wasm-runtime` 1.2.7 系列，但绑定使用的 emnapi alpha 超出该系列的 peer 范围。两套清单只对 `@oxc-parser/binding-wasm32-wasi@0.158.0` 指定 runtime 1.2.5，与 [Oxc 该版本的构建配置](https://github.com/oxc-project/oxc/blob/crates_v0.158.0/pnpm-workspace.yaml#L12-L19)一致。Angular 升级后，先在生成副本去掉覆盖，严格 peer 解析和 WASM 加载通过后再移除两套覆盖。

## lint 缓存与失效

默认与本地化载荷的 `npm run lint` 都对原完整范围执行 ESLint、Stylelint 和 Prettier，使用各工具官方的 content cache，保留失败退出码与现有规则。缓存只复用未变文件的有效结果，不改为 Git diff 清单；新增文件仍会发现，配置变化按工具的实际配置/选项重新检查。

缓存位于生成前端的 `.cache/lint/`。每次依赖安装通过 `postinstall` 清掉该目录，覆盖插件更新不一定进入工具缓存键的问题；这是唯一的失效入口，不增加自写缓存键计算器。该路径只存工具结果，不放源码；Git、Prettier 以及模板载荷排除它。显式忽略生命周期脚本安装依赖时，使用者须先删除该目录，不能复用上一套依赖的 lint 结果。

依赖、配置或检查入口变化后，在已建缓存上注入 TS/HTML/CSS/格式违规和新增文件；配置收紧、插件更新后未改源文件的违规也须变红。测试真实 npm 安装生命周期会清缓存，不仅调用一个模拟清理函数。当前 ESLint 未启用跨文件类型检查；将来引入 type-aware 或跨文件规则时，先证明缓存依赖范围完整，否则对该检查重新采用全量执行。

本地同目录反复校验有热缓存收益；矩阵每次生成到新 run 目录，首次执行仍检查全量。不共享缓存目录或假定每片都热命中，不把本地收益乘场景数当作 CI 收益。Playwright 浏览器安装/缓存策略须独立测量，不把下载时间全部当成可省值。

官方依据：[ESLint 缓存](https://eslint.org/docs/latest/use/command-line-interface#--cache)、[Stylelint 缓存](https://stylelint.io/user-guide/cli/#--cache)、[Prettier 缓存与插件限制](https://prettier.io/docs/cli#--cache)、[Angular 组件测试](https://angular.dev/guide/testing/components-basics)、[Angular test 参数](https://angular.dev/cli/test)、[Playwright CI](https://playwright.dev/docs/ci)。

浏览器认证变更在本地做目标测试与浏览器验证，PR 的增量场景由 PR CI、全部登记场景由合入后的 `full` 档承担。修改令牌寿命、刷新或到期判据时，本地用 `FakeTimeProvider` 或显式时刻在单元、集成测试里验证判据；真实到期边界（`test-template-oidc-e2e.ps1 -IncludeExpiryWait`）由 `full` 档承担，PR CI 默认省略真实到期等待，PR 成功不代表到期边界已验证，合入后须核对 full 的结果。真实官方处理器、Cookie 解保护、服务端票据删除、并发刷新、资源归属与可编译变异的边界见[浏览器认证维护规则](browser-authentication.md)。
