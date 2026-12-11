# T022 Config 数据包注册的延迟关闭验收

最后编辑版本：未发布。对应 [D017](../designs/D017-architecture-deferred-shutdown.md) 与 [I021](../implementations/I021-config-deferred-shutdown.md)。

## 迁移前对照

2026-12-11，Windows，Unity `2022.3.62f2c1`，独立 Config 工作树；共同基线 `493d8071b9aac831f8a74af9472815b2b8342387`，生产路径仍使用旧 `ProtectExecution()`。用 Unity batchmode 的 `-runTests -testPlatform EditMode -testFilter DeferredShutdownFinishesTheEntireRegistration` 运行 [TableModelTests](../../Assets/Tests/ConfigDataPacks/TableModelTests.cs) 的五个用例。NUnit XML 为 **5 通过、0 失败、0 跳过**。Editor 日志已写出测试完成（预定退出码 0），但进程未及时退出；最终以 XML 判定测试结果，不以批处理外层退出码判定。

包声明读取、数据源与解码器均可排队请求关闭；数据源和解码器抛异常仍分别按 `LoadFailed`、`DecodeFailed` 结算。五个用例都观察到在途重入被拒、后续表照常结算、关闭清理后读视图清空且注册以未就绪拒绝，证明这些是迁移前已具备的行为，不是更换桥接后新引入的语义。

## 迁移后回归

同一工作树和 Editor 版本。首次启动因旧对照进程仍占用项目锁，Unity 未执行测试（外层退出码 21）；旧进程退出后重跑，脚本编译无错误。用 Unity batchmode 的 `-runTests -testPlatform EditMode -assemblyNames` 筛选，核对退出码、NUnit XML 的程序集和数量。

| 组别 | 结果 |
| --- | --- |
| `NexusFramework.Config.Tests` | **46 通过、0 失败、0 跳过**，Editor 退出码 0 |
| `NexusFramework.Config.Addressables.Tests` | 单独尝试 EditMode，发现 0 项；该程序集的正式用例属 PlayMode，见 [T017](T017-config-addressables-source.md)，本次不计为通过 |

Config 回归含原有 40 项、旧路径对照的 5 项，以及 1 项自定义协调宿主用例。对照用例在受控桥路径复跑，仍能在关闭请求排队后提交后续表；读取数据或解码抛异常的表各自失败，不改变后续表的结果。回调中重入得到 `RegistrationInProgress`，关闭完成回调内已复位标记并以 `NotInitialized` 拒绝；返回后重试不读数据源。自定义协调宿主用例确认其 `IsClosing` 及 `ProtectExecution()` 仍被使用，并在注册退出后释放保护。

未单独运行非 `Architecture` 的外部宿主、PlayMode 或 Player；不验收 GAS 表接入或旧接口退役。
