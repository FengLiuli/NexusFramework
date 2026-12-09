# R011 Core Identity 与运行时标识

## 内容清单

最后编辑版本：2.0.0

| 内容 | 状态 | 依据 |
|---|---|---|
| 稳定键、运行时句柄与域隔离 | 已完成 | `43649f9`：Registry、KeyIndex、Allocator 和 CarrierManager 实现，及历史 EditMode 分项证据。 |
| Carrier 与 Tag 持久化边界 | 已完成 | `43649f9`：旧数字存档拒绝、Trait 稳定引用恢复和 Tag 域隔离；不保证 IL2CPP。 |
| 来源判重和完整性能验收 | 正在进行 | 来源语义待裁决；历史索引扇出测量有波动，未复测所有场景。 |

## 范围

- NF.Core → Identity 与 Tag
- NF.Core → Carrier、Trait 与索引
- NF.GAS → Carrier、Tag 与桥接

## 标识边界

外部稳定身份使用字符串键；架构内关联可以使用运行时 `int` 句柄，`0` 无效。Registry 和域归所属架构；同值的句柄不跨架构、进程或会话比较。ID 回收可复用，不带代际；调用方负责停止使用旧引用。新扩展不能以运行时 ID 代替业务键。现行 GAS 表内的整型配置 Code 不被当成跨包业务身份；GAS Tag 使用独立域。

## 验收条件

### AC-R011-01 分配与隔离

验证键和 ID 两向查询、同域冲突不覆盖、释放后复用及无效释放保护；不同架构的域不共享实例。Carrier 类型键与实例 ID 不是同一层，旧 `8+16+40` 位域无效。

### AC-R011-02 持久化与 Tag

载体存档不得用运行时实例 ID 作为身份。目标架构预先登记相同稳定键后，Trait 引用可恢复为新 ID；域或键缺失时须可诊断。仅含旧 ID 的存档拒绝，不靠数字猜测迁移。Core 层级 Tag 与 GAS Tag 挂载范围分离。实现细节见 [D010](../designs/D010-core-runtime.md)，历史分项与性能见 [T005](../tests/T005-project-verification.md#core-checks)。

## 重复注册待裁决

[历史 R011 的 RID14](https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/requirements/R011-identity-system.md#b-keyindex)要求按来源识别重复并告警。现行同键同 ID 幂等，不接收来源；拒绝不同映射冲突并不等于满足该要求。是否保留来源判重作为契约，见 [IS001](../issues/IS001-core.md#重复注册的来源判定)。历史设计见[旧 D005](https://github.com/FengLiuli/NexusFramework/blob/core-v2.0.0/docs/design/D005-carrier-index-registry.md)，现行源码入口见 [I001](../implementations/I001-current-source-entrypoints.md#core-carrier)。
