# 服务访问清单：声明式登记服务 API、机器客户端与授权

状态：方案已审（第 3 轮通过），实施中

- **来源**：下游对 #358 的差异对比 §3（导入导出）。用户 2026-12-05 同意按「一份清单、预演后应用、界面与 DbMigrator 共用、取代 `OAuth:ApiResources`」吸收。
- **一并修复**：差异对比 §1，未授予的交换受众返回 `invalid_target`。
- **范围**：`OpenIddictServer` 形态（Identity）。

## 1. 需求与验收

### 1.1 现状

- 服务 API 可以由部署配置 `OAuth:ApiResources` 在启动时初始登记。
- 机器客户端、授权、交换目标只能在界面上逐个建。新环境冷启动或在环境之间复制，只能手工操作，也无法评审「谁能调谁」。
- 未授予的交换受众由 OpenIddict 原生处理器拒绝，返回 `invalid_request`。RFC 8693 §2.2.2 建议（SHOULD）受众不可接受时返回 `invalid_target`，模板把它定为自己的验收要求。

### 1.2 需求

1. **清单**：一份 JSON，声明服务 API 和内部服务客户端。
   - 服务 API：名称、受众、显示名、所属客户端、可作交换目标、对外开放、停用。
   - 内部客户端：client_id、显示名、可调用 API、是否允许 client_credentials、令牌交换及目标。
   - 不含内置 API，不含合作方客户端，不含密钥。
2. **应用语义**：缺的新建，不一致的对齐到清单的值；目标环境多出来的项只列出，不删除。
   - 新建的客户端当场生成密钥，只输出一次。
   - 开发环境允许清单为客户端写 `secret`，方便本机和 compose 联调，其他环境拒绝。
3. **DbMigrator**：`--service-access <文件>` 默认只预演，打印差异；加 `--apply` 才应用，与迁移的预演/应用习惯一致。
   - 应用前先对齐内置 API，所以空库可以直接应用。
4. **界面**：开放应用页的机器客户端页签提供：
   - 导出：下载当前环境的清单；
   - 导入：上传清单 → 预览差异 → 确认应用 → 展示新建客户端的一次性密钥。
   - 应用属于写操作，要求近期验证（始终要求），并写操作记录。
5. **取代 `OAuth:ApiResources`**：删除这个配置项、它的校验器和启动时的初始登记。
   - 启动时仍对齐内置 API。
   - 旧镜像行（没有目录属性）升级时，所属客户端取行名、可作交换目标为 true，与旧配置不填 `OwnerClientId` 时的默认值一致。
   - 原来显式配置了 `OwnerClientId` 的部署，升级后要用清单对齐一次，写进破坏性变更脚注。
6. **`invalid_target`**：未授予或未登记的交换受众返回 `invalid_target`。移除 OpenIddict 的受众权限处理器，在控制器的交换分支里按客户端的 `aud:` 权限和目录判定，判定只做一次。

### 1.3 验收（Given / When / Then）

1. **预演**
   - Given 空库与一份清单（两个 API、两个内部客户端，含授权与交换目标），When `DbMigrator --service-access manifest.json`，Then 打印将新建的项，库不变。
   - When 加 `--apply`，Then 全部建好；新客户端的密钥各打印一次；客户端能用 client_credentials 取到对应 `aud` 的令牌。
2. **幂等与对齐**
   - When 同一份清单再应用一次，Then 预演显示无变化，应用后也无变化，密钥不变。
   - When 改清单里某客户端的授权或某 API 的所属客户端后再应用，Then 只对齐这些项。
   - Given 目标环境有清单外的客户端，Then 预演里列为多出项，应用后仍在。
3. **导出往返**：When 从环境 A 导出、导入环境 B，Then 预览列出差异；应用后两边的 API、客户端、授权一致（密钥除外）。
4. **校验**：清单违反规则时整份拒绝，不做部分应用，错误码与界面编辑一致。规则包括：
   - 合作方限制、交换目标须在可调用 API 内、所属客户端必须是内部客户端、受众唯一、名称不能含 `/`、引用内置 API 的名称合法。
   - 非开发环境出现 `secret`。
5. **界面**：导出得到 JSON 文件；导入先展示预览（新建、对齐、多出三类）。确认后：
   - 要求近期验证；
   - 新建客户端的密钥在对话框里只显示一次；
   - 操作记录里有「导入服务访问清单」，不含密钥。
6. **取代配置**
   - Given 旧部署有 `OAuth:ApiResources` 镜像出的行，When 升级后启动，Then 行补齐为默认属性，原有授权与交换照旧（所属客户端为同名客户端时）。
   - 配置项已删除；生成项目的 `appsettings`、compose、部署文档里都不再出现它。
7. **`invalid_target`**：When 客户端请求未被授予或未登记的受众，Then 返回 `invalid_target`；已授予但已停用、或 scope 与受众不匹配，仍返回 `invalid_target`。

## 2. 设计

### 2.1 清单格式

```json
{
  "version": 1,
  "serviceApis": [
    { "name": "orders.read", "audience": "https://orders.internal", "displayName": "Orders",
      "ownerClientId": "orders-service", "exchangeTarget": true, "external": false, "disabled": false }
  ],
  "serviceClients": [
    { "clientId": "orders-service", "displayName": "Orders", "scopes": ["orders.read"],
      "clientCredentials": true, "tokenExchange": false, "exchangeTargets": [] }
  ]
}
```

- 字段与界面 DTO 同名。
- 导出按名称排序，便于在代码库里比对差异。
- 开发环境下客户端可以多一个 `secret` 字段。

### 2.2 应用实现

- 新增 `ServiceAccessManifestApplier`（Application 层），界面与 DbMigrator 共用。
  - `PreviewAsync(manifest)`：返回新建、对齐（字段级差异）、多出三类。
  - `ApplyAsync(manifest)`：在一个工作单元里按「先 API、后客户端」的顺序写入，返回新建客户端的一次性密钥。
  - 校验复用 `ServiceApiRules`、`ServiceClientDirectory` 的规则：整份先校验，任何一项不通过就全部拒绝。
  - 一个 API 的所属客户端在同一份清单里新建时，按「先客户端、后 API 归属」的顺序处理，实施时确认最简顺序。
- 界面接口（权限 `ServiceAccess`，写入要求近期验证、记操作记录）：
  - `GET /api/v1/open-applications/service-access/export`
  - `POST /api/v1/open-applications/service-access/preview`
  - `POST /api/v1/open-applications/service-access/import`
- DbMigrator：新增 `ServiceAccessManifestRunner`，参数 `--service-access <文件>` 加可选的 `--apply`；先对齐内置 API，再预演或应用；密钥打印到标准输出，只打印一次。

### 2.3 取代 `OAuth:ApiResources`

- 删除：
  - `OAuthResourceOptions.ApiResources`、`OAuthApiResource` 和对应的校验规则；
  - `SystemInitializer` 的初始登记；
  - compose 与部署文档里的示例。
- 保留：
  - 内置 API 对齐；
  - 旧行升级，改为按默认值补齐，不再读配置。
- 文档：在 `docs/deploy/configuration.md` 和 `service-invocation.md` 里说明改用清单，给出清单示例和 DbMigrator 用法。
- 跨服务 e2e 脚本和集成测试里依赖 `OAuth:ApiResources` 的地方，改为通过清单或接口建好数据。

### 2.4 `invalid_target`

- 用 `RemoveEventHandler` 移除 `Exchange.ValidateAudiencePermissions`，与已经移除的另外两个处理器写法一致。
- 控制器的常规交换分支在已有的目标判定前，先核对客户端持有对应的 `aud:` 权限，不满足返回 `invalid_target`。
- 现有 `unknown-audience` 用例的断言改回 `invalid_target`。

### 2.5 前端

- 机器客户端页签工具栏增加「导出」「导入」。窄屏时，这两项与刷新一起收进「更多」菜单。
- 导入对话框分三步：选文件 → 预览 → 确认应用。预览按三类列出，对齐项展示字段差异。
- 确认应用经 `injectReauthentication` 处理近期验证；应用成功后，把新建客户端的密钥逐个交给 `secret-reveal-dialog` 显示。
- Mock 与中英文案。

### 2.6 不做

- 自动删除清单外的项。
- 合作方客户端进清单。
- 在清单里管理生产环境的密钥。


## 2.7 审查后的补充（第 1 轮，覆盖前文冲突处）

**DbMigrator 的顺序与只读预演**
- 预演只读：
  - OIDC 表还不存在（库没有迁移）时，按「空目录 + 内置定义」计算差异；
  - 已迁移但缺内置行时，内置行算作待新建，不写库。
- 应用顺序：
  1. 先执行现有的 schema 迁移（`DatabaseMigrationRunner`）；
  2. 再对齐内置 API。把固定 scope 定义与对齐逻辑抽成可复用的 `BuiltInScopeAligner`，`SystemInitializer` 与 Migrator 共用，不调用会建管理员和租户的整个初始化器；
  3. 最后整份校验并在一个事务里应用清单。
- schema 迁移与清单数据是两个事务边界。
- 计划补充：`DbMigrator/Program.cs` 的参数与分派，`DbMigrator/DependencyInjection.cs` 注册 OpenIddict Core/EF 与相关 Options（控制库连接沿用 API 的配置）。
- 验收分别覆盖：未迁移库的预演、已迁移但无内置行的预演、冷库应用。

**原子性**
- OpenIddict 的 EF 存储直接使用 `OpenIddictDbContext`，不在 Leistd 工作单元里。应用清单时在 `OpenIddictDbContext` 上显式开启数据库事务，scope 与 application 的全部写入都在其中，提交成功后才交出一次性密钥。
- 顺序：
  1. 按「当前目录 + 清单」合并后的结果整份校验；
  2. 事务内先创建清单里新增的客户端记录（不带授权）；
  3. 再写 API（这时所属客户端已存在）；
  4. 最后把客户端的授权写成最终值。
- 界面入口在调用前做一次近期验证，成功后记一条操作记录。DbMigrator 不需要近期验证。
- 真实 PostgreSQL 用例：让第二类写入失败，断言第一类写入也没有留下。

**交换受众判定不全局移除**
- 用现有「替换处理器」的写法包一层 `ValidateAudiencePermissions`：
  - 常规交换（不带工作区参数）跳过，由控制器检查客户端的 `aud:` 权限，不满足返回 `invalid_target`；
  - 其余请求（含工作区交换）照常委托给官方处理器。
- 未知或未授权的 scope 仍由原生管线先拒绝。§1.3.7 的「scope 与受众不匹配」指已登记、已授权的 scope 与目标不匹配。
- 验收分别覆盖：未登记的受众、已登记但未授予、停用或不匹配；保留工作区的拒绝用例；更新 `source-resource-as-target` 的旧断言。

**对齐范围与导出往返**
- API 按 `name` 定位，客户端按 `clientId` 定位。
- 受众不可修改：同名 API 的受众与库里不一致时，整份清单报冲突。
- 往返只比较清单覆盖的项，清单之外的项保留不动。
- 清单是声明的目标状态，不是交互式编辑，所以应用时允许授予已停用或已不可作交换目标的 API：只要该 API 在目录或清单里存在，就能如实重建源环境的状态。这一点写进预演与往返的验收。

**旧镜像行的默认归属（更正 §1.2 第 5 条）**
- 旧配置的行名是 `Scope ?? Name`，资源（受众）是 `Name`，默认所属客户端是 `OwnerClientId ?? Name`。
- 补齐旧行时，所属客户端取该行保存的资源值（即原配置的 `Name`），不取行名。已带目录属性的行与标准 scope 不动。
- 映射说明写进升级文档：`name = Scope ?? Name`，`audience = Name`，`ownerClientId = OwnerClientId ?? Name`。显式配置过 `OwnerClientId` 的部署，在首次切换前应用一次清单。
- 验收补一条：`Scope != Name` 且没有显式 owner 的旧行，原客户端的交换仍然成功。
- 删除旧数组的校验，保留 `OAuth:Resource` 非空校验。

**整份校验的冲突项**（任何一项都拒绝整份）
- 名称是标准 scope 或内置 API；受众重名；
- `clientId` 已被普通应用或合作方客户端占用；
- 清单要关闭对外开放，但仍有合作方持有该 API 的授权；
- 其余规则同界面编辑。

**开发环境密钥**
- 是否为开发环境，按执行方的宿主环境判断：API 看 API 的，DbMigrator 看 DbMigrator 的。
- `secret` 只用于新建客户端，已存在的客户端保持原密钥。
- 导出、预览差异、操作记录都不含密钥。
- 主 Compose 默认是 Production。开发联调时，为执行清单的 Migrator 设置 Development 并挂载文件，或者把生成的一次性密钥交给调用方；两种用法都写进文档。
- 验收：生产环境拒绝 `secret`；开发环境应用后重跑，密钥不变；服务端操作记录有对应记录。

**取代配置的消费方（点名）**
- 配置与部署：`Api/appsettings.json` 里的数组及 Resource 的注释、`deploy/.env.example`、`deploy/docker-compose.yml`。
- 文档：`template/backend/README.md`、`docs/template/browser-authentication.md`。
- 模板配置：`.template.config/template.json` 的删除项与新文件裁剪。
- 跨服务 e2e：`scripts/test-template-oidc-e2e.ps1` 在取令牌之前，先通过清单准备好 API 目录、所属客户端与授权。
- 测试：
  - 更新 `ServiceAccessTests`、`TenantOidcFlowTests`、`ServiceRegistrationTests`、`OAuthResourceOptionsValidatorTests` 的夹具与断言；
  - `scripts/test-template-generation.py` 中命中旧键的那组，原是合成的 Options 解析自测，随之调整。
- 升级说明写清实际命令、运行顺序与主 Compose 的用法，覆盖全新部署与旧库升级两种情况。

## 2.8 审查后的补充（第 2 轮）

**旧镜像行在 Migrator 里也能被接管**
- 旧镜像识别（scope 行存在、但没有目录属性）抽成共用逻辑，API 启动和 Migrator 都用。
- 预演：只读，把清单里同名的旧行显示为「对齐」，不显示为「新建」。
- 应用：在事务里更新原行，补齐目录属性并写入清单的值。
- 验收：新版 API 启动前，先用 CLI 对带显式 owner 的旧镜像行预演、再应用，之后原客户端的交换仍然成功。

**事务接线的分层**
- Infrastructure 提供一个共用的事务执行入口（在 `OpenIddictDbContext` 上开事务，执行回调后提交）。
- Application 的 `ServiceAccessManifestApplier` 只负责清单规则和编排，经抽象调用这个入口。
- API 与 DbMigrator 在同一作用域里使用同一套 OpenIddict 存储。
- §2.7 的真实 PostgreSQL 回滚用例用来验证这项接线。

**跨服务脚本的迁移命令**
- 清单命令走独立的控制库路径执行，不继承脚本里循环设置的 `ConnectionStrings__MigrationTarget`（那个只迁业务 schema）。
- 启动依赖服务之前，先断言预期的目录与授权已经就位。

## 3. 实施计划

1. 清单模型、`ServiceAccessManifestApplier`（预演、应用、整份校验）。
2. 接口与 DbMigrator 运行器；操作记录动作码 `service-access.imported`（宿主侧）与中英句子。
3. 取代 `OAuth:ApiResources`：删除配置与登记，旧行按默认值升级；同步文档、compose、e2e 脚本和测试夹具。
4. `invalid_target`：替换受众权限处理器，常规交换由控制器判定，工作区等其余请求继续委托官方处理器；调整断言。
5. 前端：导出、导入对话框、Mock、中英文案。
6. 测试：
   - 单测：差异计算与整份校验。
   - 集成测试：验收 1–4、6、7；DbMigrator 运行器的预演与应用。
   - 前端 spec：导入三步、密钥只显示一次、近期验证与重发。
7. 生成与验证：`identity`、`identity-workspace`、`identity-all-features` 生成、构建、测试；`standalone`、`resource` 确认相关代码已裁掉；`-Tier full -GenerateOnly`；本机有头闭环。
8. 提交：破坏性变更（取代 `OAuth:ApiResources`）标 `!`，并带 `BREAKING CHANGE:` 脚注；按新的版本规则只升次版本。

## 4. 验证

- `identity-all-features`：Release 构建（警告即错误）0 错误；单测 416/416（新增 `ServiceAccessManifestPlanTests` 覆盖差异计算、旧行对齐与 15 种整份拒绝）；集成测试全量 898 条：897 通过，`ApiExceptionMappingsTests` 因未登记新错误码类失败，补登记后该类与 CLI 用例重跑 42/42 通过。
  - 新增 `ServiceAccessManifestTests`（预演与幂等、只对齐改动项与保留多出项、导出往返含停用授予、四类整份拒绝且不部分应用、超窗确认身份与不含密钥的操作记录、真实 PostgreSQL 触发器让写 API 失败后客户端记录一并回滚）。
  - 新增 `ServiceAccessManifestCommandTests`（真实 CLI：未迁移库与已迁移无内置行库只读预演、冷库应用后取到令牌与重跑无变化、带显式 owner 的旧镜像行由 CLI 接管后原客户端交换成功、开发环境 `secret` 与非开发环境拒绝）。
  - 改写 `ServiceAccessTests` 的旧行升级（`Scope != Name`、无显式 owner，原客户端交换成功）与冷启动；`TenantOidcFlowTests` 改为经清单登记，`unknown-audience`、`source-resource-as-target` 断言 `invalid_target`。
- `identity`（无本地化、无外部登录）：Release 构建 0 错误；单测 388/388；受影响集成测试（清单、OIDC 流程、错误码映射、会话绑定）82/82。`!ExternalLogin` 原先整目录排除 `Domain/Auth/Abstractions/**`，已收窄为只排除 `ExternalUserInfo.cs`。
- 前端：`identity-all-features` 全量 183 个文件 2115 条通过；`identity-all-features` 与 `identity` 受影响 spec 各 15 个文件 130 条通过；两个场景 `npm run lint` 与 `tsc`（app、spec）通过。
- `resource`、`standalone`：Release 构建 0 错误，生成结果不含清单相关的类型、控制器、文件与 `ApiResources`。
- 跨服务 e2e 的清单步骤按脚本原文演练：同一份清单 JSON 与同一个 Migrator 对临时 PostgreSQL 依次预演（未迁移）、应用、取密钥（正则与脚本相同）、再预演为「无变化」。整个 e2e 脚本未运行。
- 静态闸门 52/52；读取成本各场景未变（本轮改的文档不在计量范围内）。
- 代码审查第 2 轮（6 项）：
  - Migrator 应用前只对齐固定 scope（`AlignFixedScopesAsync`），清单提到的旧镜像行留给事务内的 `UpdateApis` 接管；API 启动仍补齐全部旧行。新增 CLI 用例：清单被拒绝后，提到与未提到的旧行属性都不变、客户端未建。
  - 快照记录库里是否缺内置行，缺时预演把它列为待新建（不进写入计划），清单仍可引用；CLI 用例补「只有内置行待建」不算无变化。
  - 前端导入成功后按响应的 `clientId`/`clientSecret` 建密钥队列，显示名按不区分大小写的属性名从文件里查，查不到回落到 Client ID；spec 补大小写不同的手写清单。
  - `OAuth:Resource` 两个宿主都只来自 appsettings 默认值，不加部署变量；配置参考写明改过时给 Migrator 传同值（`-e OAuth__Resource=…`）。部署示例清单改为只引用已声明的 API；升级映射统一为 `name = Scope ?? Name`、`audience = Name`、`ownerClientId = OwnerClientId ?? Name`，提交脚注同步。
  - `identity-all-features`：Release 构建 0 警告 0 错误；单测 411/411；集成测试全量 883/883；受影响前端 spec 12 个文件 102 条、`npm run lint` 通过。
