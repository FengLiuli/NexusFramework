# NexusFramework.AI

**`com.nexusframework.ai` · `0.1.0-pre.1` · 预发布**　[接入与知识](Documentation~/index.md) · [变更记录](CHANGELOG.md) · [完整宿主示例](Samples~/QuickStart/QuickStart.cs)

框架在每个 Carrier 上保存记忆、偏好、思考依据、候选效用和意图反馈，按该个体的算力完成全局或分组决策。宿主提供事实、公式和约束，选择是否执行意图，再报告已知结果。可以单独接入 AI，无需 GAS。

## 从空工程接入

面向 Unity 2022.3。AI 单独提供，原有 All 组合不含本包。请使用下面的配套版本。运行时无需 NexusAtlas。

| 包 | 版本 | 用途 |
|---|---|---|
| `com.nexusframework.core` | `3.0.0-pre.2` | 架构、服务和载体契约 |
| `com.nexusframework.ecs` | `0.3.0-pre.2` | World、帧推进、缓冲 Trait 和快照 |
| `com.nexusframework.ai` | `0.1.0-pre.1` | 个体记忆、思考、决策与反馈 |

**旧标签 `ecs-v0.3.0-pre.1` 缺少 AI 需要的公开缓冲接口。** 如果提示找不到 `ECSCarrierService.RegisterBufferTrait` 或 `ECSSystemFrame` 上的 `GetBufferCarrierIds`、`TryReadBuffer`、`TryWriteBuffer`，先核对实际安装的 ECS 和 Core 版本。

### Git UPM

先保存 `Packages/manifest.json` 和 `Packages/packages-lock.json`。使用已发布标签时，将[三包安装片段](https://github.com/FengLiuli/NexusFramework/blob/ai-v0.1.0-pre.1/Release/ai-v0.1.0-pre.1/upm/ai.json)中的三项依赖并入现有 `dependencies`。保留其他依赖，排查同名嵌入包、源码副本或旧 `file:` 路径。

解析后检查锁文件中三项的 `source` 为 `git`，路径各自指向对应包，`hash` 均为这组标签指向的同一交付提交。核对实际缓存中每个 `package.json` 的包名与版本。使用尚未打标签的候选时，可按下节从配套源码安装。

### 本地 UPM

在配套源码根目录运行 `python -I Tools/generate-upm-manifest.py ai`，将输出的 `dependencies` 合入工程清单。工具只打印本地片段。若游戏工程与名为 `NexusFramework` 的仓库目录并列，也可使用以下相对路径。路径从游戏工程的 `Packages` 目录起算。

```json
{
  "dependencies": {
    "com.nexusframework.core": "file:../../NexusFramework/Assets/NexusFramework",
    "com.nexusframework.ecs": "file:../../NexusFramework/Assets/NexusFramework.ECS",
    "com.nexusframework.ai": "file:../../NexusFramework/Assets/NexusFramework.AI"
  }
}
```

AI 直接依赖 Unity Entities `1.3.15` 和 Collections `2.5.7`，ECS 另依赖 Burst `1.8.19` 和 Mathematics `1.3.2`。离线使用时需预先备好对应 Unity 依赖。解析后在 `Packages/packages-lock.json` 核对三个 NexusFramework 条目均为 `local`，且路径指向预期目录。项目 asmdef 引用 `NexusFramework`、`NexusFramework.ECS`、`NexusFramework.AI`、`Unity.Entities` 和 `Unity.Collections`。按项目的 Job 实现另加所用程序集。

### 源码接入

本仓库原工程已经按源码装配。其他工程也可保留上述 Unity 依赖，将三个包目录连同各自的 `.meta` 放入 `Assets`，保留原 asmdef。每个工程只装一份对应程序集，避免同时复制源码又通过 `file:` 引入同一个包。

### 运行 Quick Start

通过 Package Manager 导入 AI 包的 **Quick Start** 示例，或直接把包内 `Samples~/QuickStart` 整个目录复制到项目的 `Assets/Samples/QuickStart`。两种方式选一种。示例自带 `NexusFramework.AI.Samples.QuickStart` 程序集。若调用端有自己的 asmdef，除前述引用外再引用该示例程序集。

将以下代码保存为 `Assets/RunAIQuickStart.cs`，挂到一个启用的 GameObject，进入 Play 模式。也可以在 Unity 主线程直接调用 `NexusFramework.AI.Samples.QuickStart.Run()`。

```csharp
using NexusFramework.AI.Samples;
using UnityEngine;

public sealed class RunAIQuickStart : MonoBehaviour
{
    private void Start()
    {
        var snapshot = QuickStart.Run();
        if (snapshot.TryGetFeedback(1, out var result))
            Debug.Log($"操作 {result.Intent.Candidate.Operation}，意图 {result.Intent.Sequence}，" +
                      $"反馈 {result.Status}，余额 {snapshot.Balance}");
    }
}
```

预期输出为「操作 42，意图 1，反馈 Succeeded，余额 0」。示例初始化独立架构，创建载体并挂载 AI，报告自己和掩体的位置，声明距离、代价和移动效用。距离为 10，代价权重为 2，效用为 80。三次首算和一次全局决策各花 1 点。示例拉取意图，模拟执行方报告成功，保存反馈快照后销毁载体并释放架构。没有实际移动场景对象。

返回的快照来自反馈发布批次。用 `snapshot.Global.Choice` 和 `snapshot.Global.LastSuccessBatch` 查看前一次选择。此时 `snapshot.Global.Decided` 为 false，反馈本身没有触发新的决策。该快照可继续查询，原挂载已结束。

### 用公开接口核对结果

| 检查位置 | 示例返回值 |
|---|---|
| `snapshot.TryGetThought(11, out var distance)` | 返回 true，`distance.Result` 为 10 |
| `snapshot.TryGetThought(12, out var cost)` | 返回 true，`cost.Result` 为 20 |
| `snapshot.TryGetCandidate(42, out var move)` | 返回 true，`move.Utility.Result` 为 80 |
| `snapshot.Global.Choice.Operation` 与 `snapshot.Global.LastIntentSequence` | 操作 42，序号 1 |
| `snapshot.TryGetFeedback(1, out var report)` | 返回 true，`report.Status` 为 `Succeeded` |

### 更新与回退

1. 保存原清单、锁文件、调用代码和本地包版本。若已修改导入的示例，保留项目副本。先核对现有包的精确依赖，避免把旧 All 组合中的部分依赖直接换成新版本。
2. 一起更新三个依赖的来源，检查实际解析的版本和提交。重新导入配套示例并核对上表，再接入自己的宿主。停止旧宿主后重新取得挂载身份、活动实例和消费游标。
3. 若要回退，先恢复与旧版本配套的调用代码、程序集引用和示例，再恢复原清单、锁文件以及本地包目录。重新解析并核对旧组合。首次接入前没有 AI 的工程，也要撤下新增的启动脚本和示例引用。

## 在已有架构中接入

完整注册顺序见 [SampleHost.RegisterComponents](Samples~/QuickStart/QuickStart.cs)。把示例的初始化工作并入自己的架构后，由现有宿主统一推进 ECS。已装配 ECS 的宿主只需在首次成功开帧前装配 AI 一次。以下片段使用 `System`、`NexusFramework.AI` 和 `NexusFramework.ECS` 命名空间，按各自示例的初始条件单独使用。

按 ECS 的装配方式初始化架构，在第一次开帧前执行一次 `var ai = new AIService(store, Compute, capacity: 8, refillPerSecond: 0);`。
`store` 是该架构的 `ECSCarrierService`，`Compute` 是下文的阶段回调。上限须至少为 1，初始余额为 0，默认上限为 100。
通过 `after` 指定 AI 的前置系统。后序系统向 `runtime.RegisterSystem<T>` 传入 `after: new[] { AIService.SystemType }`。

1. 在 `store.Submit` 的操作数组中加入 `AIService.Attach(target)`。参数可用已有 Carrier ID 或与创建操作共用的待定引用。
2. 下一次成功开帧后用 `ai.TryRead(id, out var snapshot)` 取得 `snapshot.Agent`。同批后序系统用 `ai.TryRead(frame, id, out var current)` 读取本次模拟副本。
3. 在宿主线程提交以下输入。返回 true 表示已入队。AI 系统在 `prepare` 取走输入并再次核对挂载身份，计算回调中收到的新输入留到下批。
4. 通过 `AIService.Detach(target)` 或销毁 Carrier 回收。重挂需重新读取个体句柄。

```csharp
var agent = snapshot.Agent;
ai.Report(agent, 1, 0, 0);       // 自身位置也要报告
ai.Remember(agent, 2);           // 知道有该对象，尚不知道位置
ai.Report(agent, 2, 6, 8);
var positions = new[] { ThoughtInput.Position(1), ThoughtInput.Position(2) };
ai.Declare(agent, 11, ThoughtStage.Consideration, 100, positions, attention: 2);
ai.Declare(agent, 12, ThoughtStage.Consideration, 100, positions);
ai.Declare(agent, 13, ThoughtStage.Valuation, 200, new[] { ThoughtInput.Result(11) });
ai.Grant(agent, 2.5);
```

按下文的规则，第一批仅计算一次距离。来源 11 和 12 同读 10，余额为 1.5。第一批分配名额时尚无距离结果，
来源 13 到下一批才首次获配，算出 90，余额为 0.5。每批调用一次 `runtime.EndFrame()`，外部通过下次成功的 `runtime.TryBeginFrame()` 查看新快照。

对象、定义和手工声明的需求来源使用正整数。来源标识由宿主为一次行为绑定内的一条需求分配。每个来源最后一次 `Declare` 或 `Withdraw(agent, source)` 生效。
`Declare(agent, source, stage, definition, inputs, attention = 1, parameter = 0, assumption = 0)` 复制输入。
按阶段、定义、参数、假设和有序的实际输入身份共享问题，多个来源取最大注意系数。改变注意系数不会重置结果。
只有考虑因素读取位置和标量事实，按记忆对象代次绑定。`Forget(agent, subject)` 移除该对象的位置和全部事实。重报同名对象产生新代。
后续阶段的标量依赖通过本个体的上游来源解析，必须指向更早的阶段。缺失或无法解析的来源不产生有效下游项。评价阶段还可显式读取个体偏好。
`ThoughtInput.Result(11, trackComputation: true)` 可改为跟踪计算修订。独立复核用 `RequestReview(agent, source)`。

## 批量规则

```csharp
static void Compute(ThoughtBatch batch)
{
    foreach (var offer in batch.Offers)
    {
        if (!batch.TryStart(offer, out var work)) continue;
        var input = work.Inputs;
        if (work.Definition == 100)
        {
            var x = input[1].X - input[0].X;
            var y = input[1].Y - input[0].Y;
            batch.Complete(work.Ticket, Math.Sqrt(x * x + y * y));
        }
        else if (work.Definition == 200) batch.Complete(work.Ticket, 120 - 3 * input[0].Value);
        else if (work.Definition == 300 && work.Candidate.Operation != 0)
            batch.Complete(work.Ticket, work.Parameter); // 下例固定净效用
        else if (work.Definition == 400 && work.Change.Kind == ChangeKind.Start)
            batch.Complete(work.Ticket, work.Parameter - (work.Change.IsCombined ? 35 : 0));
        else if (work.Definition == 500) batch.Complete(work.Ticket, input[0].Value);
        else if (work.Definition == 501) batch.Complete(work.Ticket, input[0].Value * input[1].Value);
        else if (work.Definition == 502) batch.Complete(work.Ticket, 100 - input[0].Value);
        else batch.Fail(work.Ticket, 1);
    }
}
```

每次回调处理一个 `batch.Stage` 的所有个体，可先逐项 `TryStart`，把输入组织到宿主的 Job 中，在回调返回前完成 Job 并用对应票据回传。
`TryCancel(offer)` 或未开始不扣点。开始一次扣本人 1 点，失败不退还。开始后未回传按失败码 −1 结束。
`Complete(ticket, result)` 和 `Fail(ticket, reason)` 返回 `ThoughtReceipt`，仅 `Accepted` 结束该项。
`ticket.Thought.Owner`、`ticket.Thought.Slot`、`ticket.Thought.Generation`、`ticket.Batch` 和 `ticket.Basis` 均需匹配。
每次读取 `work.Ticket` 都获得独立的依据数组。直接复制票据结构体仍会共享其中的数组。回调结束后该批次对象关闭。宿主回调抛出异常遵循 ECS 的整帧失败约定。

## 候选与全局选择

从另一个余额为 0、无自动补充的个体开始，沿用上面的 `Compute`。操作 41 表示进攻甲，操作 42 表示撤退。

```csharp
var agent = snapshot.Agent;
ai.Remember(agent, 2);
ai.DeclareCandidate(agent, 41, 300, Array.Empty<ThoughtInput>(), target: 2, parameter: 80);
ai.DeclareCandidate(agent, 42, 300, Array.Empty<ThoughtInput>(), parameter: 60);
ai.Grant(agent, 3);
```

| 批次输入 | 当前可比 | 最近一次选择 | 本批决策 | 结余 | 下次成功开帧后新消费者可读 |
|---|---|---|---|---|---|
| 上述声明 | 进攻甲 80、撤退 60 | 尚未比较 | 否，批首尚无分数 | 1 | 无 |
| 无新输入 | 进攻甲 80、撤退 60 | 进攻甲 | 是 | 0 | 1 号，进攻甲 |
| `ai.Forget(agent, 2)` | 撤退 60 | 原来的进攻甲 | 否 | 0 | 无 |
| `ai.Grant(agent, 1)` | 撤退 60 | 撤退 | 是 | 0 | 2 号，撤退 |
| `ai.Remember(agent, 2)` | 撤退 60 | 撤退 | 否，新一代进攻尚未算分 | 0 | 2 号，撤退 |

### 声明与资格

`DeclareCandidate(agent, operation, definition, inputs, target = 0, allowed = true, attention = 1, parameter = 0, assumption = 0)`
为一个操作键声明专属的 `Utility`。手工声明的键为正整数，与普通需求来源分开。目标 0 表示无目标，其他目标必须有本人的对象记忆。

外部来源可用 `TryProvideBehavior(agent, definition, out var lease)` 一起提供一条考虑因素需求和一个读取该结果的开始操作。`BehaviorDefinition.Key` 是项目行为键，供 `Change.Behavior` 使用。每次成功申请都会分配新的负键，提供者需保存原凭据，来源结束时调用 `lease.Withdraw()`。用 `lease.IsPublished` 核对发布，再按 `lease.Source` 和 `lease.Operation` 查询。已发布的操作也可参与分组、冲突、条件开关和复核。手工声明与撤下接口不能覆盖这些专属键。
输入可为空，或用 `ThoughtInput.Result(source)` 绑定考虑因素和评价。目标身份不提供坐标，位置仍须经考虑因素计算。
宿主从 `work.Candidate` 读取候选身份，按原票据提交有限的净效用。普通标量工作的 `Candidate.Operation` 为 0。

- 同一操作键按批首最终声明生效。用 `WithdrawCandidate(agent, operation)` 撤下。目标或上游身份丢失时对应候选消失，声明保留到撤下为止。
- `snapshot.Candidates` 和 `snapshot.TryGetCandidate(operation, out var candidate)` 返回存活候选。`candidate.Ref` 包含个体、操作、目标、目标代次和本次存活代次。专属效用与候选同时换代。切换目标、改变计算定义或参数、上游换代、跨批撤下重建都要重新算分。
- `SetCandidateAllowed(agent, operation, false)` 暂停该项比较和效用计算，保留身份与旧分。恢复时可继续使用。需要主动重算时用 `RequestCandidateReview(agent, operation)`，无须改动定义。
- `candidate.Comparable` 要求条件允许且 `candidate.Utility.HasResult` 为真。零分、负分和等待重算的旧分都有效。效用同时列在 `snapshot.Thoughts`，没有普通来源。

### 读历史与当前输入

首次声明候选后，默认的 `snapshot.Global` 保持同一 `Ref` 直至个体卸载或切换到显式组。纯标量个体的 `Global` 为 null。
全局决策独立于普通标量 `Decision`，只通过 `Global` 读取，不交给宿主回传。

- `Current` 按操作键列出当前可比项，`Basis` 记录最近一次实际比较的输入。每条包含完整 `Candidate`、效用引用 `Utility`、`ResultRev` 和 `Score`。成员身份变化递增 `SetRev`，上次已读的集合修订为 `BasisSetRev`。
- `HasResult` 表示曾经比较，`Keep` 表示该次决定维持。否则在有结果时用 `Choice` 查看当时选中的完整身份。历史中的操作键可能已指向另一代，不能只按键确认身份。`Decided` 只表示本批实际比较过。
- 全局注意系数为 1，和其他项共用本人预算。没有首答或仍有未处理变化时 `Pending` 为真。空集合不开始，不扣点，恢复后重新判断。批首已有可比项和历史结果时，获配效用可为全局决策争取预留名额。到决策阶段读取最新分数，仅预留且输入未变时跳过。
- 每次比较扣 1 点，取最高正分，同分取较小的操作键。全部非正时维持。`ComputationRev` 每次比较递增，`ResultRev` 仅在首次比较、维持与选择切换或所选候选身份改变时递增。

### 拉取已发布的全局意图

每个消费者为每次挂载保存独立的 `IntentCursor`，初始为 `default`。例如，为上例个体创建一个 `IntentReader`，在宿主线程跨帧复用它。

```csharp
sealed class IntentReader
{
    private IntentCursor mCursor;

    public void Poll(AIService ai, AgentRef agent, Action<DecisionIntent> receive)
    {
        if (ai.TryPullIntent(agent, ref mCursor, out var intent)) receive(intent);
    }
}
```

`TryPullIntent` 只读最近一次成功开帧发布的快照。即使在同批后序系统中，或在 `EndFrame` 后，也要等下次成功开帧才读得到本批变化。暂停拒绝开帧时仍可读上次发布的内容。

- 首次成功时游标的 `IsBound` 变为真，`Agent` 绑定该 World、Carrier 和挂载代次，`Sequence` 记下已读序号。没有新内容、身份不符或非宿主线程时返回 false，输出为 `default`，游标不变。重挂后用新的个体句柄和游标。
- `DecisionIntent.Agent` 与 `Sequence` 共同标识意图。`Candidate.Operation` 是本次声明的操作键，目标与代次见 `Candidate`。上例进攻的操作键为 41，打分参数 80 仅用于效用计算。`Decision`、`Batch`、`ComputationRev` 和 `ResultRev` 记录最初发出这条意图的决策引用、批次和两项修订。
- 实际决策首次选中具体候选时发出 1 号，改选或选中新代递增。重算仍选同一代保留原号和出处。决定维持时清除意图，不占序号，之后再选原候选也发新号。
- 所选候选失去比较资格时，原意图随该批发布停止可读。仅恢复资格仍不可读。再次实际选中同一代且期间没有维持或改选时，恢复原意图，已读者不会重复收到。其他成员变化不影响仍有资格的选择。
- 默认全局模式只保留最近一条，错过多次改选时直接读最新有效项。发布和拉取不扣算力。游标在拉取成功时已推进，后续处理是否成功由宿主掌握。

## 分组与相容改变

从一个新个体开始，沿用上面的固定分数公式。操作 41 表示站射，42 表示撤退，43 表示观察。站射与撤退冲突，观察可与两者并行。

```csharp
var agent = snapshot.Agent;
ai.DeclareCandidate(agent, 41, 300, Array.Empty<ThoughtInput>(), parameter: 90);
ai.DeclareCandidate(agent, 42, 300, Array.Empty<ThoughtInput>(), parameter: 60);
ai.DeclareCandidate(agent, 43, 300, Array.Empty<ThoughtInput>(), parameter: 10);
ai.DeclareGroup(agent, 11, new[] { 41 }, attention: 4, order: 2);
ai.DeclareGroup(agent, 12, new[] { 42 }, order: 1);
ai.DeclareGroup(agent, 13, new[] { 43 }, order: 3);
ai.SetConflict(agent, 41, 42);
ai.Grant(agent, 6.5);
```

首批算三次效用，余 3.5 点。下一批三个组各花 1 点决策，余 0.5 点。第 12 组先获采纳，第 11 组虽然注意系数和站射分数更高，仍被第 12 组挡住。第 13 组提出的观察获采纳。下次成功开帧后，第一次批量拉取可取得 1 号撤退和 2 号观察。

### 设置范围和约束

- `DeclareGroup(agent, group, operations, attention = 1, order = null)` 要求组键与操作键为正整数。复制操作数组，按键去重排序。空数组表示空范围。注意系数要求有限、非负。重声明以批首最后一次设置为准。
- 只要存在显式组，`snapshot.Global` 就是 null。`snapshot.Groups` 只列显式组，按键升序排列。用 `snapshot.TryGetGroup(group, out var decision)` 查找。每组独立记录 `Ref`、`Current`、`Basis`、`Choice`、修订和本批获配情况。修改成员、注意系数或裁决顺序保留组身份。
- `WithdrawGroup(agent, group)` 撤组。隔批重建同键组会获得新身份。撤下最后一组后，曾声明过候选的个体恢复默认 Global。模式切换要求重新决策，候选的已有分数仍可用。
- 分组只筛选比较范围。同一候选跨组共用一份效用。每个组独立参加本人的就绪和预留分配，一次实际比较扣 1 点。若只剩第 11、12 组就绪，1.5 点只够第 11 组决策，2.5 点能让两组都决策，均余 0.5 点。
- 不同操作默认相容。`SetConflict(agent, first, second)` 设置两个不同正整数操作键间的对称冲突，传入第四个参数 `false` 解除。变更冲突或裁决顺序会让相关组重新竞争，重复设置相同内容不产生新消耗。被挡住的组在阻挡它的选择失去支持时也可重新竞争。

### 读取本批裁决

每个实际决策的组最多提议一个改变。按 `Order` 从小到大，值相同再按组键从小到大裁决，省略 `order` 时取组键。只与本批已经采纳的改变比较，受阻方不会再挡住别人。裁决不扣点。

| `decision.Proposal` | 本批含义 |
|---|---|
| `None` | 未实际比较，历史选择不参加裁决 |
| `Keep` | 实际决定维持，撤回本组的支持 |
| `Accepted` | 采纳这个候选，允许与其他相容项并行 |
| `Duplicate` | 已有组提出并获采纳的同代候选，本组共同支持它 |
| `Blocked` | 与本批先采纳的改变冲突 |

`Duplicate` 和 `Blocked` 的 `RelatedGroup`、`RelatedCandidate` 指向先获采纳的一方。`Choice` 记录本组自己的比较结果。比较修订与裁决结果分开，仍选原候选时，即使受阻改为采纳，`ResultRev` 也不增。

### 一次拉取多个改变

```csharp
sealed class GroupReader
{
    private IntentCursor mCursor;

    public void Poll(AIService ai, AgentRef agent, Action<DecisionIntent> receive)
    {
        if (ai.TryPullIntents(agent, ref mCursor, out var changes))
            foreach (var change in changes) receive(change);
    }
}
```

- `TryPullIntents` 适用于两种模式，沿用全局拉取的线程、挂载和开帧约束。返回当前有效且该消费者未读的改变副本，按序号升序。失败时返回空数组并保留游标。单条 `TryPullIntent` 仅服务于 Global，显式组模式下返回 false。
- 每次挂载共用一条递增序号，切换模式继续计数。意图的 `Group` 是最初提议组键，默认 Global 为 0，`Decision` 是该组当时的完整引用。重复支持、同代重选以及相容的其他组改选均保留原号和出处。只要还有组支持同一改变，其中一组维持或退出不会撤掉它。
- 迟到的消费者取得当前仍有效的集合，包括以前批次发出且仍被支持的项。新采纳项取代与它冲突的旧项。若新增约束让两个旧项互斥且双方均未重新决策，两项都暂停可读，等实际决策。资格恢复仍需重选。已经结束的改变不补发。
- 每个消费者保留自己的完整游标。`Sequence` 表示已读的最大序号。例如 1 号暂时失效时先读了 2 号，后来同代重选恢复 1 号，未读过 1 号的消费者仍可取得它一次。已经读过 1 号的消费者不会再收到它。

## 已知行为、具体改变和结果反馈

### 报告并存的行为

以一个新个体为例。宿主已知它在蓄力射击，同时观察周围。在宿主线程调用 `ai.ReportActivity(agent, 701, 17, interruptible: true)` 和 `ai.ReportActivity(agent, 702, 9)`。701、702 为项目行为键，17、9 为执行方的实例编号，均需为正数。

AI 在下个批次入口接纳。成功开帧发布后，可以从 `snapshot.Activities` 读取两项事实，或用 `snapshot.TryGetActivity(701, out var shot)` 检索射击。行为报告不消耗算力，也不会自行创建候选。

- 每个行为键同时保留一个已知实例。相同报告幂等。状态初始修订为 1，`SetInterruptible(agent, shot.Ref, false)` 改变可解除状态时递增 `Revision`，实例身份不变。
- `shot.Ref` 同时包含所属个体、行为键、实例编号和本次存活代次。用 `EndActivity(agent, shot.Ref)` 报告这个实例结束。可以在同一批次入口前紧接着报告新实例。即使业务编号重用，新代仍需重新取得引用和解除许可。
- 新的调整、中断和解除许可须绑定已发布的存活实例。旧代、错误个体和本批已受理结束的引用会被拒绝。准备执行时还会按实际挂载和实例再次核对。

### 把放弃损失计入一次比较

沿用上面的 `Compute`。操作 42 想开始行为 703，业务参数 91 表示北墙。效用参数 80 表示撤离收益。宿主声明站定射击与撤退冲突，并同意放弃当时的这一次射击。

```csharp
static void ProposeRetreat(AIService ai, AgentSnapshot snapshot)
{
    if (!snapshot.TryGetActivity(701, out var shot)) return;
    var agent = snapshot.Agent;
    ai.DeclareChange(agent, 42, 400, Array.Empty<ThoughtInput>(),
        ActionChange.Start(703, argument: 91), parameter: 80);
    ai.SetActivityConflict(agent, 42, 701);
    ai.SetReleaseAllowed(agent, 42, shot.Ref);
    ai.Grant(agent, 2);
}
```

第一批只算一项效用，宿主从 `work.Change.Release` 识别射击 #17，将损失 35 计入净效用，得到 45。第二批决策选中该项。共花 2 点，发布一条组合意图。观察 #9 不受影响。若净效用不为正且没有其他正分项，实际比较后维持。

`DeclareChange` 在 `DeclareCandidate` 的 `inputs` 后增加 `ActionChange change`，后续目标、条件、注意系数、打分参数和假设沿用原接口。旧声明默认使用 `ActionChange.Start(operation)`。候选、效用工作和意图的 `Change` 保留同一业务含义。目标及其代次见 `CandidateRef`，打分参数 `Parameter` 不进入意图。

| 业务改变 | 需要的已知事实 |
|---|---|
| `ActionChange.Start(behavior, argument)` | 没有活动冲突时可单独开始。只有一个可解除且获准放弃的直接冲突时，`IsCombined` 为真，`Release` 指定需要放弃的实例 |
| `ActionChange.Adjust(shot.Ref, argument)` | `Activity` 指向仍存在的实例，可通过 `target` 指定新的记忆目标 |
| `ActionChange.Interrupt(shot.Ref)` | `Activity` 指向仍存在且允许解除的实例 |

用 `SetActivityConflict(agent, operation, behavior, false)` 移除冲突规则，或用 `SetReleaseAllowed(agent, operation, shot.Ref, false)` 撤销该次许可。组合由框架按当前规则生成，不能将已绑定解除实例的组合直接作为新声明。分组裁决会自动排除针对同一实例的不同调整、中断或组合解除，仍按原有组顺序裁决。各组共用同一候选时只计一次效用，交付时合并。

`CandidateSnapshot.Block` 解释活动约束。默认值 `None` 表示没有这类阻挡，宿主声明的 `allowed` 与首次效用要求仍然适用。已绑定实例结束时为 `MissingActivity`，不能解除时为 `NotInterruptible`，未取得本次放弃许可时为 `ReleaseRequired`。同时有多个直接冲突时返回 `MultipleConflicts`，`BlockingActivity` 给出按行为键排序的首个实例。受阻项不参与计算和比较。具体改变、业务参数、目标或绑定实例换代均需重新算分。

### 区分活动结束与整项结果

拉取到意图后，宿主可以先单独报告射击结束。等到确实获知撤退结果时，再用原来的 `DecisionIntent` 报告整项结果。以下两次调用可以分属不同批次。

```csharp
static bool ReportReleased(AIService ai, DecisionIntent original) =>
    original.Change.IsCombined && ai.EndActivity(original.Agent, original.Change.Release);

static bool ReportOutcome(AIService ai, DecisionIntent original, bool succeeded, int reason) =>
    ai.ReportFeedback(original.Agent, original, succeeded, reason);
```

| 发生的事 | 可观察结果 |
|---|---|
| 首次发布并拉取组合 | `snapshot.TryGetFeedback(original.Sequence, out var feedback)` 可读到 `Unknown`，报告批次为 0 |
| 只报告射击 #17 结束 | 已知射击移除，旧组合停止交付。撤退结果仍未知。单独撤退是新候选，须重新计算，示例净效用为 80 |
| 执行方报告撤退失败，原因 48 | 原意图的 `Status` 为 `Failed`，`Reason` 为 48，`Batch` 记录接纳该报告的批次。成功时为 `Succeeded` |

- `snapshot.Feedback` 提供当前保留的报告，`feedback.Intent` 保留原始出处。每条只接纳一次。已受理的重复反馈、错误挂载、过期或改选前的意图均不能覆写当前结果。收到有效结果后，这条意图停止交付。不会自动开始、取消或调整游戏行为。
- `CanReport` 表示该快照中整项结果仍可报告。一般要求意图有效且结果未知。单独报告所涉实例结束后，允许为仍保留的原选择补报结果。实例重建、改变目标、撤回声明、改选或切换模式会关闭这个窗口。原实例结束和整项结果也可同批报告。
- `ReportFeedback(agent, intent, succeeded, reason = 0, review = false)` 默认只记录结果。指定 `review: true` 时，仅请求复核仍存在的同代候选效用。复核照常竞争算力。重算不改变所选项时不重发。若当批复核直接导致改选，刚接纳的原结果仍会随本批发布一次。这里不维护长期报告历史。
- 回调中受理的报告留到下批。后序系统可在本批快照中查看变化，对外拉取和反馈身份校验使用已发布快照。暂停拒绝开帧期间不提前发布。

## 为什么没有撤退

保存当时的 `AgentSnapshot`，用 `snapshot.Explain(42)` 查操作 42 在 Global 中的情况，用 `snapshot.Explain(42, 12)` 查显式组 12。查询只读这份快照，不重新评分、不扣点、不推进意图游标。两名守卫各查自己的快照。换帧、重挂或销毁后，原来的快照仍然描述原挂载的那个批次。

例如，宿主判断撤退路线不可用时，可以调用 `ai.SetCandidateAllowed(agent, 42, false, reason: 407)`。407 的含义由项目解释。重新放行或使用不带原因的重载会清除旧码。条件、挡住实例和实际比较结果可能同时值得检查。

| 检查位置 | 能从这份快照确认的事实 |
|---|---|
| `Declared`、`Target`、`TargetMissing` | 是否声明过这个操作、目标是否仍在记忆中。没有声明时，无法从框架推断宿主为何没有提供它 |
| `Inputs`、`MissingSource` | 声明要求的直接输入以及第一个无法绑定的来源，0 表示没有。用 `TryGetDeclaredInputs(source, out var inputs)` 继续查该来源需要的记忆或上游 |
| `HostAllowed`、`HostReason` | 声明存在时，宿主是否允许比较。未提供业务原因时为 null，明确提供的 0 也是有效原因 |
| `RequestedChange`、`Candidate` | 所请求的业务改变与当前绑定出的候选。候选可能为 null。存在时检查 `Ref`、`Change`、`Block` 和 `BlockingActivity` |
| `Utility` | `Current` 中的 `Available` 指明哪些上游尚无首答。`HasResult` 为 false 表示尚未成功算分。同时有结果且 `Pending` 表示在等复核，旧估值和当时用过的 `Basis` 仍可查 |
| `Decision`、`InScope`、`Comparable` | 查询的组是否存在、该操作是否落在筛选范围内，以及当前是否有资格参与该组比较。组不存在时 `Decision` 为 null。范围和是否声明分开判断 |
| `Compared`、`Selected` | 只指本批实际比较和组内选择。比较过却未被选中时，查看 `Decision.Keep`，或在 `Decision.Basis` 核对分数及同分键。没有比较时不能据此说它分数低 |
| `Proposal` | 本批维持为 `Keep`。组内选中后可为 `Accepted`、`Duplicate` 或 `Blocked`，后两者沿 `Decision.RelatedGroup` 和 `RelatedCandidate` 查先采纳者。其他情况为 `None` |
| `Decision.Choice`、`LastProposal`、`LastSuccessBatch` | 最近一次实际比较的选择、提议结果和批次。即使本批没有比较，仍可用 `LastRelatedGroup`、`LastRelatedCandidate` 查上次冲突或合并对象。`Blocker` 保留等待复核的阻挡身份 |
| `Feedback`、`ChoiceFeedback` | 前者按当前候选的完整身份查，可能由另一组最先提出。后者还核对本组上次选择与 `LastIntentSequence`。两者都可能为 null。存在时检查 `Intent`、`Status`、`Reason`、`Batch` 和 `CanReport`。未知结果无法证明游戏已执行或已失败 |

沿引用继续检查直接依赖。下面的回调可以显示每个问题的当前输入、上次成功依据、分配评分、是否真正开始和失败码。

```csharp
static void InspectRetreat(AgentSnapshot snapshot, int group, Action<ThoughtSnapshot> inspect)
{
    var why = snapshot.Explain(42, group);
    if (why.Utility == null) return;
    inspect(why.Utility);
    foreach (var input in why.Utility.Current)
        if (snapshot.TryGetThought(input.Dependency, out var upstream))
            inspect(upstream);
}
```

用 `snapshot.Budget` 查本批分配前的余额，已包含补充和获赠点数。`Spent` 为实际扣点数，`Balance` 为结余。按 `Ready`、`Priority` 和 `Grant` 检查就绪项是否获得名额。评分高低不能解释输入缺失或条件排除。普通项与组决策的 `StartOrder` 是本人本批实际开始的先后次序，从 1 计，0 表示未开始。开始后失败仍付费，`LastSuccessBatch` 只在成功时更新，未成功过为 0。

快照只保留当前状态和各项最近成功依据。旧引用无法解析时，不按复用的槽位或操作键替换它。若需要完整回放，由宿主按挂载和批次保留所需的历史快照。

## 标量事实与个体偏好

以一个新个体为例。对象 3 表示箭袋，事实键 41 表示余量，偏好键 51 表示宿主设定的代价权重。公式由上面的 `Compute` 提供。

```csharp
static void PriceArrows(AIService ai, AgentRef agent)
{
    ai.ReportFact(agent, 3, 41, 8);
    ai.SetPreference(agent, 51, 2);
    ai.Declare(agent, 21, ThoughtStage.Consideration, 500,
        new[] { ThoughtInput.Fact(3, 41) }, attention: 2);
    ai.Declare(agent, 22, ThoughtStage.Valuation, 501,
        new[] { ThoughtInput.Result(21), ThoughtInput.Preference(51) });
    ai.DeclareCandidate(agent, 61, 502, new[] { ThoughtInput.Result(22) });
    ai.Grant(agent, 4);
}
```

四批依次首次算出余量 8、代价 16、效用 84 和全局选择。把权重改为 3，补充 3 点，下一批评价可重算为 24，已获预留的效用读到 24 并算出 76，决策再读 76。客观余量仍为 8，考虑因素不重算。只改变 `attention` 时，各项的数值与依据都保留。

| 输入 | 允许阶段 | 读取与修订 |
|---|---|---|
| `ThoughtInput.Position(subject)` | 考虑因素 | `Subject`、`MemoryGeneration`、`X`、`Y`，每次报告更新位置修订 |
| `ThoughtInput.Fact(subject, key)` | 考虑因素 | `Subject`、`MemoryGeneration`、`Key`、`Value`，每次报告只更新此对象的这个事实键 |
| `ThoughtInput.Preference(key)` | 评价 | `Key`、`Value`，首次设置或数值改变时递增版本 |
| `ThoughtInput.Result(source)` | 评价、效用、标量决策 | `Dependency`、`Value`，默认读取上游结果修订 |

对象键、事实键和偏好键使用正整数，数值必须是有限的 `double`。布尔值和枚举可由宿主编码。事实报告会建立对象记忆，位置依然可以未知。先调用 `Remember` 可让缺少某键的思考项等待输入。`Revision` 为 0 表示尚无报告，`Available` 为 false，不能开始计算。数值 0 是有效输入。偏好独立于对象，同号对象被遗忘时偏好仍保留。

`snapshot.Facts` 和 `snapshot.Preferences` 列出已有值，也可以用 `TryGetFact(subject, key, out var fact)`、`TryGetPreference(key, out var preference)` 按键查询。修改事实或偏好只影响读取它的思考项，更新已有值不会重建问题。当前输入见 `Current`，上次成功计算真正使用的输入见 `Basis`。

## 可靠性与算力分配

按服务设置公式。以下示例为定义 500 设置线性衰减，定义 100 只在两位置的相对向量改变时降低可靠性。

```csharp
static void ConfigureScores(AIService ai)
{
    ai.SetReliability(500, Reliability.ByDelta(100));
    ai.SetReliability(100, (current, basis) =>
    {
        bool sameX = current[1].X - current[0].X == basis[1].X - basis[0].X;
        bool sameY = current[1].Y - current[0].Y == basis[1].Y - basis[0].Y;
        return sameX && sameY ? 1 : 0;
    });
    ai.SetPriority((attention, reliability) => attention * (1 - reliability));
}
```

生命值上次算过 100，先报告 90，再报告 80，期间没有成功重算。用 `ByDelta(100)` 得到的可靠性依次为 0.9、0.8。若在 90 时重算成功，下一次从 90 比到 80，可靠性为 0.9。两个位置从 0、10 移到 5、15，示例自定义公式仍给 1，按绝对位移的 `ByDelta(10)` 则给 0.5。

- `SetReliability(definition, evaluate)` 按正整数计算定义生效。委托依次收到当前输入、上次成功依据的只读副本，按声明角色顺序排列。共用定义的项应使用相同的输入约定。默认按修订判断，可显式传入 `Reliability.ByRevision`。值相同的新事实报告仍有新修订。
- `ByDelta(threshold)` 按最大差值从 1 线性降到 0。`ByThreshold(threshold)` 在最大差值达到阈值时给 0，其余给 1。位置取二维欧氏距离，标量取绝对差。阈值必须为正且有限，其他值抛出 `ArgumentOutOfRangeException`。
- 每批按本人余额分配。注意系数 C 是非负有限数。无结果时 R 为 0，未发生输入变化时为 1，显式请求复核时为 0。普通项已有结果且直接修订变化时才调用配置的可靠性公式。组决策沿用二值判断。自定义 R 超出 [0, 1] 或非有限时回退为 0。
- `SetPriority(evaluate)` 依次传入 C、R，默认优先级 P 为 `C * (1 - R)`。允许自定义有限负分，越大越优先。返回非有限值时使用默认公式。R 为 0 的已有结果仍可读，R 为 1 的未处理变化也可获配。评分不修改结果、需求或成功依据，不扣点。
- 公式设置在宿主线程调用，传 `null` 恢复默认。设置影响下次 AI 批首分配，计算回调中改动不会改变本批名单。评分委托须为纯函数，评分期间对同一服务提交输入或修改公式会返回 false。委托抛出异常遵循 ECS 的整帧失败约定。

## 标量读取与预算

`snapshot.TryGetThought(source, out var thought)` 按来源读取同一问题。用 `thought.HasResult` 区分未计算与零。
`Current` 是当前直接输入，`Basis` 是上次成功实际读取的输入。每次成功递增 `ComputationRev`，首次或数值改变才递增 `ResultRev`。
`Pending` 表示还有计算需求。通过 `Grant`、`Status`、`Started`、`FailureCode` 查看最近一批执行情况。
`snapshot.TryGetMemory(subject, out var memory)` 可检查位置及其修订。`snapshot.Balance` 是结余。

名额在批首按个体固定。普通项和组决策快照中的 `Attention`、`Reliability`、`Priority`、`Ready` 记录分配当时的 C、R、P 和就绪状态。读快照不会重新评分。计算后 `Pending` 可能已改变。
先按 P 降序选取输入齐备的就绪项，再沿获配项直接后继为已有结果的项预留。两层各自同分时用稳定问题键，组决策同分按组键。默认公式下仅获预留的项批首 R 为 1，P 为 0，`Ready` 为 false，若上游在本批改变了输入，仍可实际开始。
四阶段依次为 `Consideration`、`Valuation`、`Utility`、`Decision`，回调只收到当时仍需开始的工作。跳过后不改派。
各个体按 `EndFrame(elapsedSeconds)` 的时间补充算力，保留整点和小数直到达到上限。每次有效位置报告都增加修订，标量结果按有限 `double` 判等。
工作区每批从载体缓冲恢复，回收后保留的票据不能继续写入。已知活动、比较范围、冲突、选择、意图和结果分行保存在同一载体上。
组合限一个可解除的直接冲突。任意组合搜索、实际执行器、自动重试、GAS 调用、跨批异步计算和存档未接入。

## 故障和收尾

检查 `Submit` 的队列状态、成功开帧后的逐项回执，以及 AI 输入与结果接收的返回值。暂停期间开帧被拒时，保留此前快照，等宿主恢复后再开帧。系统或计算回调抛出异常时，ECS 会让本轮发布失败，已封口的操作可能收到 `PublicationFailed`。旧快照仍可读，内部写入没有回滚保证。停止向故障架构提交工作，由所有者释放并重建，再按新的挂载身份报告所需状态。

宿主负责在计算回调返回前完成自己的 Job 并释放原生资源。正常收尾时可先撤挂或销毁载体，推进到回执可读，再由架构所有者调用 `Dispose()`。外部反馈不会代替实例结束报告。游标、旧票据和旧实例引用不能转交给新的挂载。

## 可选分段计时

默认关闭。在宿主线程调用 `ai.SetTimingEnabled(true)`，从下次 AI 准备批次起记录。完成收集后用 `ai.TryGetTimings(out var timings)` 读取最近一份结果。尚无样本时返回 false。`ai.SetTimingEnabled(false)` 清除样本，关闭期间不创建计时器或读取时间戳。各字段按 `ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency` 转为毫秒。

| 字段 | 时间范围 |
|---|---|
| `MaintenanceTicks` | 读取载体、恢复工作区、接纳输入、绑定及维护资格，已扣除每个个体的评分与名额分配 |
| `AllocationTicks` | 所有个体批首评分、就绪选择及预留的合计 |
| `ConsiderationTicks`、`ValuationTicks`、`UtilityTicks`、`DecisionTicks` | 各阶段准备工作、实际计算和回传。决策阶段包含组间裁决与意图维护 |
| `CollectionTicks` | 从临时工作区整理记录，写回各个 Carrier 的真实缓冲 |

若在计算回调内同步 Job，宿主可另计 `Complete()` 的等待时间。它已包含在对应阶段中，汇总时避免重复计入。宿主另测 `EndFrame` 和下一次 `TryBeginFrame`，前者包含上述 AI 分段以及其他系统与投影，后者包含开帧发布。用 `timings.Batch` 对照实际发布的 `snapshot.Batch`。收集之后其他系统仍可能失败，计时结果本身不能证明开帧成功。

计时会引入读时钟和记录样本的成本。比较负载时应固定 Unity 版本、硬件、预热和重复次数，分别记录个体数、候选数、实际变化输入比例与预算。区分主线程托管分配、进程占用和原生内存，避免把等待时间重复相加。Quick Start 只用于验证接入。项目规模与目标设备的性能需另行测量。
