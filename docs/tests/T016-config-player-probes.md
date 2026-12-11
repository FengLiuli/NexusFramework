# T016 Config Player 与十万行键成本验证

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| Windows x64 Mono Player 自检 | 已完成 | 实际构建成功、进程退出码 0，真实 Config Demo 报告预期值与拒绝诊断。 |
| Windows Mono 十万行成本 | 已完成 | 三次采样、相同校验值，最终采样原值已留存。 |
| [IL2CPP 对照](#取消项与验证边界) | 舍弃 | 未发布工作区：按用户决定取消本期对照。此前环境未就绪，未构建或运行。 |

## 范围与执行

验证调整后的 [R006 AC-05](../requirements/R006-data-pack-config.md#ac-r006-05-平台与成本)；探针见 [I013](../implementations/I013-config-player-probes.md)，真实示例见 [T014](T014-config-production-onboarding.md)。未发布工作区，基线 `0e085f2`。Windows 10 Pro `10.0.19045`，Intel Core i5-4440 3.10 GHz，Unity `2022.3.62f2c1`，Luban Runtime 固定 `1.2.0`。用本机现有 Mono 后端，只构建 `Assets/ConfigDemo/ConfigDemo.unity` 到临时目录，不改 PlayerSettings 或 Build Settings。最终构建 `build_fa73025a2ab3` 返回 `Succeeded`、0 错误。在构建目录执行：

```bash
./ConfigDemo.exe -batchmode -nographics -logFile config-mono.log -nf-config-verify -nf-config-bench
```

实际退出码为 `0`，`NF_CONFIG_DEMO_PASS` 报告 3 行，堆叠值 `24 / 6 / 8`，拒绝诊断 `AlreadyRegistered` / `WrongRowType`，失败后旧值仍为 `24`。[结构化实测记录](evidence/T016-config-mono.json)保留最终三次采样。

## 成本结果

每次 100,000 行，800,000 次查找，一半命中、一半缺失。数值和值域一致，纯字典及 Config 的各次命中校验值均为 `12997952`。下表为预热后的三次中位数：

| 路径 | 装载 | 800,000 次哈希 | 800,000 次查找 | 每行估算保留字节 |
|---|---:|---:|---:|---:|
| `Dictionary<string, int>`，Ordinal | 9.479 ms | 26.130 ms | 86.182 ms | 30.47 B |
| `Dictionary<int, int>` | 2.006 ms | 2.893 ms | 12.365 ms | 21.79 B |
| 完整 Config，字符串键 | JSON 解析 307.163 ms；表注册 480.494 ms | — | 140.975 ms | JSON 节点 558.08 B；已持有节点后注册额外 88.27 B |

第一次运行功能通过，但纯字符串字典采样出现负保留值；原因是 `GC.GetTotalMemory(true)` 的测量窗口可能包含前一次 Config 负载或旧字典的回收。调整为先独立测字典，保留已采样的字典并交替顺序，之后再测 Config；重建和重跑后的三次字典值一致，保留值以复测为准。字典的键、查询数组在计量前准备，数字不含字符串对象自身，不是进程峰值；Config 项的解析计时不含文件 I/O 和外部文本源语法检查，备注两阶段内存样本有波动。未设硬预算，费用不改变对外字符串键。

## 取消项与验证边界

按用户决定，IL2CPP 对照已移出本期 M4 验收，不再阻塞结项。此前未安装对应构建模块，亦未检测到受支持的 C++ x64 工具链和 Windows SDK，因此没有构建或运行 IL2CPP Player。Windows x64 Mono 的结果不外推到 IL2CPP 或其他平台；这次仅调整验收范围，没有移除运行时代码或断言不兼容。
