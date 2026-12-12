# P004 / GAS 普通 Cue 播放条件

`CueHelper.TryPlayCueOnAsc` 的条件原先只读取目标 ASC 的 `BFixedTag`，生产载体的标签由 `BattleTags` 管理。现在仅在 Cue 有条件时查询所属 World 的生产上下文，并复用现有 all/any/none 判定，支持父级查询。没有生产上下文的旧宿主仍按 `BFixedTag` 精确匹配。

保留两种播放条件原来的通过极性、Cue 逻辑与启动时点；不添加效果被免疫时触发的专用 Cue。生产与旧宿主对照放在 `BattleRuntimeTests`。
