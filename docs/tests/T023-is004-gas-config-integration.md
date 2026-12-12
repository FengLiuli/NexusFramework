# T023 IS004 GAS 与 Config 合入联验

最后编辑版本：未发布

## 范围与基线

在 `feat/ecs-carrier-foundation` 上验证合并提交 `a2cbd4e8462eeab07a9e2f0b5565dd8f1774b010`。共同基线为 `493d807`，本次合入 `ab116657`（GAS 效果 Tag 条件）和 `bffd2b91`（Config 整包注册的受控执行）。合并快照与实际受测树一致（`29ad1cedcbb06536bb2d89b8fce0328f0de80cb3`），差异空白检查通过。

## 执行与结果

Windows，Unity `2022.3.62f2c1`，2026-12-11。在协调工作区的同一个 Editor 中通过 Unity Pipeline 重编译，`recompile_status` 为 `completed`、`failed=false`、`errors=[]`。使用 `unity command run_tests --mode editor --async_tests true` 无过滤执行 EditMode，读取 `test_status` 的最终结果：

| 总数 | 通过 | 失败 | 跳过 | 不确定 | 耗时 |
|---:|---:|---:|---:|---:|---:|
| 648 | 648 | 0 | 0 | 0 | 391.02 秒 |

核对终态包含 648 条明细，均为 `Passed`。本机原始响应保存在 `Temp/is004-editmode-pipeline.tsv`，不纳入仓库。两条分支之前的细分证据见 [GAS 效果 Tag 条件对照](gas-effect-tag-conditions-baseline.md) 与 [T022 Config 延迟关闭](T022-config-deferred-shutdown.md)，其计数不与本轮累加。

## 未覆盖

本轮未执行 PlayMode、Player 或独立 UPM 宿主，不验收 GAS 官方表格、旧协调接口退役以及 ECS/GAS D–G 的其他事项。Inventory 探针未纳入合并。
