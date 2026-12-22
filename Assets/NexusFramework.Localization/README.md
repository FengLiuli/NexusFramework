# NexusFramework Localization

**0.1.0-pre.1** · [Git 安装依赖](https://github.com/FengLiuli/NexusFramework/blob/localization-v0.1.0-pre.1/Release/upm/localization.json) · [Atlas 用法知识](Documentation~/index.md)

独立包依赖 Core。现有调用者继续引用 `NexusFramework.Localization` 程序集。用本地包试装时，从同一工作树安装 Core 和 Localization。Content、Config、Luban 都不是独立文本查询的依赖。

```csharp
var catalog = new LocalizationCatalog("en");
catalog.ReplaceSource("core", new[] { "core" }, 0, "en",
    new Dictionary<string, string> { ["core:greeting"] = "Hello" });
catalog.ReplaceSource("com.zh", new[] { "core" }, 10, "zh",
    new Dictionary<string, string> { ["core:greeting"] = "你好" });
catalog.SetLanguage("zh");
ILocalizationReader text = catalog;
var greeting = text.Get("core:greeting");
catalog.RemoveSource("com.zh");
```

- 用 `TryResolve` 查看文本、实际语言、来源和表。空字符串和 null 不遮盖下层文本。配音和图标路径也只返回字符串，加载和释放由调用方的资源服务负责。
- 同一语言中，高优先级的非空值覆盖低优先级。同优先级最后一次成功装入的生效。重复加载相当于重新排到同级末尾。需要与重载顺序无关时，分配不同优先级。
- `ReplaceSource` 替换某来源的一种语言。`ReplaceTable` 替换某来源的一张表及该表的语言列。相同来源中的两张表不能占用同一键。校验失败保留上次有效内容。
- 使用 Config 表时，另引 `NexusFramework.LocalizationForConfig`。宽表适配器从表视图选取语言列，翻译覆盖、撤下和回退仍由目录处理。只提供文本字典的项目无需引入表生成工具。

运行 `python Tools/verify-optional-upm.py localization --unity <Unity.exe>` 检查独立宿主。改为 `wide` 在配套 Config 和锁定的 Luban 本地缓存上验证宽表。

<!-- BEGIN TRANSITIONAL APIS（由扫描器生成，勿手改） -->

## Transitional APIs

| API | Replacement | Removal | Migration |
|---|---|---|---|

<!-- END TRANSITIONAL APIS -->
