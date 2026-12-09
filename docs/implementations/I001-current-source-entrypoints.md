# I001 当前实现与源码入口

## 内容清单

最后编辑版本：未发布

本页维护导航，不是发布验收记录。`43649f9` 是原核对基准；P002 影响的现行入口转到 [I003](I003-core-service-composition-fix.md#nf-组件代码索引)。Core / GAS 2.1.0 的历史实现见 [I002](I002-core-service-composition.md)。

| 内容 | 状态 | 依据 |
|---|---|---|
| Core 源码入口 | 已完成 | `43649f9`：架构、载体、索引、Identity 与 Tag 已定位。 |
| GAS 源码入口 | 已完成 | `43649f9`：World、桥接与运行管线已定位。 |
| 生成与发布入口 | 已完成 | `43649f9`：生成器、工具链与编辑器校验器已定位。 |

## 范围

- NF.Core → 架构与消息 → Architecture、ArchitectureFactory
- NF.Core → Carrier、Trait 与索引 → BaseCarrierService、DataTrait、CarrierIndex、CarrierGroupIndex
- NF.Core → Identity 与 Tag → IDService、IdRegistry、KeyIndex、BaseTagService
- NF.GAS → 架构与 ECS 调度 → GASArchitecture、WorldService
- NF.GAS → Carrier、Tag 与桥接 → GASEntityMapModel、EcsTagService
- NF.GAS → Ability 与 Timeline → AbilityService、ALTimelinePlayer
- NF.GAS → Effect、Attribute 与 MMC → EffectService、AttributeService
- NF.GAS → Cue 与事件 → CueService、SEventForwarder
- NF.GAS → 配置与代码生成 → ConfigModel、IConfigLoader、LubanConfigLoaderGenerator
- 项目工具链 → Luban → Luban CLI、Luban.Agent
- NF.Core → UPM 发布 → PackageValidator、TransitionalApiScanner
- NF.GAS → UPM 发布 → PackageValidator、TransitionalApiScanner

## 实际改动与遗留

现行源码包含 Core Identity、Carrier 索引及独立 Tag 服务，以及 GAS 的架构级桥接和配置生成链路。发布范围对照 [Core 变更日志](../../Assets/NexusFramework/CHANGELOG.md)和 [GAS 变更日志](../../Assets/NexusFramework.GAS/CHANGELOG.md)。与旧设计/用法不符之处（例如 Carrier 句柄、默认 JSON 加载器和表路径）由对应现行设计或指南解释；未验证项由[测试文档](../tests/T005-project-verification.md)维护。

## NF 组件代码索引

### Core

#### Core Architecture

- [I003 装配源码入口](I003-core-service-composition-fix.md#架构与装配) · `Architecture`：现行装配与域授权；[Framework.cs](../../Assets/NexusFramework/Framework.cs) · `IArchitecture`：组件权限和消息契约。
- [ArchitectureFactory.cs](../../Assets/NexusFramework/ArchitectureFactory.cs) · `ArchitectureFactory.CreateArchitecture` / `DestroyArchitecture`：工厂管理的实例归属。

#### Core Carrier

- [I003 Carrier 源码入口](I003-core-service-composition-fix.md#carriertrait-与批次)：载体分域、Trait 挂载和存档；[IDataTrait.cs](../../Assets/NexusFramework/API/IDataTrait.cs) · `IIdRefTrait`：持久引用捕获与回填。
- Core `2.1.1` 的恢复保护已移植至当前 `BaseCarrierService`：恢复期间延期回收，只向原载体写入；先摘除待回收队列，再按实例域释放，防止 ID 服务同步重入导致重复释放。
- [CarrierIndex.cs](../../Assets/NexusFramework/DataCarrier/CarrierIndex.cs) · `CarrierIndex<TValue>`：一对一反查；[CarrierGroupIndex.cs](../../Assets/NexusFramework/DataCarrier/CarrierGroupIndex.cs) · `CarrierGroupIndex<TKey>`：分组反查。

#### Core Identity and Tags

- [IdRegistry.cs](../../Assets/NexusFramework/Identity/IdRegistry.cs) · `IdRegistry`：架构内身份域；[KeyIndex.cs](../../Assets/NexusFramework/Identity/KeyIndex.cs) · `KeyIndex`：键与运行时 ID 映射；[IdAllocator.cs](../../Assets/NexusFramework/Identity/IdAllocator.cs) · `IdAllocator`：句柄发放。
- [I003 ID 源码入口](I003-core-service-composition-fix.md#id)与 [Tag 源码入口](I003-core-service-composition-fix.md#tag-与-mmc)：现行域授权及托管标签。上列 `IdRegistry` 等为独立工具，不是默认架构服务。

### GAS

#### GAS Architecture

- [GASArchitecture.cs](../../Assets/NexusFramework.GAS/GASArchitecture.cs) · `GASArchitecture.CreateGASCarrier` / `DestroyGASCarrier`：创建和清理 ASC；[WorldService.cs](../../Assets/NexusFramework.GAS/Services/WorldService.cs) · `WorldService`：World 和系统组装配。

#### GAS Bridge and Tags

- [GASEntityMapModel.cs](../../Assets/NexusFramework.GAS/Models/GASEntityMapModel.cs) · `GASEntityMapModel`：Carrier、Entity 与 GameObject 映射；[EcsTagService.cs](../../Assets/NexusFramework.GAS/Services/EcsTagService.cs) · `EcsTagService`：GAS 标签与 Code 域。

#### GAS Ability and Timeline

- [AbilityService.cs](../../Assets/NexusFramework.GAS/Services/AbilityService.cs) · `AbilityService`：授权、激活与结束请求；[ALTimelinePlayer.cs](../../Assets/NexusFramework.GAS/ECS/Ability/TimelineAbility/ALTimelinePlayer.cs) · `ALTimelinePlayer`：Track/Clip 调度。

#### GAS Effects and Attributes

- [EffectService.cs](../../Assets/NexusFramework.GAS/Services/EffectService.cs) · `EffectService`：效果请求；[CStacking.cs](../../Assets/NexusFramework.GAS/ECS/Effect/Component/Static/CStacking.cs) · `CStacking`：堆叠策略数据。
- [AttributeService.cs](../../Assets/NexusFramework.GAS/Services/AttributeService.cs) · `AttributeService`：读写入口；[SUpdateAttributeCurrentValue.cs](../../Assets/NexusFramework.GAS/ECS/System/Attribute/SUpdateAttributeCurrentValue.cs) · `SUpdateAttributeCurrentValue`：当前值重算；[GasMmcHelper.cs](../../Assets/NexusFramework.GAS/ECS/System/GasMmcHelper.cs) · `GasMmcHelper`：计算修饰器强度。

#### GAS Cues and Events

- [CueService.cs](../../Assets/NexusFramework.GAS/Services/CueService.cs) · `CueService`：Cue 与 MMC 类型扫描；[CueHelper.cs](../../Assets/NexusFramework.GAS/ECS/Cue/CueHelper.cs) · `CueHelper`：Cue 创建与状态操作；[SEventForwarder.cs](../../Assets/NexusFramework.GAS/ECS/Bridge/SEventForwarder.cs) · `SEventForwarder`：ECS 事件转发；[EventBridgeService.cs](../../Assets/NexusFramework.GAS/Services/EventBridgeService.cs) · `EventBridgeService.Dispatch`：把内部事件送入架构事件总线。

### Config

- [ConfigModel.cs](../../Assets/NexusFramework.GAS/Models/ConfigModel.cs) · `ConfigModel`：注册与运行时读取；[IConfigLoader.cs](../../Assets/NexusFramework.GAS/Config/IConfigLoader.cs) · `IConfigLoader`：加载器契约；[JsonConfigLoader.cs](../../Assets/NexusFramework.GAS/Config/JsonConfigLoader.cs) · `JsonConfigLoader`：默认解析实现及占位。
- [LubanConfigLoaderGenerator.cs](../../Assets/NexusFramework.GAS/Editor/CodeGen/LubanConfigLoaderGenerator.cs) · `LubanConfigLoaderGenerator.Generate`：桥接生成；[XParamFiller.cs](../../Assets/NexusFramework.GAS/ECS/General/XParam/XParamFiller.cs) · `XParamFiller`：参数映射。
- [build-luban.bat](../../Tools/build-luban.bat) · `Luban` / `Luban.Agent`：外置构建入口；[工具说明](../../Tools/README.md)记录二进制来源和重建方式，本仓库不维护其上游实现。

### Release

- [PackageValidator.cs](../../Assets/Editor/NexusFrameworkValidation/PackageValidator.cs) · `PackageValidator.ValidateAll`：包文本检查；[TransitionalApiScanner.cs](../../Assets/Editor/NexusFrameworkValidation/TransitionalApiScanner.cs) · `TransitionalApiScanner.RegenerateAll`：更新过渡 API 区块。
