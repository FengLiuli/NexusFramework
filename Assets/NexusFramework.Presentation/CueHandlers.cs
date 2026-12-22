using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace NexusFramework.Presentation
{
    public readonly struct SoundCue
    {
        public readonly AudioClip Clip;
        public readonly float Volume;
        public readonly bool Loop;
        public SoundCue(AudioClip clip, float volume = 1, bool loop = false) =>
            (Clip, Volume, Loop) = (clip, Mathf.Clamp01(volume), loop);
    }

    public sealed class SoundHandler : ICueHandler<SoundCue>
    {
        private readonly GameObject _view;
        private AudioSource _source;
        public SoundHandler(GameObject view) => _view = view;

        public void Present(SoundCue cue)
        {
            if (cue.Clip == null || _view == null) { Clear(); return; }
            // 每个处理器只控制自己创建的音源。视图原有的音源仍由原使用者控制。
            if (_source == null) _source = _view.AddComponent<AudioSource>();
            else _source.Stop();
            _source.playOnAwake = false;
            _source.clip = cue.Clip;
            _source.loop = cue.Loop;
            _source.volume = cue.Volume;
            _source.Play();
        }

        public void Clear()
        {
            var source = _source;
            _source = null;
            if (source == null) return;
            source.Stop();
            source.clip = null;
            PresentationView.Release(source);
        }
    }

    public readonly struct ParticleCue
    {
        public readonly ParticleSystem Prefab;
        public readonly Vector3 LocalPosition;
        public ParticleCue(ParticleSystem prefab, Vector3 localPosition = default) =>
            (Prefab, LocalPosition) = (prefab, localPosition);
    }

    public sealed class ParticleHandler : ICueHandler<ParticleCue>
    {
        private readonly Transform _mount;
        private ParticleSystem _instance;
        public ParticleHandler(Transform mount) => _mount = mount;

        public void Present(ParticleCue cue)
        {
            Clear();
            if (!cue.Prefab || !_mount) return;
            _instance = Object.Instantiate(cue.Prefab, _mount, false);
            _instance.transform.localPosition = cue.LocalPosition;
            _instance.gameObject.SetActive(true);
            foreach (var system in _instance.GetComponentsInChildren<ParticleSystem>(true))
            {
                // 避免父粒子先销毁整个对象。所有子粒子耗尽后才回收根。
                var main = system.main;
                main.stopAction = ParticleSystemStopAction.None;
            }
            _instance.Play(true);
        }

        public void CollectFinished()
        {
            if (_instance != null && !_instance.IsAlive(true)) Clear();
        }

        public void Clear()
        {
            var instance = _instance;
            _instance = null;
            if (instance == null) return;
            instance.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            PresentationView.Release(instance.gameObject);
        }
    }

    public readonly struct AnimationCue
    {
        public readonly AnimationClip Clip;
        public AnimationCue(AnimationClip clip) => Clip = clip;
    }

    public sealed class AnimationHandler : ICueHandler<AnimationCue>
    {
        private readonly Animator _animator;
        private PlayableGraph _graph;
        public AnimationHandler(Animator animator) => _animator = animator;
        public bool IsPlaying => _graph.IsValid() && _graph.IsPlaying();

        public void Present(AnimationCue cue)
        {
            Clear();
            if (cue.Clip == null || _animator == null) return;
            _graph = PlayableGraph.Create("NexusFramework.Presentation");
            try
            {
                var output = AnimationPlayableOutput.Create(_graph, "Clip", _animator);
                output.SetSourcePlayable(AnimationClipPlayable.Create(_graph, cue.Clip));
                _graph.Play();
            }
            catch
            {
                Clear();
                throw;
            }
        }

        public void Clear()
        {
            if (_graph.IsValid()) _graph.Destroy();
            _graph = default;
        }
    }
}
