# 服务客户端异常的路由模板

状态：已完成 · 风险档：高（新增公共请求选项）

## 1. 需求

R79 反馈要求下游调用出错时可以按路由模板定位请求。现有异常携带展开后的路径，路径参数可能是业务标识。

- Given Refit 请求带路径和查询参数，When 传输失败或收到非成功响应，Then 组件生成的异常 `Message` 带原始路由模板，路径和查询参数保留为模板中的占位符或按模板省略。由 `RefitTransportFailureTests` 和 `RefitIntegrationTests` 验证。
- Given 手写 HTTP 请求，When 调用方设置 `ServiceClientRequestOptions.RouteTemplate`，Then 组件使用同一消息格式。未设置模板的请求沿用原消息格式。由 `RemoteErrorMessagePrivacyTests` 和 `TransportFailureHandlerTests` 验证。
- Given 宿主注册 `AddMultiTenancyEfCore`，When 升级租户控制库，Then 部署文档要求应用创建 `TenantDomainRecord` 的迁移。对照 `EfCoreTenantManager.DeleteAsync` 核对。

## 2. 方案

`AddRefitServiceClient` 首次登记时在标准管道前挂处理器，把 `HttpRequestMessageOptions.RelativePathTemplate` 复制到 Core 的请求选项。传输失败和响应解析共用请求描述格式。有模板时，显示服务地址和模板，传输失败的原始异常保留在 `InnerException`。异常类型、签名和分类沿用现有公共契约。[Refit 请求选项](https://reactiveui.net/documentation/refit/requests/request-context/)

## 3. 计划

1. 在真实 Refit 调用中复现传输失败和 HTTP 404 消息中的路径参数，保留无模板对照。
2. 增加公共请求选项和 Refit 处理器，同步 ServiceClient 与多租户的随包文档。
3. 运行受影响的框架测试、静态检查及候选包隔离消费。

## 4. 结果

公共选项位于 `Leistd.ServiceClient.Http`。异常格式和手写客户端的设置方法已纳入 [ServiceClient 文档](../../framework/docs/components/service-client.md)，控制库迁移要求已纳入 [多租户文档](../../framework/docs/components/multi-tenancy.md)。实现由 Refit 失败用例及手写请求用例覆盖。
