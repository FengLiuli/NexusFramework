# I007 Luban Unity 运行时依赖钉定

## 内容清单

最后编辑版本：未发布

| 内容 | 状态 | 依据 |
|---|---|---|
| Luban Unity 依赖钉定 | 已完成 | 未发布工作区：用已有锁文件的提交钉定项目 manifest，不升级依赖。 |

## 范围

- 项目工具链 → Luban → `Luban.Runtime` UPM 依赖。

## 实际改动与遗留

按 [P001 M1](../plans/P001-data-pack-delivery.md#里程碑) 钉定 `com.code-philosophy.luban` 到 `061314200e2f03307c4d90b448e1de7b85431905`，保留原 Git 来源和解析提交。没有更换仓库内置 CLI，没有改动 GAS、ECS、Demo 的配置路径，没有新增 Config 运行时代码。

## NF 组件代码索引

- [Packages/manifest.json](../../Packages/manifest.json) · `dependencies["com.code-philosophy.luban"]`：Unity Package Manager 读取的 Git 依赖入口。
- [Packages/packages-lock.json](../../Packages/packages-lock.json) · `dependencies["com.code-philosophy.luban"]`：Unity Package Manager 生成的解析记录，实际版本以 `hash` 为准。
