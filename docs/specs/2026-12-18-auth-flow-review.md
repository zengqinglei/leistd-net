# 认证流程复核四项：近期验证时间边界、登录口令上限、注册图形码阶段、找回密码验证码

状态：已完成（Codex 复审通过） · 风险档：低 · 关联：本分支 PR

## 1. 需求

下游对认证流程的复核（未证实线上问题），分项取舍见回执；本轮处理：

- F01（框架）：`auth_time` 晚于本机时钟时按刚验证过放行、缺失或非整数秒不算近期验证；不另设容差。只补文档与固定时钟用例，不改判定。依据：`auth_time` 来自已验签令牌，晚于本机只可能是认证中心时钟偏快，拒绝会让刚验证完的用户反复被要求验证。
- T01：Given 口令长 101–256（新建上限 `PasswordPolicy.MaximumLength`），When 登录，Then 能登录；257 被拒；策略生效前的短口令仍能登录。登录 DTO 上限改引用领域常量并去掉最小长度。
- T02：Given 开启邮件验证并已取得有效邮件挑战，When 提交注册，Then 只要求邮件码、不带图形码；重发、换邮箱或挑战过期时重新出现图形码；未开启邮件验证或无 Email 能力时行为不变。
- T03：Given 找回密码的邮件码，When 输入非 6 位数字，Then 前端拦下、不发请求；改用共用的 `app-otp-code-input`（粘贴、前导零、去首尾空白、one-time-code 自动填充）。

## 3. 验证

- 框架 `StepUpTests`：未来时间（普通与强制因子端点）放行、格式错误拒绝；共 24 条通过。
- identity：`PasswordRehashTests` 新增 4/101/256/257 长度登录；全量集成 775 条通过。
- 前端：register、forgot-password spec 新增用例；identity-all-features lint、全量 spec；identity（无本地化）与无 Email 组合定向 spec 与 prettier。
- `-Tier full -GenerateOnly`、读取成本闸门。
