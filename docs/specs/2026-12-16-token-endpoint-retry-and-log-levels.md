# 取令牌的重试判据与失败日志级别

状态：已完成（风险档：中）

## 1. 需求与验收

下游反馈：令牌交换遇到 404（业务码 `Tenant:NotFound`）仍按 1/2/4/8 秒退避重试 4 次；取令牌失败一律记 Error。

根因（反编译 OpenIddict.Client.SystemNetHttp 7.10.1 `OpenIddictClientSystemNetHttpOptions` 构造函数核实）：组件没有设置官方客户端的 `HttpResiliencePipeline`，沿用 OpenIddict 默认管道：`HttpClientResiliencePredicates.IsTransient` **或 404**，最多 4 次，延迟 2^n 秒。404 不在 Microsoft.Extensions.Http.Resilience 的暂时故障判据内。

重试与日志是两层判据：HTTP 管道按响应状态与传输异常决定是否重试，守卫只对最终结果分级。

- Given 令牌端点、发现文档或 JWKS 返回 404 等非暂时 4xx（408、429 除外），Then 只发一次。
- Given 连接失败、408、429、5xx，Then 按官方 `HttpRetryStrategyOptions` 默认值重试（3 次、2 秒起指数退避加抖动、遵守 `Retry-After`）；不另加每次尝试的超时，总时长由宿主的 HttpClient 超时约束，不承诺上限。
- Given 最终失败属暂时故障（`ServiceClientFailureClassifier.IsUnavailable`：OAuth `server_error`/`temporarily_unavailable` 优先，否则 408/429/5xx；传输层按 `Classify` 为 `Unavailable`/`Timeout`），Then 守卫记 Warning；令牌响应 `invalid_grant` 仍记 Information；其余记 Error。例：400 + `server_error` 不重试但记 Warning；503 + `invalid_client` 会重试，最终仍是它则记 Error；网关返回 HTML 503 记 Warning；成功状态正文无效记 Error；调用方取消不记 6182。
- Given 启用日志作用域采集，Then 文档说明守卫事件可能带外层的 ActionId、ActionName、HttpMethod、Uri 等字段，它们描述触发取令牌的业务请求，不是令牌端点。

## 2. 方案与取舍

- 用 `UseSystemNetHttp().SetHttpResiliencePipeline(b => b.AddRetry(new HttpRetryStrategyOptions()))` 取官方默认，不自定义判据与次数。
- 回源不随调用方取消（保持现状，写入文档）：令牌回源按键单飞、结果写入缓存供并发与后续调用复用；调用方离开后剩余的重试与它继续等待时一样多，不放大故障期对签发方的压力，只多出有界的几次请求。"最后一个等待者离开即取消"需要给令牌缓存加等待者计数，收益小，不做（Codex 建议做，取舍由维护方定，回执说明）。
- 日志作用域：继承外层作用域是 Microsoft.Extensions.Logging 的通用行为，不改机制；按审查意见在组件文档补一句字段含义。

## 3. 计划

1. `DependencyInjection.AddServiceAuthentication`：`UseSystemNetHttp()` 后设置官方默认重试管道。
2. `ResponseFailureGuard`：先构造异常，再按 `IsUnavailable` 选级别（`invalid_grant` 仍 Information）；成功状态下正文无效仍 Error。
3. `SendCancellationGuard`：事件 6182 按 `Classify` 结果，`Unavailable`/`Timeout` 记 Warning，其余 Error。
4. 测试：404/400 只请求一次、503 会重试；408/429、混合 OAuth 状态、非 JSON 503、传输失败的日志级别；原 6182 Error 断言改 Warning。
5. `framework/docs/components/service-client.md` 取令牌失败段落补重试判据、日志级别、作用域字段含义与"回源不随调用方取消"。
