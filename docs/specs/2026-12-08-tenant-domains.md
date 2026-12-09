# 租户站点域名与登录邮箱域名

- 状态：已完成
- 风险档：高（框架租户存储与解析链、新增匿名端点、模板控制库迁移、登录页流程）
- 来源：下游业务线 2026-12-08 反馈（品牌中心简化规格 R4d）：站点域名的入口与证书本由运维配置，DNS TXT 证明只增加沟通与维护负担，清掉 TXT 记录还会让生产门户不可用；业务已裁决去掉证明。建议模板吸收「租户站点域名（宿主管理、全局唯一、按 Host 解析租户）」与「登录邮箱域名可共用」的语义。用户裁决：两者都吸收，一个 PR 交付。

## 1. 需求

现状：

- 框架按 Host 解析租户只有 `DomainFormat`（`{0}.example.com`，子域名段即租户名）。自定义域名（如 `portal.customer.com` 对应租户 `acme`）无法表达，下游各自建表、写解析贡献者。
- 登录页确定租户靠：宿主探测 `by-host`、本机记住的租户、手填租户名。用户只知道自己的邮箱时，要先问管理员租户名。

两个概念的语义不同，规格与界面都要写明：

| | 站点域名（site host） | 登录邮箱域名（login email domain） |
|---|---|---|
| 作用 | 请求 Host 等于它时，直接确定租户 | 登录页按用户输入邮箱的域名段推荐租户 |
| 唯一性 | 全平台唯一，重名 409 | 可多租户共用（集团多实体共用企业邮箱），命中多个让用户选 |
| 权威性 | 权威：与 `DomainFormat` 同级，匿名请求不能被请求头改写 | 只是提示：用户仍可改，服务端以最终提交的租户为准 |
| 谁登记 | 宿主管理员（编辑租户），不做 DNS 证明 | 宿主管理员（编辑租户） |

### 1.1 验收

站点域名：

- Given 宿主编辑租户 A 登记站点域名 `portal.a.test`，When 匿名请求 Host 为 `portal.a.test`（大小写、尾点不敏感），Then 解析为租户 A；`by-host` 返回 `decision=tenant`，登录页锁定租户 A。
- Given 租户 B 已登记 `portal.a.test`，When 宿主给 A 登记同名，Then 409 `Tenant:SiteHostTaken`，对话框在该字段下显示错误，不保存任何改动。
- Given 站点域名格式非法（带端口、路径、通配符、IP、超长），Then 400 `Tenant:SiteHostInvalid`。
- Given 租户 A 停用，When 访问其站点域名，Then 与 `DomainFormat` 命中停用租户一致（匿名 404 `Tenant:NotFound`）。
- Given 租户 A 被删除，Then 其站点域名释放，可登记给其他租户。
- Given 已认证请求，Then 租户仍由 claim 定案，站点域名不参与（链顺序同 `Domain`）。

登录邮箱域名：

- Given 租户 A、B 都登记 `corp.test`，When 登录页（租户未被 Host 锁定）用户输入 `alice@corp.test` 离开用户名框，Then 出现租户选择，列出 A、B，不预选；选定前「登录」不可提交（提示先选租户）。
- Given 只有租户 A 登记 `corp.test`，Then 自动选中 A，租户行显示 A，用户仍可点「切换租户」改。
- Given 无租户登记该域名，或用户名不含 `@`，Then 不改变当前租户（本机记住或手填的保持不变）。
- Given 登录页租户已被 Host 锁定（站点域名或 `DomainFormat` 命中），Then 不发起邮箱域名查询。
- Given 匿名查询端点，Then 只收域名段（POST body，不收完整邮箱）、只查域名映射不查用户表；命中 0/1/多个都是 200、同一形状；只返回启用租户的名称与显示名。
- Given 同一租户重复登记同一邮箱域名，Then 去重保存（不报错）。

管理界面：

- 编辑与新建租户对话框新增「登录邮箱域名」「站点域名」两组，形态相同：输入框 +「添加」+ 已添加项徽章（可移除），随租户一起保存；说明行分别写明「可多个租户共用，用于登录页推荐租户」「全平台唯一，按访问主机名确定租户；需运维配好入口与证书」。
- 租户详情抽屉「身份」节显示两组（无则显示「未设置」）。

## 2. 方案

### 2.1 框架存储

- 新实体 `TenantDomainRecord`（控制库，与 `TenantRecord` 同上下文，`ConfigureMultiTenancy()` 一并映射）：`Id`、`TenantId`、`Kind`（`TenantDomainKind.SiteHost = 1`、`LoginEmailDomain = 2`）、`Name`（规范化后，≤253）。
  - 三条具名索引（同列索引必须具名，否则 EF 合并成一条）：`IX_TenantDomainRecord_SiteHost` 唯一 `(Kind, Name)`，过滤 `"Kind" = 1`（`Kind` 按整数映射，过滤式与之一致）；`IX_TenantDomainRecord_Lookup` 普通 `(Kind, Name)` 供两类查询；`IX_TenantDomainRecord_Tenant` 唯一 `(TenantId, Kind, Name)`。关系型测试验证站点域名跨租户冲突、邮箱域名跨租户可共用。
  - 不带审计、启停与软删除：移除即删行。租户软删除与域名行物理删除在同一次控制库保存中完成，站点域名随之释放。
- 规范化唯一入口 `TenantDomainNames.Normalize(string)`（Core），沿用 `DomainFormat` 校验的 ASCII/punycode 契约：去空白、去尾点、经 `IdnMapping` 转 ASCII、转小写，再逐标签校验（字母数字连字符、不以连字符首尾、≤63）、总长 ≤253、至少两段、拒绝 IP；无效返回 `null`。`MultiTenancyOptionsValidator` 的标签规则抽到同一处共用。管理写入、Host 解析、邮箱发现三处取同一规范化值。
- 不改现有公共接口（`ITenantStore`、`ITenantManager`、`TenantConfiguration` 签名不变，下游实现与测试替身无需迁移，非破坏性）。新增：
  - `ITenantDomainStore`（Core，EF 实现 `EfCoreTenantDomainStore`）：`FindTenantIdBySiteHostAsync(host)`（不过滤停用，停用由中间件统一 404）；`FindTenantsByLoginEmailDomainAsync(domain)`（只含启用、未删除，返回名称与显示名）；`GetAsync(IReadOnlyCollection<Guid> tenantIds)` 批量取两类清单。与 `FindAsync` 一样不缓存（停用、移除即时生效），每次一条走索引的查询。
  - `ITenantDomainManager`（EF 实现）：`ReplaceAsync(tenantId, kind, names)` 整组替换（规范化、去重、校验）；站点域名被他租户占用抛 `DuplicateTenantSiteHostException`（`Tenant:SiteHostTaken`，数据 `Host`）→ 409；并发插入撞唯一索引时按现有 `DuplicateTenantNameException` 的复查写法同样映射。
  - EF 消费方须为控制库新增迁移；随包文档写明。
  - 域名能力是可选能力：两个接口由 EF 注册（`AddTenantManagementEntityFrameworkCore` 一类入口）接入，自定义存储的宿主显式注册才有。未注册时：`SiteHost` 贡献者直接跳过，解析链照旧；发现端点返回空列表；管理读写照旧可用，输出两组为空数组，输入两组为 `null` 时忽略，非 `null` 时返回 400 `Tenant:DomainsNotSupported`。现有「只注册六个契约」的自定义存储注册测试继续通过即为非破坏的证据。
- 管理服务的读写合同：
  - 分页按本页租户 Id 批量取两类清单，详情与写入响应复用单租户回读；输出 DTO 总带两组（无则空数组）。
  - 创建在控制库登记阶段保存两组，开通失败沿用现有补偿删除。
  - 更新时两组各自判断：省略或 `null` 保留，`[]` 清空，有值整组替换。
  - 原子性：创建的登记阶段与更新都开事务型工作单元（显式 `isTransactional: true`，不依赖宿主默认值），域名管理器与租户管理器共用同一控制库上下文；提交成功后才发 `TenantChangedEvent`。任何一项冲突整体回滚。测试：同时改显示名和站点域名、站点域名撞他租户 → 409，回读显示名与两组域名仍是原值。
  - 模板 `CreateTenantWithAdminInputDto` 已继承基础 DTO，自动带上两组。
- 新错误码：`Tenant:SiteHostTaken`（409）、`Tenant:SiteHostInvalid`、`Tenant:LoginEmailDomainInvalid`（400），`MultiTenancyErrorCodes`、异常映射与 `Resources/{en,zh-CN}.json` 同步。
- 每租户每类最多 20 个（DataAnnotations 在 DTO 入口校验一次）。

### 2.2 框架解析与端点

- 新贡献者 `SiteHostTenantResolveContributor`（名 `SiteHost`），默认链：`CurrentPrincipal → SiteHost → Domain → Header → QueryString`。命中设租户 Id 并 `Handled`；未命中继续（不设 `Handled`）。精确登记优先于格式匹配，所以 `DomainFormat` 受管域内也可登记个别自定义主机。`ValidateResolvedTenant=false` 收窄到只剩主体贡献者的现有逻辑不变。
- `by-host` 改为复用中间件本请求的解析结果（中间件把结论放进 `HttpContext.Items`），不再二次跑链，`tenant`、`host`、`undecided` 三种结论不变；站点域名命中停用租户时中间件照旧匿名 404。
- 新匿名端点 `POST /api/v1/tenants/by-email-domain`，body `{ "domain": "corp.test" }`，返回 `{ "tenants": [{ "name", "displayName" }] }`。
  - 请求体可读时，域名非法或未登记一律返回空列表、200，不做模型校验报错（格式非法与未登记不可区分）。
  - 不查用户表；只返回启用租户；结果按名称排序。
  - 用 POST：域名是用户输入，不进 URL 与访问日志。
  - 不加限流与耗时补齐：泄漏面只是「某域名是否为本平台租户」及其显示名，与 `by-host` 同级；节流沿用文档已写明的部署层做法（多租户组件文档 §解析与校验）。
  - 端点选项 `TenantManagementEndpointOptions` 增加开关 `MapEmailDomainDiscovery`（默认 true），不需要的宿主可关。
- 管理 DTO：`TenantOutputDto`、`CreateTenantInputDto`、`UpdateTenantInputDto` 增加 `SiteHosts`、`LoginEmailDomains`（字符串数组）。
- 文档 `framework/docs/components/multi-tenancy.md`：解析链表加 `SiteHost`；新增「登记站点域名与登录邮箱域名」一节写两者语义差异、不做 DNS 证明的前提（只有宿主能登记，入口与证书由运维控制）；接口参考的「匿名端点只有 by-host」改为两条，并写明 by-email-domain 的泄漏边界。

### 2.3 模板后端

- 控制库新增正式迁移 `AddTenantDomains`（模板已发布，按 `template/backend/README.md` 规则不重建基线），快照同步；Designer 与快照中的 `#if (TenantWorkspace)` 守卫照现有写法。
- 宿主「创建租户并建管理员」输入 `CreateTenantWithAdminInputDto` 透传两组字段。
- 通行密钥：允许来源策略不变（配置来源 + `DomainFormat` 推导的当前租户来源），站点域名不自动加入；WebAuthn 要求登录主机落在 `RelyingPartyId` 之下，不相干的自定义域名本就用不了同一组通行密钥。但可用性要按当前请求判断：`IsAvailable` 增加「当前请求来源在允许来源内」，否则视为不可用——匿名 `security-config` 不显示通行密钥登录，第二步候选不含通行密钥（只剩通行密钥的用户按现有「无可用第二步」处理）。同一 RP 下手工配置的来源沿用现有行为。当前来源取请求的 scheme + Host（普通同源 GET 不依赖 `Origin` 头），与 WebAuthn 允许来源集合比对。集成测试一组同配置正反例：沿用现有 RP 与 `DomainFormat` 测试配置，允许来源与未列入的站点各请求一次 `security-config`，通行密钥可用性不同；未列入站点口令通过后第二步候选不含通行密钥。`template/docs/deploy/configuration.md` 写明：启用自定义站点域名前，只用通行密钥的用户须保留受支持的登录入口或预置其他验证方式。
- 集成测试（`TenancyTests`）：站点域名解析与 by-host、重名 409、非法 400、删除租户释放、停用 404、已认证不受影响；by-email-domain 0/1/多命中同形状、停用租户不返回、非法输入空列表。

### 2.4 模板前端

- `tenant.dto.ts` 加两组字段；`tenant-edit-dialog` 新增两组「域名清单」输入，抽一个本功能内的小组件 `tenant-domain-list`（输入 + 添加 + 徽章列表，回车添加、规范化去重、格式提示），两组复用；409 `Tenant:SiteHostTaken` 显示在站点域名字段下。
- `tenant-detail-sheet` 身份节显示两组。
- 登录页：
  - 仅当 `by-host` 结论为 `undecided`（未锁定）时，用户名框失焦且含 `@` 发 `by-email-domain`（同一域名复用同一次查询状态）；提交口令时若用户名含 `@`，等待同一查询完成再发请求，查询中或多命中未选时拦截（覆盖直接回车、自动填充）；用户改邮箱域名时清掉上一组候选；查询失败按零命中处理，仍可手工切换租户；
  - 1 个：设为当前租户（写进现有内存租户上下文，与手填同一入口；持久化沿用现有时点，首因子通过后记住，第二步刷新可恢复）；
  - 多个：在租户行下方出现租户下拉（`hlm-select`，不预选，`required`），选定后同手填；未选时提交给出字段错误；
  - 0 个：不变。
  - `tenant-interceptor` 对 `by-email-domain` 与 `by-host` 一样不带 `X-Tenant`。
- Mock：租户样本加两组字段并带一组共用邮箱域名样例；创建、更新、发现共用样本与同一替换规则（编辑后能回读、能被发现、能复现 409）；`by-host` 保持 `undecided`（Host 锁定在真实后端验证）。
- 词条：`tenants.*`、`account.login.*` 新增条目（中英与关闭本地化的英文文本）。
- 条件：全部落在现有 `IncludeMultiTenancy` / `LocalIdentity` 条件块内；新文件登记到 `template.json` 对应排除清单。

### 2.5 界面对比页

实施前出改前/改后对比页给用户确认：编辑租户对话框（两组域名）、详情抽屉、登录页（单命中、多命中选择）。

### 2.6 不做

- DNS 证明、有效期与复查；域名停用状态与历史记录（移除即删除）。
- 按公共邮箱清单拦截登记（是否登记由宿主判断）。
- 限流与耗时补齐（见 2.2）。
- 营销站来源等下游业务概念。

## 3. 计划

1. 框架：实体与映射、规范化、存储查询、管理器校验与冲突、错误码与资源、贡献者与默认链、匿名端点、DTO、文档；框架单元与端点测试。
2. 打包到本地源，以 `candidate.json` 注入候选包生成工作区并生成迁移 `AddTenantDomains`（正式版默认依赖由发布流程回写）；模板后端通行密钥可用性与集成测试。
3. 模板前端：DTO、域名清单组件、编辑对话框、详情抽屉、登录页、拦截器、Mock、词条、`template.json`。
4. 验证：框架多租户测试（含关系型索引）；`identity-all-features`（普通控制面迁移快照）、`identity-workspace`（Workspace 快照）、`standalone-capabilities-02`（关多租户的构建与裁剪）、默认 `identity`（关本地化文案）生成、构建、相关测试；存量升级：在已应用旧控制库迁移且已有租户的 PostgreSQL 上施加新迁移，旧租户回读空清单、管理与解析可用；`-Tier full -GenerateOnly` 交叉形态裁剪；静态闸门与读取成本；有头（真实后端）走一遍：登记两组 → Host 访问锁定 → 邮箱单/多命中 → 自定义站点不显示通行密钥。
5. Codex 代码审查，一个 PR 合入，回执下游。

## 4. 结果

- 框架：新增 `TenantDomainKind`、`TenantDomain`、`TenantDomainNames`、`ITenantDomainStore`、`ITenantDomainManager`、`DuplicateTenantSiteHostException`、EF 实现与 `TenantDomainRecord`（三条具名索引）、`SiteHostTenantResolveContributor`、`by-email-domain` 端点与 `MapEmailDomainDiscovery`；现有接口签名不变，域名能力随 `AddMultiTenancyEfCore` 接入。管理写入用 `IsTransactional + requiresNew` 的工作单元，提交后发事件。
- 偏差：批量读取命名 `GetListAsync`（仓库约定）；邮箱发现查询返回 `TenantConfiguration`、由端点投影，未给 `ITenantManagementService` 加成员（避免破坏实现方）；`by-host` 在未挂中间件时才自行跑链；通行密钥当前来源经模板新接口 `IPasskeyRequestOrigin` 由 Api 提供（Infrastructure 无 ASP.NET Core 引用，DbMigrator 依赖它）；详情抽屉域名用纯文本逐行；登录页多命中选择框放在表单首项，多命中未选定时租户行显示「选择租户」。
- 代码审查后补：手填或清除租户退出候选并作废进行中的查询；候选选择与查询写入遵守认证在途锁；提交等待期间离开页面或改了用户名即作废本次提交；前端域名规范化在转码前拒绝 URL 分隔符；Mock 入口先校验数组形状与原始条数。
- 验证：框架多租户测试 502；identity-workspace 单元 411、集成 144、旧控制库升级演练（旧租户回读空清单、登记与解析、站点域名上通行密钥不可用）；identity-all-features 单元 411、集成 61（Tenancy/Passkey/OpenApi/DefaultTenant）；identity（关本地化）383/60；standalone-capabilities-02（关多租户）构建与前端检查；前端登录 89/77、租户与 Mock 目标 spec 通过；`-Tier full -GenerateOnly` 30 个形态通过；静态闸门 52 道通过。关键用例做过变异（通行密钥来源判定、回滚事务、提交等待、迟到结果、页面离开）均变红。
- Codex：方案三轮、代码三轮；最后一项 P3（等待后检查页面已离开）为一行修复，附用例后未再送审。
