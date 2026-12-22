using UnityEngine;

namespace NexusFramework.Presentation
{
    /// <summary>每个视图有三个可独立替换的通道。传空素材停止该通道。</summary>
    [DisallowMultipleComponent]
    public sealed class PresentationView : MonoBehaviour, System.IDisposable
    {
        public CueBinding<SoundCue> Sound { get; } = new();
        public CueBinding<ParticleCue> Particles { get; } = new();
        public CueBinding<AnimationCue> Animation { get; } = new();

        private ParticleHandler _particles;

        public void BindDefaults(Animator animator)
        {
            Sound.Bind(new SoundHandler(gameObject));
            _particles = new ParticleHandler(transform);
            Particles.Bind(_particles);
            Animation.Bind(new AnimationHandler(animator));
        }

        public void StopAll()
        {
            Sound.Present(default);
            Particles.Present(default);
            Animation.Present(default);
        }

        private void LateUpdate() => _particles?.CollectFinished();
        private void OnDisable() => StopAll();

        private void OnDestroy() => Dispose();

        public void Dispose()
        {
            Animation.Dispose();
            Particles.Dispose();
            Sound.Dispose();
            _particles = null;
        }

        internal static void Release(Object owned)
        {
            if (owned == null) return;
            if (Application.isPlaying) Destroy(owned);
            else DestroyImmediate(owned);
        }
    }
}
