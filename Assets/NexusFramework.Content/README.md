# NexusFramework.Content

**0.2.0-pre.1** · [Git 安装依赖](https://github.com/FengLiuli/NexusFramework/blob/content-v0.2.0-pre.1/Release/upm/content.json) · [Atlas 用法知识](Documentation~/index.md)

运行时核心由 NexusFramework.ContentPacks 和 SDK 组成。NexusFramework.Content.Integration 提供 LocalContentHost，把已排序的工作分别交给可信代码、配置、资源和文本。整包依赖 Core、Asset、Localization。项目可另加 Config，或实现自己的配置来源。

1. 用 BundleManifest、PackManifest 和 ContentPart 描述来源。通过 LocalPackRuntime.Start 传入可用清单和显式启用的包 ID。依赖必须同时启用，前置优先级不能高于依赖它的包。同级就绪包按 ID 排序。基础包和扩展都可只含一种部件或留空。
2. 给 LocalContentHost 传入 code、data、resource、text 工厂。仅在 IPackOperation.Apply 执行副作用。可信服务先按 ServicePolicy 选择实现，由项目自己的 Architecture 在 RegisterComponents 时装配。Config 采用每批独立表目录，检查每张表的最终状态，整批停止时释放。SDK 不加载外部代码。
3. 用 `new LocalContentHost.Assets<TextAsset>(service, step => step.Part.Key)` 创建资源挂载器。把 Prepare 传入 resource。Borrow 按包和部件键借用，停止后失效。同步启动要求资源已能立即取得。尚在加载的请求会失败并交回凭据，后台完成后资源服务负责回收。
4. text 工厂返回 `new LocalContentHost.TextTable(registry, step, columns)`。每张表由来源 ID 和部件键共同标识，表中按语言列保存目标包的完整文本键。给本批保留独立来源或独立目录，避免替换外部同名表。
5. 先 Stop 再按新选择启动。已完成和半完成步骤反序撤销。撤销失败后丢弃 Faulted 实例，检查报告中的来源与阶段。独立组合示例见 Assets/Tests/ContentIntegration/ContentOwnershipTests.cs。

<!-- BEGIN TRANSITIONAL APIS（由扫描器生成，勿手改） -->

## Transitional APIs

| API | Replacement | Removal | Migration |
|---|---|---|---|

<!-- END TRANSITIONAL APIS -->
