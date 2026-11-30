# 退出间隙的跨标签页静默重登

状态：已完成 · 风险档：中（只改模板 Resource 浏览器会话的登出与登录挑战，Identity 不改行为） · 关联：[PR #333](https://github.com/zengqinglei/leistd-net/pull/333) · 来源：下游业务项目反馈（员工端跨标签页登出失效），基线 develop `d326b082`

## 1. 需求与验收

### 问题

Resource 浏览器会话（`ResourceBrowserSession`）的 `POST /api/v1/auth/logout` 先 `SignOutAsync(SessionCookie)`，再以表单 POST 送往 Identity end-session。两步之间，同一浏览器的另一个标签页收到 401，前端自动 `startLogin`。这时 Identity 的 SSO 会话还在，会静默放行，那个标签页于是拿到新票据。退出走完以后，`/me` 仍返回 200。可见性门控只拦后台标签页，两个窗口都可见时仍会触发。

下游 trace：退出标签页清 Cookie（02:58:08.5）→ 第二个标签页自动登录、被 SSO 放行（02:58:10.2）→ 退出回调（02:58:11.1）→ `/me` 200。

### 方案比较

| 场景 | A：先结束 SSO，回调再清本地 | B：先清本地 + 跨标签页通知暂停自动登录 | C（采用）：先清本地 + 标记本浏览器「已显式退出」，下次登录强制交互 |
| --- | --- | --- | --- |
| 双标签页间隙 | 闭合 | 通知送达时闭合 | 闭合：第二个标签页挑战时带 `prompt=login`，Identity 要求重新认证 |
| Identity 不可达 | 本地清不掉，用户以为已退出（失败时放行） | 本地已退出 | 本地已退出 |
| 退出途中关标签页或放弃确认页 | 本地 Cookie 留存，会话继续续期 | 通知超时后被 SSO 静默放行，原问题重现 | 下次登录仍须输入凭据 |
| 机制 | 服务端 | 前端多标签页协调，依赖事件送达与超时 | 服务端一个 HttpOnly Cookie，同一浏览器的标签页天然共享 |

### 验收（Given/When/Then）

1. Given 同一浏览器两个标签页已登录，When A 发起退出，B 在 A 清掉本地会话后、end-session 完成前因 401 自动登录，Then B 被要求在 Identity 重新认证（不静默放行），退出完成后 `/me` 返回 401。
2. Given 已显式退出，When end-session 未完成（Identity 不可达、中途关闭标签页或放弃确认页），Then 本地会话已失效；之后本浏览器发起的下一次登录强制交互。
3. Given 退出后重新交互登录成功（会话签发成功），Then 标记清除；Given 登录在 token 校验之后失败（如 nonce 不符），Then 标记保留，此后会话过期引起的自动登录恢复 SSO 静默放行。
4. Given 未曾显式退出（如会话自然过期），Then 登录挑战不带 `prompt=login`，行为与现状一致。
5. Identity 自身（`LocalIdentity` 管理端）的退出在同一请求内结束服务端会话并删 Cookie，而这个会话就是 SSO 会话，不存在间隙，不改。

## 2. 方案

- **退出**（`ResourceAuthController.LogoutAsync`）：保持先 `SignOutAsync(SessionCookie)`，同时写入「已显式退出」标记 Cookie，再照常走 OIDC end-session。
- **登录挑战**（`OnRedirectToIdentityProvider`）：请求带标记时设 `prompt=login`。Identity 的 `ConnectController` 已按 `prompt=login` 要求本次请求的重新认证证明，不需要改。
- **清除**：会话 Cookie 签发成功后（`OnSignedIn`）删除标记。OIDC 处理器在 `OnTokenValidated` 之后还会校验 nonce 等参数，在那里删除的话，后续校验失败时标记也会被连带删掉（PR #335 修正）。
- **标记 Cookie**：HttpOnly、Path `/`、SameSite=Lax；非开发环境按现有会话 Cookie 的命名方式加 `__Host-` 前缀；不含个人信息，值只用来表示存在。须持久化，并且有效期要覆盖 Identity「保持登录」的最长档（`KeepSignedInDays` 上限 365 天），否则浏览器关闭后标记先于 SSO 消失。具体有效期由实施时核对后决定。
- **不做**：前端跨标签页通知；把清本地挪到退出回调；后通道登出。后通道登出解决的是多个依赖方之间的单点登出，与本间隙无关；需要时另立项。

## 3. 约束与计划

- 只改 `ResourceBrowserSession` 形态的后端，前端不变，自动登录、可见性门控照旧。
- 计划：
  1. 先写修复前失败的用例：集成测试断言退出后的登录挑战带 `prompt=login`、成功登录后不带，以及验收 4。
  2. 实施。
  3. 在跨服务 OIDC 脚本新增场景：同一 Cookie 罐模拟两个标签页，A 退出到 end-session 之前，B 发起登录被要求重新认证；退出完成后 `/me` 返回 401。脚本场景按现有 S 编号续排。
  4. 受影响形态验证。
  5. §4 记录证据。

## 4. 验证记录

- 修复前（`7022f80b`，`resource` 形态）：新增的 3 条集成测试中，「显式退出打标记」和「登录后清除标记」失败，原因是响应里没有标记 Cookie；「未显式退出不强制登录」通过（现状基线）。
- 修复后（runner `leistd-claude-signout-reentry-green-099f373d72d0`）：
  - `resource` 形态集成测试 246 条全部通过；
  - `resource-capabilities-03`（不含前端）生成结果里没有标记相关代码，`-warnaserror` 编译通过；
  - 跨服务 OIDC 脚本 S2–S12、S14、S7 全部通过。S14 的步骤：标签页 A 退出后，标签页 B 带标记发起挑战，挑战中有 `prompt=login`，Identity 转到 `/auth/login` 要求重新认证，不签发授权码；A 完成 end-session 后，Identity `/me` 返回 401，B 和 A 原 Cookie 的资源 `/me` 也都返回 401。
- 首轮 CI：时间源闸门拦下 `DateTimeOffset.UtcNow`，已改为用 Cookie 的 `MaxAge` 表达有效期，行为不变（`9cec8b47`）。修复后 PR CI 全绿。
- 未执行：S14 没有在修复前单独跑过。修复前挑战不带 `prompt=login`，SSO 会直接 302 回依赖方回调，所以 S14 中 `signout-gap-prompt-login` 和 `signout-gap-reauthenticate` 两条断言在修复前不会通过。
