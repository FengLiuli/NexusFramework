# D017 架构生命周期与延迟关闭

最后编辑版本：未发布

状态：Core 首切已实现并通过 EditMode 验收，见 [I016](../implementations/I016-core-deferred-shutdown.md) 与 [T019](../tests/T019-core-deferred-shutdown.md)。ECS 接入已实现并通过 EditMode 验收，见 [I020](../implementations/I020-ecs-deferred-shutdown.md) 与 [T021](../tests/T021-ecs-deferred-shutdown.md)。Config 整包注册已接入受控执行边界，见 [I021](../implementations/I021-config-deferred-shutdown.md)、[T022](../tests/T022-config-deferred-shutdown.md) 与 [T023 联验](../tests/T023-is004-gas-config-integration.md)。旧接口退役仍为拟议。来源：[B004](../brainstorms/B004-architecture-deferred-shutdown.md)。

## 内容清单

| 内容 | 状态 |
|---|---|
| [关闭契约](#关闭契约) | 拟定 |
| [入口与边界](#入口与边界) | 拟定 |
| [清理顺序](#清理顺序) | 拟定 |
| [迁移与验收](#迁移与验收) | [独立宿主部分验证](#独立宿主与外部协调接口)；旧接口保留 |

## 范围

`Architecture` 统一管理关闭受理、最外层退出和清理时点；拥有业务操作的组件仍决定哪些工作属于同一次执行或通知。延续 [D015 的装配与生命周期](D015-core-service-composition.md#装配与生命周期)，保留 [D016 的 ECS 帧发布与故障语义](D016-ecs-carrier-snapshot.md#关闭与故障)。本稿只调整关闭协调，不改 Carrier 批次原子性、ECS 帧可见性、配置包提交策略或线程模型，不引入全局驱动、后台清理或等待下一帧。

## 关闭契约

| 阶段 | 行为 |
|---|---|
| 受理 | `RequestShutdown()` 在无执行、通知或允许延期的过渡阻挡时同步完成；否则返回待完成请求。请求一经受理，关闭意图立即生效，即使 `State` 尚未变为 `Shutting`。关闭意图独立于暂停状态。初始化中、初始化失败或正在完成关闭时不接纳新的关闭请求。 |
| 排空 | 拒绝新提交、新帧及新的业务命令；已经开始的操作按各自契约完成或取消，在途通知访问其已发布读视图。后续回执、事件和扩展通知不因为关闭意图而跳过。不能仅凭当前执行深度放行回调发起的新写入。 |
| 收尾 | `Architecture` 复用现有执行／通知深度与过渡状态。在最外层保护退出且生命周期过渡结束时，合并处理同一轮待关闭请求。正常返回和异常退出都经过同一收尾判断；业务异常不被清理失败覆盖，清理失败通过请求结果报告。执行和通知嵌套期间不提前销毁资源。 |
| 完成 | 当前轮只清理一次。清理成功后完成请求并运行对应的成功动作；成功动作异常只影响该请求。工厂按实例身份移除注册后才归还架构 ID；清理失败不移除注册、不回收 ID。 |

- `Shutdown()`／`Dispose()` 仍是同步入口，不能在受保护的执行或通知中调用；需要延期的调用方使用 `RequestShutdown()`。工厂同步销毁在保护或过渡期间继续拒绝，`Reset()` 不跨过这些边界。
- **执行**期间拒绝 `Pause()`／`Resume()`；**纯通知**期间保留暂停／恢复能力。若通知引发暂停或恢复，关闭须等通知和过渡都退出，包括异常退出。`BeforePause`／`BeforeResume` 由架构过渡路径直接派发；其中的关闭请求可排队，以过渡标记为屏障，在过渡收尾时处理。初始化和关闭自身的通知不因此获得开启新一轮关闭的能力。
- **读权限按入口定义。** 保留 ECS 已发布快照和关闭通知所需的定向只读访问；首切不把任意 `IQuery<TResult>` 视为已认证的只读入口。`SendQuery` 在被接受时受到执行保护，关闭意图生效后拒绝新查询；如在途通知确需通过 `SendQuery` 读取，先用真实调用验证，再单独定义只读入口，不给回调普遍放行。

## 入口与边界

| 入口 | 保护边界与职责 |
|---|---|
| Core `SendCommand`、`SendQuery` | 架构从关联命令／查询对象开始，到用户逻辑返回或抛出结束，统一保护。首切先记录现有初始化和暂停状态的调用用法，不顺带收紧与关闭无关的状态约束。 |
| Core `SendEvent` | 独立业务通知至少覆盖整次派发，而非逐个监听者；已纳入上层操作的通知不能成为提前清理点。首切不把延迟关闭和普通事件的订阅快照策略绑在一起；ECS 现有逐事件快照及异常隔离必须保留。生命周期内部通知与已开始批次的剩余通知不是关闭后新发起的业务事件。 |
| Core `BaseCarrierService.Submit` | 从冻结可能由调用方实现的输入开始，覆盖整批同步执行和 `ResumeReleases()` 收尾。用批次内部步骤完成已受理项，不以全局深度绕过入口检查。首切同时盘点直调的 Carrier／Tag 写入：凡是回调返回后还会访问组件或归还 ID 的路径，都不能只靠事件保护。 |
| ECS `TryBeginFrame` | 保留运行时作为宿主的帧入口，不要求宿主再包一层。以候选快照换版、整批回执、载体事件及扩展发布为一个通知边界；发布结束后重新检查关闭和暂停，决定是否开帧。关闭后已发布快照仍可读，不开放 World 访问。 |
| ECS `Submit`、`EndFrame`、独立属性求值 | 保留输入复制、封口／执行／投影和属性回调的执行边界。故障结算可嵌套通知，但外层若仍处于执行，不能因此放宽暂停／恢复限制。 |
| Config `TableModel.RegisterDataPack` | 覆盖包声明读取、数据源／解码器调用、逐表结算和重入标记复位；不是每张表各设一个保护边界。关闭后拒绝新登记，不为接入生命周期改变已受理包的结果策略。 |

Core 内优先用 `Architecture` 现有能力实现，无需新增对业务公开的计数或 `IDisposable` 成对调用。NF.ECS／NF.Config 的跨程序集接入优先复用实际的业务入口或受控桥接：组件提交一段完整的同步工作，由架构持有进入、退出和收尾，不把作用域交给调用方。先用首切证明边界，再决定桥接落点和签名。组件初始化／反初始化身份检查交给装配路径，不与关闭请求接口绑定；Core 不反向依赖扩展程序集。

## 清理顺序

- **正常关闭**：关闭意图生效 → `ArchitectureBeforeShutdownEvent` → `Shutting` → 组件正常关闭准备 → `OnShutdown()` → 按现行顺序反初始化 → 解绑组件、清理事件、撤销域授权和清空容器 → 进入 `Shutdown` 并向清理时仍有效的订阅派发 `ArchitectureAfterShutdownEvent` → 关闭结果 → 工厂移除实例并归还 ID。ECS 在关闭准备中停止帧并结算未发布回执；在反初始化时释放 World。某一步失败仍尝试剩余清理，失败实例保持终态，不承诺重试或归还 ID。
- **初始化失败**：执行已登记的启动撤销动作，再逆序反初始化成功启动的组件，最后解绑并撤销域授权。不得执行正常关闭准备或补发关闭回执；组件初始化中尚未移交的局部资源仍由分配者自行回收。ECS 已创建的 World 仍须释放。
- 组件正常关闭准备由组件生命周期承接，而不是简单搬进 `OnDeinit()`：它必须处在 `BeforeShutdown` 与架构 `OnShutdown` 之间，且先于任何组件反初始化。

## 迁移与验收

1. **Core 首切：先用真实批次验证现有机制。** 用 `BaseCarrierService.Submit` 内的载体事件触发关闭，验证事件返回后批次仍能收尾；同时验证命令／查询／事件嵌套和异常退出。先不删除旧接口，不把新通用 API 当作前置条件。
2. **接入扩展与组件清理。** 沿 ECS 帧发布和 Config 数据包注册入口接入；保留 ECS 故障隔离、关闭准备与启动回滚差异。迁移工厂，使其使用同一生命周期状态，不依赖 ECS 或 Config 标记。
3. **最后退役旧接口。** 迁移 `IArchitectureLifecycleCoordinator` 的全部生产调用方后，明确只实现 `IArchitecture` 的外部宿主如何兼容或迁移，尤其不能让此前可协调的 ECS 宿主静默失效。不把旧方法原样搬入 `IArchitecture`；若移除对外有破坏性，按包兼容策略安排移除并登记迁移说明。每切片先记实现，再运行并记录验收；本稿不作为通过证据。

| 场景 | 通过标准 |
|---|---|
| Core 批次监听者请求关闭 | 回调内请求尚未完成；下一项既有操作和批次回收先于关闭；回调另发的新提交拒绝；关闭只执行一次。 |
| 命令／查询／通知嵌套与异常 | 内层退出不清理；外层异常路径仍排空；业务异常与清理失败分别可观察；监听者异常不截断 ECS 剩余派发。 |
| 暂停与恢复 | 执行中拒绝同步暂停／恢复；纯通知中允许；暂停或恢复通知中请求关闭，在过渡退出后立即完成，不等下一帧。覆盖过渡钩子异常退出。 |
| ECS 已发布与未发布工作 | 复用 [帧回执用例](../../Assets/Tests/ECSCarrier/ECSFrameTests.cs)：首个回执请求关闭后，新提交被拒绝；后续回执仍能读当前快照，载体事件、扩展批次仍派发；只取消未发布工作，不再开下一帧。 |
| 正常关闭、启动回滚与工厂 | 复用 [ECS 存储用例](../../Assets/Tests/ECSCarrier/ECSCarrierStorageTests.cs) 和 [Core 工厂用例](../../Assets/Tests/Core/ArchitectureFactoryTests.cs)：准备钩子顺序不变；回滚不跑正常准备；清理故障不跳过其余组件且工厂不释放 ID；成功时只释放一次。 |
| Config 数据包回调关闭 | 注册期间关闭排队；不在数据源或解码回调内清空模型；在途包按原策略结算，外层退出后清理；回调重入和关闭后的登记均被拒绝。 |

## 独立宿主与外部协调接口

### 非 Architecture 的 ECS 装配（2026-12-13，主树已验）

旧协调接口仍有工厂、Config 和 ECS 消费者，保留全部成员。`Architecture` 的派生类即使重实现协调接口，也由 Core 负责域绑定；这条路径不能证明只实现接口的宿主能创建载体。外部程序集不能调用 `IdDomainReservations` 的内部构造、`BindConsumers` 和 `Revoke`。过去只检查协调器并创建 World，会让 `ECSCarrierService.RegisterType` 使用未绑定的 ID 服务，Tag 也无法发号。

[运行时装配](../../Assets/NexusFramework.ECS/ECSRuntimeService.cs)只在非 `Architecture` 宿主上使用 ECS 已有的 Core 友元权限，为同一宿主的配对 Carrier、Tag 声明绑定域。仍要求默认 `IDService`，不替换已有授权，不把授权对象交给外部。World 构造或绑定失败时撤销局部授权；正常关闭及已启动组件回滚在 Runtime 反初始化时撤销。这个组合只收集这两个消费者；另有保留域的宿主应使用 `Architecture` 统一装配，不能假定仅有 `IArchitecture` 就能枚举全部组件。

外部宿主按 `IIDModel → IDModel`、`IMMCUtility → MMCUtility`、`IIDService → IDService`、`ECSRuntimeService → runtime`、`ICarrierService → new ECSCarrierService(runtime)`、`ITagService → new ECSTagService(runtime)` 注册。开始初始化前先关联全部所有者，逐个标记当前组件并调用 `ICanInit.Init`，逆序清理成功启动者。正常关闭先执行登记的准备动作，启动失败则跳过；排空关闭请求前先摘下待办，避免准备阶段的嵌套通知再次关闭。

[ExternalEcsHostTests](../../Assets/Tests/ECSExternalHost/ExternalEcsHostTests.cs) 独立 asmdef `ExternalHost.Tests`，不是 Core 或 ECS 友元。补齐 `Unity.Collections` 引用后，[T025 主树联验](../tests/T025-p004-binding-cue-bridge.md) 下列三例 3/3 通过，另有 `LegacyOverrideStillReceivesAcceptedFrameEvents` 通过；独立包复验须另复制 `Assets/Tests/ECSExternalHost` 整目录，保留 asmdef，不并入 `NexusFramework.ECS.Tests`。夹具只实现验证所需的协调流程，不是通用宿主实现。

| 用例 | 应观察到的结果 |
|---|---|
| `ExternalCoordinatorDrainsPublicationBeforeShutdown` | 注册类型成功，外部直写保留域被拒；创建回执请求关闭，新提交拒绝，后续回执读到 Tag，保护事件先于准备和清理，未发布项取消，不开新帧，成功动作一次。 |
| `ExternalHostWithoutCoordinatorFailsBeforeStartingWorld` | 配对组合缺协调器，初始化明确失败，不进入 World 创建。 |
| `ExternalStartupRollbackSkipsPreparationAndRevokesDomains` | 启动后注入故障，只反初始化，不运行正常准备；旧 ID 服务不可写，Runtime 不能开帧。 |

本次只做离线编译，不计入下列历史 XML，不据此退役协调接口。

### 历史独立工程记录

2026-12-12，`f52c54c` 加工作区，Windows Unity `2022.3.62f2c1`。保留 `IArchitectureLifecycleCoordinator`：工厂仍以它检查保护状态并请求关闭，ECS 和 Config 仍对显式重实现及非默认宿主按接口派发。新宿主优先继承 `Architecture`，不要为了迁移而空实现旧接口。只实现 `IArchitecture` 的 Config 宿主可正常读表，但需自行避开整包处理中清理；ECS 不接受无协调能力的宿主。自建 ECS 协调器还须实现按组件判断初始化和反初始化、正常关闭准备、过渡状态、嵌套执行与通知保护以及保护事件派发，不能照抄只覆盖 Config 的测试替身。

**缺口和修复。** 将 `git archive core-v2.1.2 Assets/NexusFramework` 的历史 Core 与当前 ECS 作为两个本地包安装，`ECSRuntimeService.cs` 报 CS1061（缺少 `RunExtensionExecution`、`RegisterComponentShutdownPreparation` 等）。工作区不再复用该标签版本：Core 暂标 `2.1.3-pre.1`，ECS、GAS 的 Core 依赖同步；不表示已发布或 UPM 会拒绝宿主强制覆盖版本。Config 首轮缺正式导出夹具，47/48，唯一失败还硬编码了 `Assets/ConfigDemo`；测试改用资源逻辑路径，仍须提供两份正式 JSON，不跳过缺文件。

**复验。** 每行单独建空目录，仅复制 `ProjectSettings/ProjectVersion.txt`，创建 `Assets` 与 `Packages/manifest.json`，`dependencies` 从 `com.unity.test-framework: 1.1.33` 开始。包目录复制到临时工程 `Local`，按包名在 manifest 显式添加 `file:../Local/<目录名>`。不带入原工程 Library、锁文件或其他测试。执行 `Unity.exe -projectPath <临时工程绝对路径> -batchmode -disableManagedDebugger -runTests -testPlatform EditMode -testResults <独立XML> -logFile <独立日志>`；分别检查 XML 和退出码。

| 宿主 | 输入 | EditMode XML |
|---|---|---|
| Core-only 本地 UPM | `NexusFramework` 包，复制 `Assets/Tests/Core`；以 ConfigDataPacks 的测试 asmdef 为模板，名改 `NexusFramework.Tests`，引用仅 `NexusFramework` 和两个 Unity TestRunner | `CoreFinal.xml` 309/309，进程 0 |
| Core 非友元消费 | 同上改名 `Clean.Consumer`，不复制 `IDServiceTests.cs`、`CarrierTypeDomainTests.cs` 和依赖其夹具的 `ArchitectureFactoryTests.cs` | `PublicFinal.xml` 235/235，是子集，不累加 |
| Core + ECS 本地 UPM | 两包 `NexusFramework`、`NexusFramework.ECS`，复制 `Assets/Tests/ECSCarrier` 含原 asmdef；Test Framework 实际解析 1.4.6 | `ECSVerify.xml` 56/56，含 `LegacyOverrideStillReceivesAcceptedFrameEvents` |
| Core + Config 源码 | 两个源码目录及 `Tests/ConfigDataPacks` 原样放入 Assets；Luban 用锁定提交 `061314200e` 的缓存包副本作为本地依赖，另将 `Assets/ConfigDemo/Resources/DataPacks/{core,com.nexus.resources}/tbconfigdemoprobe.json` 复制到 `Assets/Resources/DataPacks` 下相同包目录 | `ConfigFinal.xml` 48/48，进程 0；含默认、自定义、非 Architecture 无协调器及外部协调器整包关闭 |

非友元和 ECS 首次完整 XML 已写出，但 Unity 退出阶段超过 360 秒，单独复跑 `PublicRetry.xml`、`ECSRetry.xml` 用例数与结果相同；不按进程正常退出签收。ECS 仅实测派生宿主重实现接口，不等同于独立实现 `IArchitecture` 的 ECS 宿主。[后续独立宿主复验](../tests/gas-config-onboarding-official.md) 中，原非友元和 ECS 宿主加 `-nographics` 仍在 XML 写出后退出超时。GAS 本地包配合 Config 和适配层源码已通过生成及常规测试；未测远程注册表、独立 Config UPM、旧二进制或 Player。
