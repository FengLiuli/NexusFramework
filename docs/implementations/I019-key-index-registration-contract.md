# I019 Core 重复注册契约核对

最后编辑版本：未发布

对应 [IS001](../issues/IS001-core.md#重复注册的来源判定) 与 [R011](../requirements/R011-identity-system.md#重复注册契约)。

仓库内 `KeyIndex.TryRegister` 的直接调用只见于 Core 测试；运行时 `IDService.TryBind` 经 `IDModel` 的域状态处理，不依赖此入口。Config 在 `TableModel` 里分别处理包 ID、同包表声明和同一输入的行键重复。命名空间授权不等同于跟踪每次映射登记的来源。

历史 RID14 的来源辨别和告警不再是低层映射的要求。`KeyIndex.TryRegister` 继续对相同映射幂等成功，键或 ID 冲突拒绝且不覆盖。需要辨别来源的加载器应在仍持有来源信息时执行其规则。不改变代码、API 或日志行为。验收见 [T020](../tests/T020-core-is001.md)。
