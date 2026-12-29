# 开放应用三页签：应用、机器客户端、服务 API

状态：已实施（PR #358 合并，Codex 代码审查通过）

- 来源：下游「服务客户端界面管理」反馈 §2（页面设计）。2026-12-05 用户确认模板实现完整三页签，含服务 API 的界面维护。
- 范围：只涉及 `OpenIddictServer` 形态（Identity）。资源服务与 Standalone 不变，只做生成裁剪检查。
- 依赖版本：OpenIddict 7.10.0（`template/backend/Directory.Packages.props`）。

## 1. 需求与验收

### 1.1 背景

- **页面现状**：开放应用页只有一张表，交互应用和机器客户端（`applicationType=service`）混在一起，靠「应用类型」筛选区分。机器客户端的 `scp:`、`gt:`、`aud:` 原始权限在同一个多选框里手工勾选。
- **服务 API 只在配置里**：资源服务的 scope 与受众只声明在部署配置 `OAuth:ApiResources`（Name / Scope / OwnerClientId）中。
- **启动时**：`SystemInitializer` 把配置镜像到 OpenIddict scope 表，并删除表里多出的行。
- **运行时**：签发、交换归属、开放应用校验都读内存列表，不读库。
- **由此带来的问题**：
  - 新增或调整服务 API 要改部署并重启。
  - 归属关系没有界面，也没有操作记录。
  - 配置机器客户端要懂 OpenIddict 的权限串。

### 1.2 需求

1. **页签结构**：开放应用页分为三个页签：**应用**、**机器客户端**、**服务 API**。
   - 页签铺满一行，`?tab=` 记在 URL 里，后退可以还原。
   - 没有机器访问权限时只显示「应用」，不显示页签条。
2. **应用页签**：只放交互应用（`web`、`native`），服务端也不再接受机器类型和机器授权。
3. **机器客户端页签**：维护 `applicationType=service` 的客户端，分**内部服务**和**外部合作方**两类。
   - 授权按「可调用的服务 API」勾选，不暴露原始权限串。
   - 内部服务可以开启令牌交换并选择交换目标。
   - 外部合作方只能被授予「对外开放」的 API，不能开启交换，也不能拥有 API。
4. **服务 API 页签**：维护名称（scope）、受众（audience）、显示名、所属客户端、可作交换目标、对外开放、停用。
   - 名称与受众创建后不可修改。
   - 没有删除操作，只能停用。
   - 内置 API（本服务的 `OAuth:Resource`）只读。
5. **写操作约束**：机器客户端与服务 API 的写操作都要求本人确认身份，并写操作记录。本页面只在 Identity 形态存在，沿用本地形态的「确认身份」对话框（页面内弹窗，可选口令、身份验证器或通行密钥），与用户管理的敏感操作一致；不使用资源服务形态的 `[RequireStepUp]` 跳转认证中心。
6. **交换归属**：「所属客户端」决定交换归属，语义同现有 `OwnerClientId`，数据来源从配置改为库。
7. **停用的效果**：
   - 停用后不再签发任何以它为受众的新令牌，包括交互授权、换码、刷新、client_credentials、常规交换和工作区交换。
   - 已有授权保留，但不能新授。

### 1.3 验收（Given / When / Then）

1. **页签与权限**
   - Given 宿主管理员有机器访问权限，When 打开开放应用页，Then 看到铺满一行的三个页签；切换后 URL 带 `?tab=`，后退回到上一个页签。
   - Given 只有开放应用基础权限，When 打开该页，Then 只看到应用列表，没有页签条。
2. **应用接口隔离**
   - Given 库里已有 `service` 客户端，When 打开应用列表，Then 它不出现在列表里，也不计入总数。
   - When 用应用接口读、改、删或重置它，Then 都返回 403 `OpenApp:ServiceClientManagedSeparately`。
   - When 用应用接口创建或修改时带 `service` 类型、`gt:client_credentials`、交换 grant、`aud:`，或带新的以 `-service` 结尾的 ID，Then 返回 400 与对应错误码。
3. **新建内部服务客户端**
   - When 新建内部服务客户端，勾选两个 API 并启用直接调用，Then 密钥只显示一次。
   - Then 它能用 `client_credentials` 取到这两个 API 的令牌，`aud` 为各自的受众。
   - Then 操作记录里有对应动作，不含密钥。
4. **外部合作方**
   - When 新建外部合作方，Then 界面上只能勾选对外开放的 API。
   - When 直接调接口授予内部 API，Then 返回 400 `ServiceClient:PartnerScopeNotExternal`。
   - When 开启交换，Then 返回 400 `ServiceClient:PartnerExchangeNotAllowed`。
   - When client_id 以 `-service` 结尾，Then 返回 400 `ServiceClient:ClientIdReserved`。
5. **新建服务 API 不用重启**
   - When 新建服务 API B（scope 名与受众不同，例如 `orders.read` / `https://orders.internal`），Then：
     - client_credentials 取到的令牌 `aud` 为 B 的受众；
     - 授予 B 作为交换目标的客户端，能用同一宿主签发的用户令牌换出 `aud` 为 B 受众的令牌。
6. **交换归属随所属客户端变化**
   - Given X、Y 两个内部客户端都持有同一个目标的 scope、受众和交换授权，且 API A 的所属客户端是 X。
   - When 两者用同一张受众为 A 的用户令牌发起交换，Then X 成功，Y 返回 `unauthorized_client`。
   - When 把 A 的所属客户端改为 Y，Then 结果对调，不用重启。
7. **停用**
   - Given 某客户端已合法授予 API C 作为交换目标，When 停用 C，Then：
     - 该客户端保存显示名后，原 `scp:` 与 `aud:` 仍在；
     - 另一客户端新勾 C 被拒，返回 `ServiceApi:Disabled`；
     - 按 C 取令牌返回 `invalid_scope`；
     - 以 C 为目标交换返回 `invalid_target`；
     - 停用前签发的授权码和刷新令牌，换码或刷新时返回 `invalid_grant`；
     - C 作为工作区交换的源受众时返回 `invalid_target`。
8. **删除与内置 API**
   - When 删除拥有 API 的客户端，Then 返回 409 `ServiceClient:OwnsServiceApi`，错误数据里带 API 名单。
   - When 修改内置 API，Then 返回 400 `ServiceApi:BuiltInReadOnly`。
9. **确认身份**
   - Given 管理员会话在再认证窗口（15 分钟）内，When 做写操作，Then 直接成功，不弹窗。
   - Given 会话已超过窗口且管理员有可用凭证（口令、身份验证器或通行密钥），When 对机器客户端或服务 API 做写操作，Then 页面内弹出「确认身份」对话框，本人用口令、身份验证器或通行密钥确认后，原写请求带上证明自动重发成功；取消则不提交。
   - 确认方式与失败计数、锁定沿用现有再认证守卫（与用户管理敏感操作同一套）。
10. **升级不丢数据**
    - Given 旧库有 `service` 客户端和由 `OAuth:ApiResources` 镜像出的 scope 行，When 升级后首次启动，Then：
      - 旧 scope 行补齐目录属性，所属客户端取 `OwnerClientId ?? Name`，可作交换目标为 true；
      - 旧客户端出现在机器客户端页签，类别为内部服务；
      - 原有授权与交换行为不变。
    - Then 在界面改了所属客户端后重启，改动仍保留；删掉配置项后重启，API 仍在。
    - Then 旧的只开交换的客户端保存一次显示名后，不会新增 `client_credentials`。
11. **生成与全链路**
    - Mock 模式下三个页签都能演示。
    - 真实后端下用有头浏览器走通验收 3、5、6、9。
    - Resource 与 Standalone 生成后不含新增的控制器、服务、前端页签与 Mock。

## 2. 设计

### 2.1 数据：不加表

**服务 API = OpenIddict scope 行**

- `Name` 是 scope 名，`Resources` 只放一项受众，`DisplayName` 是显示名。
- Properties 记四个键：`owner_client_id`、`exchange_target`、`external`、`disabled`。
  - **有没有这些键，是区分「已登记为服务 API」和「旧镜像行」的依据**（见 §2.2）。
- **标准 scope**（openid、profile、email、roles、offline_access）不算服务 API，不出现在列表里。
- **内置 API**：本服务自身的 `OAuth:Resource` 只读。
  - 所属客户端是与它同名的客户端，可作交换目标，不对外开放，不可停用。
  - 这些都沿用现有约定。

**机器客户端 = `ApplicationType=service` 的 application**

- 客户端类型为机密，`session_bound=false`。
- 类别记在属性 `client_kind=internal|partner`，缺省按 internal 处理，所以旧数据不用回填。
- 合作方信息记在属性 `partner_name`、`partner_contact`、`partner_note`。
- **权限落盘**（OpenIddict 常量）：
  - 固定有 `ept:token`。
  - `scopes[]` 中每个 API 对应一项 `scp:<name>`。
  - `clientCredentials=true` 时加 `gt:client_credentials`。
  - `tokenExchange=true` 时加 `Permissions.GrantTypes.TokenExchange`（`gt:urn:ietf:params:oauth:grant-type:token-exchange`）。另外每个交换目标加一项 `aud:<受众>`，且交换目标必须也出现在 `scopes[]` 里；前端勾选目标时自动勾上对应 scope。
  - 关闭交换时，交换 grant 与全部 `aud:` 一并移除。
- **回读**：
  - `clientCredentials` 看是否有 `gt:client_credentials`。
  - `exchangeTargets` 是 `aud:` 能对上受众的那些 API。
  - 旧的只开交换的客户端会回读为 `clientCredentials=false`，保存时按原样写回，不会凭空多出一个授权流。

**client_id 规则**

- 格式：`^[a-z0-9][a-z0-9._-]{1,99}$`。
- `-service` 后缀留给内部服务：外部合作方不能用；新建交互应用也不能用（已有的不追溯）。
- 内部服务不强制带这个后缀。

### 2.2 目录、冷启动与升级

**目录**

- 新增 `ServiceApiCatalog`（Application 层，基于 `IOpenIddictScopeManager`，在 `Application/DependencyInjection.cs` 注册）。
  - 运行时查询都走它，异步，不加缓存（scope 行很少）。
- 现有 `OAuthScopes` 拆成两部分：
  - 保留同步的**固定定义**：标准 scope 与内置 API。它供 `OAuthResourceOptionsValidator`（同步，服务端组合期直接 new）和 `OpenIddictServerExtensions` 的静态登记使用。
  - `ResourcesOf` / `OwnedBy` 改为目录上的异步方法。
- 改为异步目录的调用点：`ConnectController`、`AuthPrincipalFactory`、`ResourceOwnerAuthorizedPartyHandler`、`OpenApplicationAppService`，以及 `IOpenApplicationAppService` / `OpenApplicationController.GetScopes` 的签名。

**`SystemInitializer`（启动时幂等执行）**

1. 对齐标准 scope 与内置 API：缺了就建，不一致就改回代码值。
2. **旧镜像行升级**：对配置里的每一项，按 `Scope ?? Name` 找行。
   - 找到且没有目录属性键的，一次补齐：所属客户端取 `OwnerClientId ?? Name`，`exchange_target=true`，`external=false`，`disabled=false`。
   - 已有目录属性的行不动，界面上的修改以库为准。
3. **初始登记**：配置项在库里没有对应行时，按配置新建，属性同上一步。
   - 新建前先检查受众在目录里是否唯一。有同受众、不同名的 API 时启动失败，并报出配置键（部署配置与数据冲突，属于配置错误）。
   - 配置内部的格式与冲突仍由同步的 Options 校验器负责。
4. **不再删除任何 scope 行**。删掉配置项不影响库里已登记的 API。

### 2.3 OpenIddict 服务端

- 静态 `RegisterScopes` / `RegisterAudiences` 只登记固定定义（标准 scope、内置 API 及其受众）。
- **scope 校验**：7.10.0 会回查 scope 表，动态 API 可以通过；签发 `aud` 取自主体的 `SetResources`，动态受众也能正确写入。
- **交换的受众校验**：7.10.0 的 `Exchange.ValidateAudiences` 只拿请求里的 `audience` 与 `Options.Audiences` 比对，会把动态受众提前拒成 `invalid_target`。
  - 处理：用 `RemoveEventHandler` 只移除这一个处理器，与模板已移除 `ValidateAuthorizedParty` 的写法相同。
  - 客户端 `aud:` 权限检查是另一个处理器，保留。未登记或未授予的受众由它先拒，返回 OpenIddict 原生的 `invalid_request`。现有 `unknown-audience` 用例原先断言 `invalid_target`，同步改为这个原生错误；已获授权的目标仍由控制器判定停用和 scope 与受众是否匹配（`invalid_target`）。
  - 目标合法性由 `ConnectController` 的交换分支按目录校验（§2.5）。
  - 资源服务验票不变。
- **discovery**：`scopes_supported` 只公布静态登记的固定定义，动态服务 API 不公布。scope 是否可用以目录和客户端权限为准；这一点写进部署配置文档。

### 2.4 接口

全部挂在 `api/v1/open-applications` 下。

| 路由 | 说明 |
| --- | --- |
| `GET /`、`GET /{id}`、`POST /`、`PUT /{id}`、`DELETE /{id}`、`POST /{id}/reset-secret` | 交互应用（见下方规则） |
| `GET /scopes` | 交互应用可选的 scope：标准 scope 加未停用的服务 API；编辑器另外保留当前已授予的项 |
| `GET /service-clients`、`GET /service-clients/{id}` | 机器客户端列表（全量返回，前端过滤）与详情；只认 `service` 类型，其他类型按 404 |
| `POST /service-clients` | 新建：`clientId`、`displayName`、`kind`、`scopes[]`、`clientCredentials`、`tokenExchange`、`exchangeTargets[]`、合作方字段；返回一次性密钥 |
| `PUT /service-clients/{id}` | 整体更新：除 `clientId`、`kind` 外的全部字段 |
| `POST /service-clients/{id}/reset-secret`、`DELETE /service-clients/{id}` | 重置密钥、删除 |
| `GET /service-apis`、`POST /service-apis`、`PUT /service-apis/{name}` | 服务 API 的列表、新建、更新；不提供删除 |

**交互应用接口的规则**

- 列表在计数和分页之前先排除 `service`。
- 详情、更新、删除、重置都先按 ID 加载，再判断类型；是 `service` 的一律 403。
- DTO 只做结构校验，`applicationType` 仍收 `web|native|service`。允许哪些类型由应用服务判定：新建时 `service` 返回 400 `OpenApp:ApplicationTypeUnsupported`；更新时先加载，已存为 `service` 的返回 403，然后才判断输入类型。
- 应用服务拒绝 `gt:client_credentials`、交换 grant 和 `aud:` 前缀的权限，也拒绝新建以 `-service` 结尾的 ID。
- 校验顺序：DTO 结构校验 → 加载 → 已存类型保护（403）→ 输入类型与业务规则（400）。

**停用的差量规则（交互应用 scope、机器客户端 scope、交换目标统一适用）**

- 整体更新时，输入里**原本就有**的停用项原样保留。
- **新增**的停用项一律拒绝，返回 `ServiceApi:Disabled`。
- 交换受众随目标走：关闭交换时清空，不受停用影响。

**对外开放与合作方**

- 把服务 API 的 `external` 由 true 改为 false 时，如果仍有合作方持有它的授权，返回 400 `ServiceApi:GrantedToPartner`，要求先撤销合作方授权。签发入口不另做判断。

**权限**

- 新增 `PermissionConstant.OpenApplications.ServiceAccess`（`App.OpenApplications.ServiceAccess`），宿主侧，挂在开放应用节点下。
- 两个机器页签的读写端点都用它。
- 前端权限常量同步增加。
- 旧库已有的 Admin 角色通过现有 DbMigrator 补权流程（`Admin permissions topped up`）获得这个权限。

**确认身份**：机器客户端与服务 API 的写操作沿用用户管理敏感操作的写法：写请求体带再认证证明（`ReauthenticationProof` 的口令、验证码或通行密钥字段，DTO 里 `ValidateOneAtATime`），应用服务在业务写入前调用一次 `IReauthenticationGuard.EnsureRecentInOwnLockAsync`（传 `ReauthenticationProof.Of(...)` 与本次动作码，持锁核验并独立提交，验证码按现有契约用掉；同用户管理重置口令）；近期会话（认证时间在 15 分钟窗口内）不带证明直接放行；超过窗口、操作者有可用凭证且本次未带证明时返回 `Auth:ReauthenticationRequired`，没有任何可用凭证时沿用 `Auth:SignInAgainRequired`；前端经 `injectReauthentication().execute` 弹出确认身份对话框后带证明重试。删除的请求体参照外部账号解绑（可空 DTO，首发送 `{}`，重试带证明），重置密钥参照用户重置口令的 `POST` DTO。不使用 `[RequireStepUp]`：它属于资源服务形态，Identity 形态不生成 `StepUpService`。

**操作记录**

- 动作码：
  - `service-client.created`、`service-client.updated`、`service-client.secret-reset`、`service-client.deleted`
  - `service-api.created`、`service-api.updated`
- 在 `OperationActionDefinitionProvider` 中登记为 `Host`。
- 目标键与模板现有写法一致：机器客户端用 OpenIddict 记录 ID（即路由 `{id}`），`clientId` 作为目标显示名；服务 API 用 API 名（即路由 `{name}`）。被拒记录（端点 `OperationRecordAction`）与成功记录（应用服务里的 `RecordSucceededAsync`）使用同一个目标键。
- 只记动作和目标，**不写差异摘要**，免得为此扩展框架。
- 中英动作句子与关闭本地化时的内联表都要补齐。

**错误码与状态码**

沿用 `BusinessException` 加异常映射的写法；词条中英齐全。

| 状态码 | 错误码 |
| --- | --- |
| 403 | `OpenApp:ServiceClientManagedSeparately` |
| 404 | `ServiceClient:NotFound`、`ServiceApi:NotFound` |
| 409 | `ServiceClient:ClientIdTaken`、`ServiceClient:OwnsServiceApi`（`WithData("Apis", 名单)`）、`ServiceApi:NameTaken`、`ServiceApi:AudienceTaken` |
| 400 | `OpenApp:ApplicationTypeUnsupported`、`OpenApp:MachinePermissionRejected`、`OpenApp:ClientIdReserved`、`ServiceClient:ClientIdInvalid`、`ServiceClient:ClientIdReserved`、`ServiceClient:ScopeUnsupported`、`ServiceClient:PartnerScopeNotExternal`、`ServiceClient:PartnerExchangeNotAllowed`、`ServiceClient:ExchangeTargetInvalid`、`ServiceApi:NameInvalid`、`ServiceApi:AudienceInvalid`、`ServiceApi:OwnerClientInvalid`、`ServiceApi:OwnerIsPartner`、`ServiceApi:GrantedToPartner`、`ServiceApi:BuiltInReadOnly`、`ServiceApi:Disabled` |

- 现有错误码中，被新规则取代的（如 `MachineScope*`、`ExchangeClientInvalid`）随之删除，模板不保留兼容层。
- 规则只在应用服务入口校验一次。

### 2.5 令牌端点

所有签发路径都在入口查一次停用，查的对象见下表（本次要签发的 scope 或目标受众）。刷新时如果缩减到只剩仍启用的 API，可以继续签发。

| 路径 | 检查对象 | 停用时的响应 |
| --- | --- | --- |
| `/connect/authorize` | 请求的 scope | `invalid_scope` |
| 换码 | 票据里的 scope | `invalid_grant` |
| 刷新 | 请求带 scope（票据授权的子集）时查请求的 scope，否则查票据里的 scope | `invalid_grant` |
| client_credentials | 请求的 scope | `invalid_scope` |
| 常规交换 | 目标 API | `invalid_target` |
| 工作区交换 | 源令牌受众对应的 API | `invalid_target` |

- **常规交换的目标**：必须可作交换目标、未停用，且受众与请求一致；单跳、去角色、`act`、120 秒有效等规则不变。
- **工作区交换**：仍保留原受众、scope 子集与五分钟上限。
- **归属判定**（`ResourceOwnerAuthorizedPartyHandler`）读目录：调用方是某个 API 的所属客户端，且该 API 的受众在主体令牌的 `aud` 里。停用的 API 仍计入归属。

### 2.6 前端

**页面**

- `open-applications` 页加 `hlm-tabs`，写法同分布式事件页（铺满一行，窄屏折行）。
- 页签键为 `apps | clients | apis`，存在 `?tab=`。
- 各页签的查询参数分开，切换页签时清掉其他页签的参数（同 Webhook 页的 `setView`）。

**应用页签**

- 沿用现有表格与对话框。
- 去掉 `service` 预设和所有机器授权选项。
- 已授予但已停用的 scope 继续显示为选中项。

**机器客户端页签**

- 工具栏：搜索（名称或 Client ID）、类别分面筛选、刷新、新建。新建是下拉，可选内部服务或外部合作方。
- 表格列：客户端（名称加等宽 ID）、类别、可调用 API（`readonly-list-popover`）、交换、创建时间、操作。
- 操作列：编辑、重置密钥、删除平铺（后两者 destructive 样式并二次确认）；窄屏全部收进「…」，破坏性项在分隔线之后。
- 编辑用对话框，不用抽屉（沿用模板写法），分三个区：
  - **基本信息**：显示名与合作方字段。
  - **可调用 API**：复选列表，加「允许直接调用（client_credentials）」开关。
  - **令牌交换**：开关加目标复选；勾选目标时自动勾上对应 API。
- 新建或重置后的密钥用 `secret-reveal-dialog` 显示。

**服务 API 页签**

- 表格列：名称（带内置徽章）、受众、所属客户端、对外开放、可作交换目标、状态、操作（编辑）。
- 编辑对话框：
  - 名称与受众只在新建时可填。
  - 所属客户端从内部服务客户端里选。
  - 「停用」只在编辑时出现。

**共用**

- 确认身份用 `injectReauthentication()`，与用户管理一致。
- 对话框用 `app-dialog-close [dirty]`。
- **Mock**：补齐机器客户端与服务 API 的数据和接口，三个页签都能演示。
- **i18n**：中英两份齐全。

### 2.7 不做

- 导入导出、DbMigrator 导入命令。
- 可编辑抽屉，以及抽屉内按页签分别保存。
- 合作方自助门户、密钥多版本轮换。
- 操作记录里的差异摘要。

## 3. 实施计划

**1. 后端：目录与启动**

- `ServiceApiCatalog`、`ServiceApiRules`、`ServiceClientDirectory`（规则与属性读写），注册到 Application DI。
- 拆分 `OAuthScopes`：固定定义保持同步，`ResourcesOf` / `OwnedBy` 改为异步目录方法。
- `SystemInitializer`：对齐内置项、升级旧镜像行、初始登记（含受众唯一检查），不再删除。

**2. 后端：接口**

- 新增 `ServiceClientController`、`ServiceApiController`，以及对应的 DTO、错误码和异常映射。
- 权限：常量、定义、前端常量。
- 操作动作码：定义（Host）、端点元数据、中英句子与内联表。
- 改造 `OpenApplicationAppService` / DTO / 控制器：排除 service、类型保护、拒绝机器授权、`GetScopes` 改为异步。

**3. OpenIddict 与令牌端点**

- 静态登记只登记固定定义。
- 移除 `Exchange.ValidateAudiences`。
- `ConnectController` 各签发路径加停用检查（§2.5）。
- 归属处理器改读目录。

**4. 前端**

- 三页签外壳。
- 两个新页签的表格、对话框、服务层与 DTO。
- 应用页签去掉机器选项。
- Mock 与 i18n。

**5. 测试**

- **单测**：规则矩阵（client_id、合作方限制、交换目标须在 scopes、内置只读、停用差量、权限落盘与回读的往返）。
- **集成测试**：
  - 覆盖验收 2–8、10。其中第 5 项用同一宿主新建的下游 API 做真实交换，断言输出 `aud`；第 6 项按 1.3 的前提来做；第 7 项先合法授予，再停用，再请求。
  - 对外开放：仍有合作方授权时关闭被拒，撤销授权后可以关闭。
  - 刷新：请求的 scope 只剩启用的 API 时可以成功。
  - 交换受众未授予时返回 `invalid_request`（同步改现有 `unknown-audience` 断言）。
  - 冷启动：空库启动后内置 API 存在，配置项被登记。
  - 升级：模拟旧镜像行（没有属性键）后启动，检查补齐结果和交换行为；改归属后重启仍保留；删除配置后重启仍保留。
  - 确认身份：近期会话直接成功；用测试时钟让会话超过窗口后，缺证明返回 `Auth:ReauthenticationRequired`，带正确证明成功，错误验证码按现有失败计数处理（沿用 `SensitiveChangeReauthenticationTests` 的写法）。
- **改造现有用例**：
  - `TenantOidcFlowTests`：原本断言「配置移除后 scope 被删」，改为断言保留。需要不同归属的派生宿主改用各自独立的 API 名与受众，因为夹具共用同一个 PostgreSQL 库。
  - `AuthorizationTestBase` 的机器客户端夹具、交换与审计用例（`AuthorizationAndAuditingTests` 等），以及 `scripts/test-template-oidc-e2e.ps1` 的建档与重置，改用新路由与新响应。
- **前端 spec**：页签与 URL、权限下隐藏页签、两个表格的操作列与窄屏菜单、对话框的校验与提交载荷（含自动勾 scope、停用项保留）。
- **e2e**：新增一条主流程：新建服务 API → 新建内部客户端并授予 → 删除拥有 API 的客户端被拒 → 停用 API。确认身份对话框与重发由验收 9 的有头闭环覆盖。

**6. 文档**

- `template/docs/deploy/configuration.md`：`OAuth:ApiResources` 改为初始登记加旧行升级；discovery 口径。
- `template/docs/standards/service-invocation.md`：服务 API 与机器客户端改在开放应用页维护；交换授权的落盘方式。

**7. 生成与验证**

- `identity`、`identity-workspace`、`identity-all-features`、`webhooks`、`distributed-events`：生成、构建、测试。
- `resource`、`standalone`：生成检查，确认 `OpenIddictServer` 条件已把新增内容裁掉。
- `-Tier full -GenerateOnly` 生成全部形态，跑 prettier、eslint、tsc。

**8. 端到端闭环**

- 临时停掉本机演示栈，用 `identity-workspace` 加 `resource` 联调。
- 用有头浏览器验证验收 1–9（第 9 项先验证近期会话直接成功，再把会话放过窗口后用口令、身份验证器各确认一次，并验证取消）。
- 结束后关闭浏览器，恢复演示栈。

**9. 送审与合并**：代码送 Codex 审查；CI 全绿后合并。

## 4. 验证

- `identity-all-features`：Release 构建（警告即错误）0 错误；单测 401/401；集成测试 889/889（含新增 `ServiceAccessTests` 10 条，覆盖验收 2–8、10、冷启动、新建 API 的真实交换、归属对调、各停用路径、刷新子集、合作方限制、近期/超窗确认身份）。
- `standalone`、`resource`：Release 构建 0 错误，生成结果不含新增控制器、服务、页签与 Mock。
- `identity-workspace` 前端：全量 203 个文件 2355 条通过；`npm run lint` 通过；`identity`（无本地化）受影响 spec 15 个文件 129 条通过。
- 静态闸门 52/52；读取成本 `fullstack-crud` 70680（上限 70700）。
- 本机有头闭环（临时停本机演示栈，`identity-workspace` 真实后端，admin 登录 15:18）：
  - 三个页签铺满一行（1440 宽各 374px、390 宽各 117px，不溢出），切换后 URL 带 `?tab=`。
  - 部署配置 `OAuth:ApiResources` 的 `matrix-resource-api` 自动登记为服务 API。
  - 新建内部客户端 `orders-service`：密钥只显示一次；`client_credentials` 取 `matrix-resource-api` 得 `aud=matrix-resource-api`、`sub=client:orders-service`。
  - 新建服务 API `orders.read`（受众 `https://orders.internal`）：勾交换目标时自动勾上对应 API；不重启即取得 `aud=https://orders.internal` 的令牌。
  - 外部合作方只列出对外开放的 API、没有交换开关，`-service` 后缀被拒。
  - 机器客户端行上编辑、重置密钥、删除三个按钮平铺；删除拥有 API 的客户端被拒，提示列出 `orders.read`。
  - 停用 `orders.read` 后按它取令牌得 `invalid_scope`，同客户端其他 API 不受影响；保存客户端时已停用的授权原样保留并标注「已停用」。
  - 近期会话写入直接放行；超过 15 分钟窗口后保存弹出页面内「确认是你本人」，取消不提交，口令确认后原请求自动重发成功。
  - 操作记录含新建、修改、删除被拒等记录，不含密钥；被拒记录的目标显示记录 ID（授权阶段只有路由 ID，与模板其他被拒记录一致）。
  - 测完关闭浏览器、恢复演示栈。
- 未验证：工作区交换的停用检查（`identity-all-features` 不生成工作区形态）；跨服务 e2e 脚本与新增 Playwright 主流程未对真实后端运行。
