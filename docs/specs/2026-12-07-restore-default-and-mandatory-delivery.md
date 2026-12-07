# 恢复默认只写动作、回落值进信息图标；必达通知显示为锁定开启（R74/R75 反馈）

档位：中（框架公共 API 增量 + 模板前后端）。

## 1 需求与验收

来源：下游 CRM 反馈 R74（恢复默认）、R75 第 2 条（必达组合）。R75 第 1 条（个人页语言候选）核对后模板无缺陷：模板页头与个人页同取 `LANG_OPTIONS`，不一致来自下游自加的组织启用语言过滤，不改。

### 1.1 恢复默认（已实施，见工作区改动）

- Given 本层有覆盖且回落值非空，When 渲染设置行，Then 按钮只写「恢复默认」且单行；Tooltip 与 aria-label 为「恢复默认：回落值」。
- Given 回落值非空，Then 名称旁信息图标弹层末行常在「默认：回落值」（账户偏好写跟随组织/跟随系统）；无说明词条也给图标；回落值为空（含机密行）不因此给图标；只读行值已固定，图标只说明锁定原因，不写默认末行。
- 一行只一个信息图标：混合分组里进程级行的生效范围说明并入同一段（说明、生效范围、末行默认），隐藏描述引用同一段；整组进程级仍只在面板标题提示。

### 1.2 必达组合锁定开启

- Given 宿主在 `MandatoryDeliveries` 登记了组合，When 用户打开通知设置，Then 该组合显示为开启且禁用的开关，说明写「系统必达，不能关闭」，无恢复默认。
- Given 已授权且能访问该设置的请求，When 在任何层级写入或清除，Then 返回 `Setting:ReadOnly`（先于层级与值校验），存储无变化；Mock 同样拒绝。
- Given 库中存有该设置的旧覆盖值（如原可选通知改为必达前写入的 false），When 经读取器、设置列表或共享读取取值，Then 都得到默认值。
- Given 宿主登记了必达但未配置 `SettingGroup`（含已发布版本的用法：必达 + 宿主自定义同名设置），Then 行为与现在相同，不自动定义、不报重名。
- Given 未登记必达（非 LocalIdentity 形态），Then 不出现该行，模板无需额外条件。

## 2 设计

单一事实源仍是 `MandatoryDeliveries`；设置组件提供通用的「只读」，通知偏好把必达组合定义成只读设置，前端只认通用标记。

框架（发 beta）：

- `ISettingDefinition.IsReadOnly`（默认接口成员，默认 false）与 `SettingDefinition` 实现；定义校验：只读设置不得加密、默认值非空。
- `DefaultSettingManager.SetAsync` 在定义查找后、层级与值校验及取锁之前，对只读设置的写入与清除抛 `BusinessException(SettingErrorCodes.ReadOnly)`；错误码与英中默认译文归 Settings 组件资源。HTTP 入口与分组授权不变。
- 读取：`DefaultSettingProvider` 对只读定义在宿主层可访问性检查之后直接以 `DefaultValue` 生效，共享读取端点同样遵守；旧值留库，不迁移。
- `SettingManagementService` 输出 `SettingOutputDto.IsReadOnly`（record 体内 init 属性，不改构造签名），只读设置的各层值输出 null。`Allows*Scope`、`CanManage` 照旧决定显示在哪页、谁能看；只读只决定不可写、无附属动作（恢复默认、测试）。
- `Leistd.Notifications.Settings`：新增 `NotificationPreferenceOptions.SettingGroup`（默认 null）。只有配置了分组，内部定义提供者（`TryAddEnumerable` 注册一次，按组合去重）才为每个必达组合定义 `SettingNameOf(type, channel)`：用户级布尔、默认 true、对客户端可见、只读、可读的英文 `DisplayName`。未配置时沿用现有契约（不破坏）；配置后宿主另行定义同名设置在首次解析定义时报重名，文档写明。

模板：

- `NotificationExtensions` 的 LocalIdentity 分支设置 `SettingGroup` 为通知分组；`SettingConstant` 注释改为框架定义并锁定；词条 `Setting:Notifications.Security.InApp`（随 LocalIdentity 条件；`Setting:ReadOnly` 的英中译文由 Settings 组件提供，模板不复制）；Mock 数据补锁定行。
- 前端 `SettingOutputDto` 加 `isReadOnly?`；`setting-section` 通用行与一级控件都识别（自定义控件分支之前）：只读布尔为按默认值勾选的禁用开关，其他类型显示格式化后的默认值；不给恢复默认与测试；通用说明「此设置无法修改」，模板已知必达行用说明词条写「系统必达，不能关闭」。范围限设置列表与设置管理入口，账户偏好行（语言、时区、外观）不走此标记。规范 settings.md 补一句。
- Mock：数据补锁定行，映射标记、忽略旧覆盖，两条 PUT 在原授权后拒绝写入与清除。

## 3 计划

1. 框架设置组件：接口、定义校验、写入拒绝、输出映射与测试（SettingManagementTests、SettingEndpointTests）。
2. 通知偏好：定义提供者、Options、注册与测试（每组合一条只读定义、重复注册不重定义、宿主同名报错）；随包文档 notifications.md、settings 组件文档。
3. 模板后端与词条、Mock；前端渲染与 spec；settings.md。
4. 验证：框架设置与通知测试项目（含旧覆盖值读取、两条 HTTP 路由与直接 Host 写入被拒、存储无变化、未配置分组时兼容旧用例）；模板 identity-all-features、standalone、resource-notifications（不出该行）、identity-notifications（无本地化时名称与说明可读）生成后跑 setting-section spec 与后端设置/通知测试；推前 `-Tier full -GenerateOnly` 逐形态检查。
5. 送 Codex 审查，开 PR，CI 绿合并；框架 beta 上 nuget.org 全齐后通知 CRM。
