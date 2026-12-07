# 模板 GitLab CI 缓存按需回写与审计自验

- 状态：已完成
- 风险档：低（只改模板 `.gitlab-ci.yml` 缓存策略、注释与审计触发范围，不改作业是否运行）
- 来源：R73 下游 CI 反馈评估（缓存每次回写、Playwright 镜像、审计脚本改动不自验）

## 1. 需求

### 1.1 验收

- Given 键输入未变的 MR，Then python、NuGet、npm 缓存只拉取；Given MR 改动 `backend/Directory.Packages.props`、`frontend/package-lock.json` 或 `.gitlab-ci.yml`（python 固定键写在其中），Then 对应作业回写。`.pwsh/` 与 `.playwright-apt/` 保留 GitLab 默认 pull-push（下游实测唯一净省的缓存，且网页全量不经过它们，无法补填）。
- 回写规则是原运行规则改动范围的子集，作业在何种事件下运行与改前一致；网页手动启动的 `verify:full` 回写，用于键输入未变时补首次填充。
- 改审计脚本或 CI 文件的 MR 触发对应审计作业。
- 不新增部署变量；`CACHE_POLICY` 只在 CI 文件内部。

## 2. 方案

1. python、NuGet、npm 缓存加 `policy: $CACHE_POLICY`（GitLab 文档 `cache:policy` 支持 CI/CD 变量，并以 `rules:variables` 设策略为示例）；`.backend-verify` 与 `frontend:verify` 作业变量默认 `pull`，`verify:full` 经 `extends` 合并继承。
2. `backend:verify`、`frontend:verify` 在原规则前插入同条件、改动范围为键输入的规则并设 `pull-push`（rules 首条匹配即停，子集保证判定不变）。`static:verify` 只用 python 缓存，与 `backend:verify` 同键，后者负责回写。网页手动 `verify:full` 补填只对与读者同一缓存保护域（GitLab 默认按受保护/非受保护分支隔离）、同一可访问该缓存的 Runner 的作业生效；保持默认保护隔离，不加作业、定时或变量。
3. `frontend:verify` 镜像注释：与 Dockerfile 同 Node 24；Playwright 官方镜像 Node 版本随 Playwright 走（1.65.1 为 Node 26）。
4. 审计 `changes` 补自身脚本与 `.gitlab-ci.yml`。
5. 生成项目 `docs/standards/testing.md §1.1`（GitLab 分支）补「远端缓存先实测存取耗时，依赖缓存净亏可删（不写 npm，纯 API 形态的文档不应提前端工具）」；同段压缩措辞抵消读取成本（fullstack-crud 恰在上限）。
6. `scripts/test-template-generation.py` 的 GitLab 判据同步（含 pwsh/playwright-apt 不引用 `$CACHE_POLICY`），加「缓存每次回写」「pwsh 缓存默认只拉取」变异用例；`self_test_gitlab_ci()` 原先只在生成分片入口调用，现接入 `--self-test`。

## 3. 结果

- `test-template-generation.py --self-test` 通过：先输出 `PASS: GitLab CI self-test`（GitLab 夹具，含新变异），再 `PASS: deployment asset self-test`；非 SPA 形态判据单独调用 `check_gitlab_ci(..., False)` 通过。
- 未连 GitLab 做 `ci lint`。
