# 同一瓶药水的接入与迁移

四种组合复用 `Resources/DataPacks` 和 `Generated` 中的物品定义。稳定键是 `core:item.potion`，使用效果是 `core:effect.heal`。基础包允许每格 5 件，叠加 com.acme 后为 6。覆盖行与另一个键 `com.acme:item.potion` 分开。

## 选择入口

| 需求 | 使用的框架包 | 参考代码 |
|---|---|---|
| 合并后只读图鉴 | Core、Config | [BookTests](../../Tools/Potion/BookTests.cs) |
| 独立库存 | 上一行加 Inventory | 同一文件中启用 NF_INVENTORY 的分支 |
| 预留物品并等待治疗 | 库存加 ECS、GAS | [InventoryDemoHost](InventoryDemoHost.cs) 与 [InventoryDemoTests](../Tests/Inventory/Production/InventoryDemoTests.cs) |
| 翻译、配方覆盖与音效 | 完整示例安装 All | [PotionTests](../Tests/Potion/PotionTests.cs) |

Config 还用到 Luban。只读与库存宿主只取生成文件和 Resources，不要把依赖战斗的整个 InventoryDemo 程序集复制到最小工程。生成的登记类为 internal，调用代码需在同一程序集。独立库存也可替换 IItemDefinitionProvider，原包依赖保持不变。

## 判断何时能显示消耗

1. 逐项检查登记、表和行。先完成依赖，再创建库存与角色。读视图由所属架构持有，关闭后重新获取。每个实例有自己的数量和运行时编号。
2. 独立消耗使用 `Use`。调用成功即提交。需要等治疗时改用 `RequestUse`，同一件物品只允许一个在途预留。排队期间数量与生命保持原样。
3. 调用 `EndFrame`，在下一次 `TryBeginFrame` 成功后检查回执。示例只接受对应角色的一条成功操作。失败、取消和无效角色释放预留。确认通知带 `Confirmed`，旧监听不得再次施加治疗。
4. `InventoryDemoBattle.AttributeCue` 接收已发布属性。视图按角色、属性和增量过滤，再将音效交给 `PresentationView.Sound`。不绑定、替换或抛异常时，玩法结果相同。关闭时释放绑定和视图拥有的音源。

示例使用同一配方键和独立的恢复量表。新会话默认从 40 到 45，叠加 mod.balance 后为 48。撤下覆盖并重建后恢复为 45。已有会话保留原配方。语言包只提供名称和图标路径。路径解析不会加载图片，实际资源需由消费方取得并释放。示例替换的是物品定义提供者，装备效果仍从原表读取。

## 复验

在仓库根目录执行 `python -I Tools/verify-potion.py book --unity "<Unity.exe 路径>"`，再分别改为 `inventory`、`battle` 和 `all`。每组建立独立项目，保留输入摘要、清单、包锁、日志、XML 和实际退出状态。完整项目还会运行失败预留及两个角色、两份物品互不影响的检查。
