# T020 Core IS001 验收

最后编辑版本：未发布

对应 [IS001](../issues/IS001-core.md)、[I017](../implementations/I017-core-after-shutdown.md)、[I018](../implementations/I018-carrier-destroy-index-snapshot.md) 与 [I019](../implementations/I019-key-index-registration-contract.md)。

## EditMode 回归

2026-12-11，Windows，Unity `2022.3.62f2c1`，`feat/ecs-carrier-foundation`。Unity Pipeline 编译无错误，分别按程序集异步运行并读取终态。

| 程序集 | 通过 | 失败／跳过 |
|---|---:|---:|
| `NexusFramework.Tests`（首次完整回归） | 532/532 | 0/0 |
| `NexusFramework.Tests`（补充审查用例后） | 532/533 | 1/0 |
| `NexusFramework.Tests`（复跑） | 533/533 | 0/0 |
| `NexusFramework.ECS.Tests` | 45/45 | 0/0 |
| `NexusFramework.Config.Tests` | 40/40 | 0/0 |

Core 回归包括：关闭成功后订阅收到终态和正确的 ID、组件已解绑、反初始化中退订生效、异常监听者不阻断后续派发、工厂仅在通知之后回收注册及 ID、失败和未初始化路径不发通知；既有延迟关闭用例继续通过。销毁索引测试覆盖外层快照、回调内注销和注册、嵌套及后续销毁。`KeyIndexTests` 继续覆盖幂等登记和映射冲突不覆盖。

独立审查未发现确定的运行时缺陷。针对审查指出的覆盖缺口，补充了 After 回调新增订阅不会参与当前派发、退出后无残留的断言；销毁索引测试独立验证注册和注销使快照失效，以及回调确实在锁外执行。上述补充专项分别为 2/2、1/1 通过；之后一次 Core 全量回归有 1 项失败，结果文件被后续运行覆盖，未取得该项明细。Core 完整复跑 533/533 通过，未复现该失败；工作区最终编译状态无错误。

## 销毁分配

使用 Unity Pipeline `run_script` 在同一 Editor 主线程执行。每组使用新架构和 `BaseCarrierService`，注册一个 Carrier 类型及 0、1 或 8 个空 `CarrierIndex<int>`。批量创建并销毁 4096 个实例预热，再创建 4096 个实例；仅对最后 4096 次成功的 `DestroyCarrier` 开启 `ProfilerRecorder`（`ProfilerCategory.Memory`、`GC.Alloc`、容量 32768、`CollectOnlyOnCurrentThread`、不合并帧样本）。销毁返回后立即停止采集。各组前后各测两次，计数相同。

| 索引数量 | 优化前 `GC.Alloc` 样本数 | 优化后 `GC.Alloc` 样本数 | 每次销毁少采到的分配次数 |
|---:|---:|---:|---:|
| 0 | 20,480 | 20,480 | 0 |
| 1 | 24,576 | 20,480 | 1 |
| 8 | 24,576 | 20,480 | 1 |

只比较采样**次数**。该标记的样本单位是 `TimeNanoseconds`，不能当作字节数；此 Editor 的 `GC.GetAllocatedBytesForCurrentThread()` 对三组均返回零差值，未用于结论。索引列表稳定时，优化消除了原来的每次销毁快照分配，销毁整体仍有分配。未测注册表高频变更、ECS 分配、PlayMode 或 Player/IL2CPP。
