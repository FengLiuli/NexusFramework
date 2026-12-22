# NexusFramework Asset

**0.1.0-pre.1** · [Git 安装依赖](https://github.com/FengLiuli/NexusFramework/blob/asset-v0.1.0-pre.1/Release/upm/asset.json) · [Atlas 用法知识](Documentation~/index.md)

仅依赖同一工作树的 Core。在继承 Architecture 的宿主中选择加载器，业务调用者只持有类型化的借用凭据。

```csharp
protected override void RegisterComponents()
{
    RegisterCoreDefaults();
    RegisterService<IAssetService>(new AssetService(new ResourcesAssetLoader()));
}
```

```csharp
var icon = host.GetService<IAssetService>().Load<Texture2D>("Icons/Potion", ready =>
{
    if (ready.Error == null) ShowIcon(ready.Value);
    else ShowMissingIcon();
});
// 视图解绑时先清除自己的贴图引用，再释放本次借用。
icon.Dispose();
```

同一服务内，相同的键和请求类型共享一次加载。最后一个借用释放后才释放结果。请求可能在 Load 返回前同步完成，因此回调应使用传入的凭据。提前释放或宿主退出会取消该借用的回调。失败后可重新请求，迟到的结果只交还给其原加载器。

内置实现同步使用 Resources，路径省略扩展名。适用于由该服务独占管理的普通素材。不要用它卸载外部仍持有的素材或预制体。实例化和对象池需要单独管理。

Content 或项目可实现 IAssetLoader，在主线程调用一次完成回调，传入 LoadedAsset 和相应的释放函数。后端负责完成请求，服务负责调用释放函数。Addressables 和 YooAsset 仅在选用相应适配器时才需要。所有调用和回调都在 Unity 主线程进行。

用 `python Tools/verify-optional-upm.py asset --unity <Unity.exe>` 运行隔离图标和生命周期回归。

<!-- BEGIN TRANSITIONAL APIS（由扫描器生成，勿手改） -->

## Transitional APIs

| API | Replacement | Removal | Migration |
|---|---|---|---|

<!-- END TRANSITIONAL APIS -->
