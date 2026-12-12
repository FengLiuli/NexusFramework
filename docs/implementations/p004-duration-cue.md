# P004 持续 Cue 的 World 与目标绑定

生产宿主的效果配置用无参构造生成 Cue，原本未向它提供当前 World 的 EntityManager 和表现对象解析器。`GameplayCueBase.Play` 随后会用默认 EntityManager 访问实体。效果配置与直接创建入口现在都绑定创建实体的 EntityManager；没有显式提供解析器时，从同 World 的战斗上下文取得。无上下文时不借用别的 World。

`ProductionGASRegressionTests` 在两个不同角色间施加持续效果，检查绑定的真实 GameObject 是否分别收到一次启动和一次停止，持续中不提前停止。
