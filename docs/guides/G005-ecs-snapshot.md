# G005 ECS 接入：批次写入与快照读取

本指南面向 ECS `0.2.0-pre.2` 候选；已发布预览基线为 `ecs-v0.2.0-pre.1`。不要混用不同版本的战斗装配示例。

## 内容清单

最后编辑版本：0.2.0-pre.2（候选）

| 内容 | 状态 | 确认版本与依据 |
|---|---|---|
| [无 GAS 宿主、首次写入与清理](#first-frame) | 已完成 | 未发布工作区：[T007 切片 C](../tests/T007-ecs-carrier-foundation.md#切片-c-验收)通过独立 Core + ECS 宿主验证，包含跨提交创建、旧快照读取、回执及关闭。 |
| [实例、Trait、数值、规则与 Tag 读写](#instance-api) | 已完成 | 未发布工作区：[T007 切片 C](../tests/T007-ecs-carrier-foundation.md#切片-c-验收)与[关键回归复测](../tests/T007-ecs-carrier-foundation.md#ecs-与-gas-关键回归复测)覆盖公开查询、跨实体规则、来源 Tag 及销毁。 |
| [帧、冲突、原子项和关闭](#frame-contract) | 已完成 | 未发布工作区：[T007 切片 C](../tests/T007-ecs-carrier-foundation.md#切片-c-验收)覆盖代次绑定、暂停、延迟关闭及原子写入故障。 |
| [预览适用范围和 GAS 边界](#limits-and-gas) | 已完成 | 未发布工作区：[I004 实现与遗留](../implementations/I004-ecs-carrier-foundation.md#边界与遗留)、[T007 生产 GAS 修复复测](../tests/T007-ecs-carrier-foundation.md#两处生产缺陷修复复测)。 |

[T008](../tests/T008-developer-guides.md)额外编译了本页的首帧示例，并在 Unity Editor 用非场景驱动执行同一帧序列。表中的独立宿主与故障用例以原执行记录为准。

## 适用版本与前置条件

本文对应 ECS `0.2.0-pre.2` 候选与 Core `2.2.0`。候选本地使用及已发布标签安装见 [G001](G001-install-and-release.md#install)。已有独立宿主证据使用 Windows、Unity `2022.3.62f2c1`。纯托管架构的同步用法见 [Core 指南](G002-core-quickstart.md)。

按 [G001 本地开发包](G001-install-and-release.md#本地开发包)只安装 `com.nexusframework.core` 和 `com.nexusframework.ecs`；不用安装 GAS 或配置表生成器。Entities 等依赖由 [ECS 包清单](../../Assets/NexusFramework.ECS/package.json)声明。若业务脚本属于自定义 `.asmdef`，显式引用程序集 `NexusFramework` 和 `NexusFramework.ECS`；下例不使用 `Unity.Entities` API。ECS 的 World 由宿主架构管理，不会替换 Unity 默认 World，也不需要你手动挂载系统或释放实体。

<a id="first-frame"></a>

## 无 GAS 宿主：装配、首写、读取与清理

把下面代码保存为 `SnapshotQuickStart.cs`，挂到启用的 GameObject 上，进入 Play Mode。示例在 `Start` 中手动依次执行三个逻辑帧边界，便于直接观察；**ECS 帧不等于 Unity 渲染帧**。真实工程在一个宿主循环（例如 `Update`）中统一开帧和封口，不让每个对象分别推进同一架构。

```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using NexusFramework;
using NexusFramework.DataCarrier;
using NexusFramework.ECS;
using NexusFramework.Identity;
using UnityEngine;

public sealed class SnapshotExampleArchitecture : Architecture
{
    public override string ArchitectureType => "Example.Snapshot";

    protected override void RegisterComponents()
    {
        // 不用默认实时装配。下面的 Carrier 与 Tag 服务必须共享此运行时和同一个 World。
        var runtime = new ECSRuntimeService();
        // 先登记共享的 ID 组件与数值计算工具，再以各自的契约登记 ECS 组件。
        RegisterModel<IIDModel>(new IDModel());
        RegisterService<IIDService>(new IDService());
        RegisterUtility<IMMCUtility>(new MMCUtility());
        RegisterService(runtime);
        RegisterService<ICarrierService>(new ECSCarrierService(runtime));
        RegisterService<ITagService>(new ECSTagService(runtime));
    }
}

// 能量 DTO 只承载已发布数据；它不是能够反向写入 World 的句柄。
[Serializable]
public sealed class EnergyTrait : DataTrait
{
    public double Energy;
}

public sealed class SnapshotQuickStart : MonoBehaviour
{
    private const string TypeKey = "example:robot";
    private const string EnergyKey = "energy";
    private const string RobotTag = "example.robot.ready";

    private void Start()
    {
        // 本例手动推进几帧并在 Start 结束时释放会话；长期游戏应由宿主持有并驱动。
        using var host = new SnapshotExampleArchitecture();
        host.Initialize();
        var runtime = host.GetService<ECSRuntimeService>();
        var carriers = host.GetService<ICarrierService>();
        var tags = host.GetService<ITagService>();
        var ecs = (ECSCarrierService)carriers;

        // 登记元数据不必等帧发布，但必须在创建请求之前完成。
        var typeId = carriers.RegisterType(TypeKey);
        Require(typeId > 0, "Carrier type registration failed.");
        // 登记数值槽初值 10，并指定读取快照时如何把槽值投影成 EnergyTrait。
        Require(ecs.RegisterAttributeSet<EnergyTrait>(
            new Dictionary<string, double> { [EnergyKey] = 10d },
            values => new EnergyTrait { Energy = values[EnergyKey] }),
            "Attribute set registration failed.");
        // 先验证后端及批次能力，避免把只支持实时写入的后端用于来源标签示例。
        Require(carriers.ReadMode == CarrierReadMode.Snapshot &&
            carriers is ICarrierBatchCapabilities capabilities &&
            capabilities.Supports(CarrierOperationKind.AddSourcedTag), "Snapshot capability is missing.");

        // 销毁事件到达时再查快照，预期目标已不再可见；不能把提交时的返回当作销毁通知。
        var destroyed = false;
        var subscription = host.RegisterEvent<CarrierDestroyedEvent>(evt =>
            destroyed = !carriers.IsCarrierValid(evt.Carrier));
        try
        {
            // 帧 1：两个提交共享一个尚未变成 ID 的引用。
            Require(runtime.TryBeginFrame(), "Could not open frame 1.");
            var pending = new CarrierPendingReference();
            // 用 Guid 标识这次标签授予来源；同名标签可由多个来源独立持有。
            var source = Guid.NewGuid();
            var create = SubmitQueued(carriers, CarrierOperation.CreateCarrier(TypeKey, pending));
            var setup = SubmitQueued(carriers,
                CarrierOperation.AddTrait(pending, typeof(EnergyTrait)),
                CarrierOperation.ModifyValue(pending, typeof(EnergyTrait), EnergyKey, Add(2d)),
                CarrierOperation.AddSourcedTag(pending, RobotTag, source));
            runtime.EndFrame();
            // 封口已执行请求，但没有换入公开视图：这时快照仍为空，两个回执也未完成。
            Require(carriers.TotalCarrierCount == 0 && !create.IsCompleted && !setup.IsCompleted,
                "Unpublished data became visible.");

            // 帧 2：先发布帧 1，再收集本帧的销毁请求。
            Require(runtime.TryBeginFrame(), "Could not open frame 2.");
            Require(create.IsCompleted && create.Results[0].Success && setup.IsCompleted &&
                setup.Results.All(item => item.Success), "The create or setup operation failed.");
            // 发布后才从创建回执拿数字句柄；前一帧的临时引用不能当作查询参数。
            var robot = create.Results[0].CarrierId;
            Require(carriers.GetCarrierTypeId(robot) == typeId &&
                carriers.GetCarriersByType(typeId).Contains(robot) && tags.HasTag(robot, "example.robot"),
                "The published type or tag is missing.");
            Require(carriers.TryGetValue(robot, typeof(EnergyTrait), EnergyKey, out var energy) && energy == 12d,
                "The published energy is incorrect.");
            // 返回的是投影副本。把副本改成 -1 是为了验证公开数值仍保持 12。
            var dto = carriers.GetTrait<EnergyTrait>(robot);
            Require(dto != null && dto.Energy == 12d, "The trait DTO is incorrect.");
            dto.Energy = -1d;
            Require(carriers.GetTrait<EnergyTrait>(robot).Energy == 12d, "The trait DTO was not detached.");

            // 发出销毁后不立即更新 UI；封口依旧能查到机器人，等第三次开帧才消失。
            var destroy = SubmitQueued(carriers, CarrierOperation.DestroyCarrier(robot));
            runtime.EndFrame();
            Require(carriers.IsCarrierValid(robot) && !destroy.IsCompleted && !destroyed,
                "Destruction became visible before publication.");

            // 帧 3：回执与销毁通知都能观察到已清理的视图。
            Require(runtime.TryBeginFrame(), "Could not open frame 3.");
            Require(destroy.IsCompleted && destroy.Results[0].Success && destroyed &&
                !tags.FindCarriersWithTag("example.robot").Any(), "The destruction was not published.");
            runtime.EndFrame();
            Debug.Log("ECS snapshot example passed: energy 12, then carrier removed.");
        }
        finally
        {
            // 不论断言是否通过，都先清理示例监听；using 随后释放架构。
            subscription.UnRegister();
        }
    }

    private static CarrierModifier[] Add(double delta) =>
        new[] { new CarrierModifier(CarrierModifierOperation.BaseAdd, delta) };

    // 这个帮助方法只确认入队；调用者仍需等待发布并逐项核对回执。
    private static CarrierBatchReceipt SubmitQueued(ICarrierService carriers, params CarrierOperation[] operations)
    {
        var batch = carriers.Submit(operations);
        Require(batch.State == CarrierBatchState.Queued && batch.Receipt != null, "Batch was not accepted.");
        return batch.Receipt;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
```

预期控制台出现 `ECS snapshot example passed: energy 12, then carrier removed.`；任何失败会抛出标明阶段的异常。`using` 在退出时关闭手工创建的架构；长期宿主将架构保留为字段，正常停止后 `Dispose()`，例如在 `OnDestroy` 中。若使用工厂，给派生类提供公开的 `(byte instanceId)` 构造器并调用 `base(instanceId)`；由同一工厂管理初始化和销毁，不混用两套所有权。

装配时不要调用 `RegisterCoreDefaults()` 再替换部分服务：默认装配会占用 `ICarrierService` / `ITagService`，而 ECS 必须让这两个契约指向**同一** `ECSRuntimeService` 的配对实例。Runtime 按自身类型注册，Carrier 和 Tag 按接口注册，用 Core `IDService` 和 `IDModel`。生命周期由 `Architecture` 调用；不要主动调用服务的初始化、反初始化或 `ITagService.OnCarrierDestroyed`。

<a id="instance-api"></a>

## 实例、类型、Trait 与数值

类型键如 `example:robot`，与 Tag `example.robot.ready`、规则键 `example:copy-energy` 分开。类型 ID、Tag 槽位和 Carrier ID 都只用于所属架构，不能互换或当持久化业务身份。Carrier ID 销毁并发布后可能复用；不要缓存旧 ID 当作永久对象引用，也不要通过旧的 `carrier.instance` 域查询对象。

| 要做什么 | 写入或登记 | 查询与注意事项 |
|---|---|---|
| 登记类型 | 初始化后调用 `RegisterType(typeKey)`；有效 ID 大于 `0`，重复有效登记返回已有 ID。新业务使用 `namespace:path`，即使兼容路径接受无命名空间的旧类型键。 | `IsTypeRegistered`、`GetTypeId`、`GetTypeName` 查注册元数据；不必等实例快照发布。 |
| 创建或销毁实例 | `Submit` 中使用 `CarrierOperation.CreateCarrier(typeKey[, pending])`、`DestroyCarrier(target)`；创建不自动登记类型。 | `IsCarrierValid`、`GetCarrierTypeId`、`GetCarriersByType`、`GetCarrierCount`、`GetAllCarriers`、`TotalCarrierCount` 读取已发布实例。 |
| 定义数值 Trait | `ECSCarrierService.RegisterAttributeSet<T>(initialValues, createDto)`。字典不能为空；键非空且区分大小写，初值必须是有限 `double`，同类型不能重复登记。 | 创建 DTO 的工厂收到已投影的只读数值映射。返回类型须正好为 `T`，`T` 有无参构造并能通过 `ToJson` / `FromJson` 往返。 |
| 挂载或摘除数值 Trait | `CarrierOperation.AddTrait(target, typeof(T))`、`RemoveTrait(target, typeof(T))`；公开挂载只接受有 DTO 工厂的已登记属性集，使用登记初值，`descriptor` 必须是 `null`（包括空字符串在内的非 `null` 值均不支持）。 | `HasTrait<T>`、`GetTrait<T>`、`GetAllTraits`、`GetTraitTypes`、`TotalTraitCount`；反查用 `FindCarriersWithTrait<T>`，或 `FindCarriersWithTraits` 匹配全部给定类型；无条件返回空集合。重复挂载不会覆盖旧值。 |
| 读写一个数值字段 | `Submit` 中用 `CarrierOperation.ModifyValue(target, typeof(T), key, modifiers)`；修改项为 `CarrierModifier` 列表。 | `TryGetValue` 读取已发布值；同名键可存在于不同 Trait 类型。`ICarrierService.ModifyValue` 的 `true` 只表示受理，需要最终结果就用 `Submit`。 |

`GetTrait<T>` / `GetAllTraits` 返回从发布数据还原的 DTO，改动它们不会写回；优先用 `TryGetValue` 读取单个槽。类型、Trait 和 Tag 的反查结果以调用时的已发布快照为准；先前取出的枚举不会随下一次发布刷新，里面的数字也不延长对象生命周期。未知实例的类型 ID 为 `0`，Trait 为 `null` 或空集合，存在性或取值检查返回 `false`。不要依赖枚举顺序。

默认 [MMC](../../Assets/NexusFramework/Utility/MMCUtility.cs) 按 `BaseOverride` → `BaseAdd` / `BaseSubtract` → `Multiply` / `Divide` → `FinalAdd` / `FinalSubtract` → `FinalOverride` 求值；同阶段保持列表顺序，覆盖取该阶段最后一项。除零、非有限数、未知运算或非有限中间结果会拒绝该数值项，不能靠最后一条覆盖掩盖错误。

### 规则：把同次执行的前态值作为输入

在初始化后，用 `ECSCarrierService.RegisterAttributeRule` 登记有命名空间的规则键。提交 `EvaluateRule` 时，明确列出有序的 `CarrierField` 输入（可以来自不同实例，也可以用同帧 pending 引用）；规则只通过 `context.TryRead(index, out value)` 访问这些输入，参数是一个有限 `double`。例如，沿用上例的 `EnergyTrait` 和 `Add`，假定 `sourceRobot` 与 `targetRobot` 已发布且当前各有 10 点能量，在打开的一帧提交：

```csharp
// 规则只声明怎样求出修饰量，读取和写入仍由快照后端在同一批次执行。
const string ruleKey = "example:copy-energy";
Require(ecs.RegisterAttributeRule(ruleKey,
    (ECSCarrierService.AttributeRuleContext context, double factor,
        out IReadOnlyList<CarrierModifier> modifiers) =>
    {
        // 第 0 项对应提交时声明的第一个输入，读的是普通数值修改前的值。
        var found = context.TryRead(0, out var value);
        // 读到来源才输出修饰；读取失败时拒绝规则，不直接修改任何对象。
        modifiers = found ? Add(value * factor) : null;
        return found;
    }), "Rule registration failed.");

// 一个槽用载体句柄、Trait 类型和字段键共同定位；输入与输出可以属于不同载体。
var input = new CarrierField(sourceRobot, typeof(EnergyTrait), EnergyKey);
var output = new CarrierField(targetRobot, typeof(EnergyTrait), EnergyKey);
var receipt = SubmitQueued(carriers,
    // 同帧给来源加 5，但规则还是基于旧值 10 乘 2；发布后应分别读到 15 和 30。
    CarrierOperation.ModifyValue(sourceRobot, typeof(EnergyTrait), EnergyKey, Add(5d)),
    CarrierOperation.EvaluateRule(output, ruleKey, 2d, new[] { input }));
```

封口后仍是 `(10, 10)`；下一次开帧发布后，来源为 `15`，目标为 `30`，因为规则读的是普通数值阶段前的 `10` 而不是 `15`。直接修改与规则输出在同槽内合并后一次求值；规则拒绝、普通规则异常或无效修改可使该槽的合并项一起失败，其他槽并不回滚。规则与 DTO 工厂应保持无副作用：不重入提交、改登记、推进帧或同步切换生命周期；不要把规则上下文当成可访问 World 的句柄。

### Tag：按来源撤销，按有效标签反查

| 用途 | 调用与行为 |
|---|---|
| 登记与转换 | `ITagService.InternTag(key)` 归一化并登记键及其祖先，返回有效槽位或 `0`；`TryGetTagId` 只查不创建，`GetTagKey` 反解，`MatchesOrIsAncestor(actualId, queryId)` 判断实际标签是否匹配查询标签。此处为通用 ECS 实现，不要求 GAS 配置表；批次添加时也会自动登记。 |
| 固定挂载 | `CarrierOperation.AddTag(target, key)` / `RemoveTag(target, key)`，只操作固定挂载。 |
| 按来源挂载 | `CarrierOperation.AddSourcedTag(target, key, source)` / `RemoveSourcedTag(target, key, source)`，只操作对应 `Guid` 的挂载。业务为每个独立来源生成并保存一个 Guid（全零也与固定挂载不同）；来源到期时显式提交移除，没有自动计时或按 Guid 批量清除。 |
| 正向查询 | `IsCarrierKnown`、`HasExactTag`、`HasTag`、`HasAllTags`、`HasAnyTag`、`HasNoneTags`、`GetTags`、`GetTagCount`。层级用 `.` 分隔，裁剪各段两端空白、区分大小写，空段非法。父键匹配子键，反向不成立；`GetTags` 和计数只含直接有效键，不额外含祖先。 |
| 反查 | `FindCarriersWithTag("example.robot")` 按层级查；或 `FindCarriersWithTags(new TagQuery(all: new[] { "example.robot" }, any: new[] { "example.robot.ready", "example.robot.working" }, none: new[] { "example.robot.blocked" }))`。所有 `All` 必须匹配，非空 `Any` 至少一个匹配，`None` 不得匹配。纯 `None` 从全部已发布实例排除命中者；空条件返回空集合。 |

例如，同一机器人同时有一个固定 `example.robot.ready` 和两个不同 Guid 的同名挂载，`GetTagCount` 只计一个。先撤固定、再撤来源 A，不会移除有效标签；最后撤来源 B 才不再命中 `example.robot`。对同一挂载重复添加或移除不存在的挂载不会成功，检查逐项回执。标签事件 `CarrierTagAddedEvent` / `CarrierTagRemovedEvent` 按两版快照的**有效键净差**触发，而不是为每次挂载变化触发；销毁清理全部 Tag，只发布 `CarrierDestroyedEvent`，不会逐个补发 Tag 移除通知。

<a id="frame-contract"></a>

## 帧契约、回执与失败处理

在构造 World 的同一线程（Unity 宿主通常是主线程）装配并推进；不要在 Job、后台任务或另一个线程提交、推进或查询。以 `TryBeginFrame()` 的返回值决定是否可以执行本帧主体并调用 `EndFrame`。

| 时点 | 发生什么 |
|---|---|
| 初始化后、第一次成功开帧前 | 实例视图为空；尚未受理批次。先完成元数据登记，再调用 `TryBeginFrame()`。 |
| 已开帧 | `Submit` 收集当前执行帧的操作，仍读上次已发布快照。 |
| `EndFrame()` / `EndFrame(elapsedSeconds)` | 封口并执行，生成候选视图，但读者和回执尚不可见。无参为 `0f`；指定值必须是非负有限秒数。没有成功打开的帧不能封口；一帧只封口一次。 |
| 封口后、下次开帧前 | 仍读旧快照；正常运行时此间新提交归入**下一**执行帧，而非刚封口的帧。 |
| 下一次 `TryBeginFrame()` | 先换入新视图，再完成已封口批次的回执、派发 Carrier/Tag 净事件；正常推进时在通知结束后才归还销毁 ID。回执与事件回调可重读已发布状态，正常运行时也可为下一执行帧提交。回调里不要重入开帧或封口。 |

### 能力探测和回执

跨后端的代码先查 `ICarrierService.ReadMode`，再通过可选的 `ICarrierBatchCapabilities.Supports(kind)` 探测所需的每一种操作。当前 ECS 支持 `CarrierOperationKind` 的全部 11 种操作，从 `CreateCarrier` 到 `ModifyValuesAtomically`；能力存在不等于某次提交可受理或参数合法。同步 `CreateCarrier` / `DestroyCarrier` / `AddTrait` / `RemoveTrait` 不写 ECS，返回 `0` 或 `false`；同步 `ITagService.AddTag` / `RemoveTag` 类方法也不写，批量方法返回 `0`，应改用同一 Carrier 批次提交 Tag 操作。

- `Submit` 返回 `Queued` 才有此 ECS 后端的 `Receipt`；操作种类不支持、未开首帧、暂停、关闭意图已设置或执行故障等情形可整批 `Rejected`（无回执）。实时后端的 `Executed` 不等同 ECS 的 `Queued`。
- 批次结果对象的 `State` 不会由 `Queued` 改为 `Executed`。保留 `Receipt`，等 `IsCompleted` 后读 `Results` / `Error`；逐项结果顺序与提交顺序一致，`OperationCount` 也保持一致。`Architecture`、`ExecutionFrame`、`Sequence` 可作运行时追踪信息，不是业务 ID。收到 `Succeeded` 的创建项后取 `.CarrierId`；不要从失败项取句柄。
- 可在提交后调用 `receipt.TryRegisterCompletion(callback)`，也可由主线程在后续帧检查 `IsCompleted`。完成后再注册返回 `false`，不会补调，此时直接读结果。单个回执完成时，新视图已可读，但其他批次的回执不一定已完成；Carrier/Tag 净事件在本轮回执都完成后派发。不要用阻塞等待占住推进线程。

**把回执接到宿主，而不是接到短命的视图对象。** 例如根据 `IsCompleted` 轮询待处理的创建回执；处置时检查每一项 `Status`，只在成功发布后把业务键映射到新 ID。视图可能在执行帧和发布帧之间被关闭，关闭后跳过它的刷新，不要以为视图销毁会取消回执。若需要回执回调，回调里先确认宿主及订阅对象仍有效，再重读快照；即使业务已取消关注，原请求仍可能执行，业务应另外处理不再需要的对象。

### 逐项结果、冲突与原子写入

**`Submit` 接收的是批次，不是事务。** 同帧跨批次一起执行：先规划创建与销毁，创建根后先挂载、再摘除 Trait，然后处理普通数值及规则、原子数值项、Tag、实际销毁。不要靠调换列表顺序让属性先于摘除执行，或让修改绕过同帧销毁。

| 结果 | 常见原因与处理 |
|---|---|
| `Succeeded` | 操作成功；对 ECS 来说，在发布后读取成功终态才代表外部可见。创建返回实例句柄；原子项对应多个字段，不会返回单个实例句柄。 |
| `ValidationFailed` | 类型未登记、键或字段无效、规则拒绝、挂载不合法、pending 引用没有唯一对应创建或超出所属帧。修正输入，而不是原样重试。 |
| `Conflict` | 已发布对象被同帧销毁、重复销毁、提交时绑定的实体代次已不匹配，或被抵消的 pending 引用用作规则输入/原子写入目标。用最新快照及业务身份重新判断，不要盲目重试旧 ID。 |
| `Superseded` | 同帧 `DestroyCarrier(pending)` 抵消唯一有效的创建；该销毁成功，创建和直接附着操作被抵消，不产生可见 ID。 |
| `Cancelled` / `PublicationFailed` | 未发布工作在关闭时取消；发生执行或投影异常时，故障帧的未发布回执标 `PublicationFailed` 并携带 `Error`，尚未封口的工作取消。 |

需要让同帧多个提交指向新实例时共享一个 `new CarrierPendingReference()`，每次创建用新对象；它只在绑定的架构和执行帧有效，不用于查询，不能跨帧或跨架构再用。已有对象的数字 ID 在**提交时**按当时的已发布视图绑定实体代次；没看到该对象时不会偷偷绑定之后创建的实体。代次保护的是已受理的请求，不会替你识别在 ID 已复用后才提交的陈旧业务引用。

需要多个槽**在一个操作项内一起成功或一起拒绝**，用 `ModifyValuesAtomically`。例如将已发布的 `sourceRobot` 的能量转 3 点给 `targetRobot`，仍沿用上例 `input`、`output`、`Add`：

```csharp
// 把两个字段放进同一个原子操作项；任一字段校验失败时，两边都不改。
var transfer = SubmitQueued(carriers, CarrierOperation.ModifyValuesAtomically(new[]
{
    // 来源减 3，目标加 3；这个原子接口本身不校验余额是否足够。
    new CarrierValueWrite(input, Add(-3d)),
    new CarrierValueWrite(output, Add(3d))
}));
```

发布时检查 `transfer.Results[0].Status`。若任一字段缺失或任一修饰无效，该原子项不提交任何槽；有效项在普通数值阶段之后运行，多项原子操作依提交顺序执行。同一原子项内重复目标槽的修改会合并。这里只保证数值项的提交边界，不能把创建、Trait、规则或 Tag 包进该原子项，也不会根据“转移”自动限制余额非负，其他成功操作不随此项回滚。

### 暂停、关闭与故障

- 用 `Architecture.Pause()` / `Resume()` 管理暂停。暂停后保留已发布快照和未发布工作，暂停期间不推进、不受理实例批次。如果有已打开帧，恢复后先完成它，不要重复开帧。若在开帧的发布回调里请求暂停，本轮通知仍完成，但 `TryBeginFrame()` 可以返回 `false`；不要调用 `EndFrame`，恢复并重新开帧，不会重复派发旧通知。
- 普通收尾用 `Dispose()` / `Shutdown()`（工厂托管用 `ArchitectureFactory.DestroyArchitecture(id)`）。在受保护的回执、通知回调中要关闭时，改用 `host.RequestShutdown()`，或对工厂托管对象用 `ArchitectureFactory.RequestDestroyArchitecture(id)`；不要同步 `Dispose` 或重置工厂。关闭意图设置后不再接收新提交，进行中的发布通知可以完成，剩余未发布工作收到 `Cancelled`，之后释放私有 World。检查关闭请求的 `IsCompleted`、`Success` 和 `Error`，不要在回调里等待；工厂清理失败时不会归还实例 ID。
- 非预期执行或投影错误与单项校验拒绝不同。故障帧不替换已发布根，实例查询仍可读取最后的快照，后续开帧及提交停止。原子项遭遇写入异常时会尝试逆序恢复已尝试写入的槽，不保证整个帧回滚；恢复也失败时可在 `Receipt.Error` 中看到聚合异常。记录错误并结束宿主，用新的架构实例按业务自身数据重建，不要继续使用故障 World。

<a id="limits-and-gas"></a>

## 预览限制与 GAS 边界

- ECS 目前只将已登记、可投影的数值 Trait 作为通用公开 Trait。别将实时后端的任意 POCO/ScriptableObject Trait、序列化描述、存档恢复路径直接搬过来；`RestoreTags` 返回 `0`。ECS 没有外部可变 Carrier 索引，`RegisterIndex` 抛 `NotSupportedException`，查询或注销此类索引没有结果。按类型、Trait 或 Tag 使用已有反查。
- 按命名空间键登记的属性集与数值 Trait 共用存储。`ECSCarrierService.RegisterAttributeSet(setKey, initialValues)` 登记定义，`TryGetAttributeValue` 读取已发布字段；挂载和实时写入目前由框架内部扩展管理，普通 `CarrierOperation` 仍以 Trait 类型为目标。
- 无 GAS 宿主只装配本文的通用服务，不会获得技能、效果、战斗属性或逻辑定步。未发布工作区的 `GASArchitecture` **已经**装配同一个 ECS 后端与 `BattleRuntime`，战斗角色附加到 Carrier 根上，复用其帧与发布边界。做战斗时用 [GAS 指南](G003-gas-quickstart.md)的宿主和公开请求/查询，按其入口推进 `TryBeginFrame()` / `EndFrame(elapsedSeconds)`；不要重复装配 ECS 组件或由两个宿主推进同一 World，也不要用通用 `RegisterAttributeSet<T>` 代替 GAS 的战斗属性配置。
- 依据：[I004 实现与源码入口](../implementations/I004-ecs-carrier-foundation.md)、[T007 无 GAS 独立宿主](../tests/T007-ecs-carrier-foundation.md#切片-c-验收)、[T007 生产 GAS 修复复测](../tests/T007-ecs-carrier-foundation.md#两处生产缺陷修复复测)。有独立 Core + ECS 宿主、Unity EditMode 及生产 GAS 专项回归证据，但不能据此声称已通过正式发布包组合、负载预算、Player/IL2CPP、真实 Luban 表、迁移后的独立 GAS 宿主或 Demo Play Mode 验证。
