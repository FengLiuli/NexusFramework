# NexusFramework.Inventory

**0.1.0-pre.1** · [Git 安装依赖](https://github.com/FengLiuli/NexusFramework/blob/inventory-v0.1.0-pre.1/Release/upm/inventory.json) · [Atlas 用法知识](Documentation~/index.md)

本地包依赖 Core、Config，Config 引入 Luban。库存逻辑通过 IItemDefinitionProvider 查定义，项目可用 ConfigItemDefinitionProvider 或自己的提供者。库存可在不接入 ECS 和 GAS 的工程中运行。

在架构 RegisterComponents 中先调用 RegisterCoreDefaults，再注册 `RegisterService<IInventoryService>(new InventoryService(definitions))`。用 CreateContainer 创建背包，Add 放入完整的物品定义键。读取前检查每次操作返回的 Succeeded 和 Error。使用 TryGetItem 与 TryGetLocation 获取现有物品位置和数量。

立即消耗走 Use。需要等战斗确认时先 ReserveUse，保存返回的预留凭据。收到最终结果后只调用一次 ResolveUse，失败传 false。不能在已用 Use 提交后再把战斗失败视作自动退款。装备规则与物品特性按宿主提供的定义解析。

保存容器时通过 IItemSnapshotSerializer 生成快照。恢复前准备好对应规则和物品定义。存档保留定义键和物品记录，载体运行时编号在新宿主重建。参考 Assets/InventoryDemo 和 Assets/Tests/Inventory/Production。

<!-- BEGIN TRANSITIONAL APIS（由扫描器生成，勿手改） -->

## Transitional APIs

| API | Replacement | Removal | Migration |
|---|---|---|---|

<!-- END TRANSITIONAL APIS -->
