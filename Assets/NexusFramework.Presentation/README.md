# NexusFramework.Presentation

**0.1.0-pre.1** · [Git 安装依赖](https://github.com/FengLiuli/NexusFramework/blob/presentation-v0.1.0-pre.1/Release/upm/presentation.json) · [Atlas 用法知识](Documentation~/index.md)

用 Core 的 `CueBinding<T>` 把技能或采集的结果送到视图。安装 Core、Presentation 与清单列出的 Unity 动画、声音和粒子模块。程序集引用 `NexusFramework`、`NexusFramework.Presentation` 即可，独立使用无需 ECS、GAS 或 Content。

```csharp
using NexusFramework.Presentation;
using UnityEngine;

public sealed class MiningView : MonoBehaviour
{
    public Animator animator;
    public AudioClip strike;
    public AnimationClip swing;
    public ParticleSystem sparks;
    private PresentationView view;

    private void Awake()
    {
        view = gameObject.AddComponent<PresentationView>();
        view.BindDefaults(animator);
    }

    // 只在业务已确认命中时调用一次。
    public void OnHit()
    {
        view.Animation.Present(new AnimationCue(swing));
        view.Sound.Present(new SoundCue(strike, 0.8f));
        view.Particles.Present(new ParticleCue(sparks, Vector3.up));
    }
}
```

每个视图使用一个 PresentationView。已有组件用 GetComponent 获取。替换动画时调用 `view.Animation.Bind(myHandler)`，实现 Core 的 `ICueHandler<AnimationCue>`。处理器收到空素材要停止，Clear 要可重复调用。绑定释放或替换时清理旧处理器。命中时点、扣费和产出由业务确定，不能依赖处理器成功、动画回调或音频结束。

* 每个声音处理器独占一个新音源，下一次播放打断本通道。不同处理器可在同一对象播放。不会接管外部 AudioSource 或在同一个音源中隔离多个播放者。
* 粒子以局部位置挂在视图下。预制体与其所有子粒子停止后，LateUpdate 回收根对象。循环粒子需要显式停止。替换、停用视图或卸载时立即停止并清除全部粒子。播放中的 Unity 对象按 Destroy 的时点销毁。
* 动画以一份 PlayableGraph 绑定一个 Animator。重播、停止或卸载销毁旧图，素材和 Animator 归调用方。需要混合或状态机时替换该通道。

用 `view.Sound.Present(default)` 停止单项，`view.StopAll()` 停止三项。禁用视图会停止通道，销毁时解绑。手动 Dispose 后不再使用该视图。音频设备输出和画面需在实际目标设备验收。

<!-- BEGIN TRANSITIONAL APIS（由扫描器生成，勿手改） -->

## Transitional APIs

| API | Replacement | Removal | Migration |
|---|---|---|---|

<!-- END TRANSITIONAL APIS -->
