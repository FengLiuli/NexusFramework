using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace NexusFramework.Presentation.Tests
{
    public sealed class PresentationTests
    {
        private GameObject _view;
        private Animator _animator;
        private AnimationClip _swing;
        private AudioClip _strike;
        private ParticleSystem _sparks;

        [SetUp]
        public void SetUp()
        {
            _view = new GameObject("Miner");
            _animator = _view.AddComponent<Animator>();
            _swing = new AnimationClip { name = "Swing" };
            _swing.SetCurve("", typeof(Transform), "localRotation.x", AnimationCurve.Linear(0, 0, 1, .25f));
            _strike = AudioClip.Create("Strike", 2205, 1, 22050, false);
            _sparks = new GameObject("Sparks").AddComponent<ParticleSystem>();
            var embers = new GameObject("Embers").AddComponent<ParticleSystem>();
            embers.transform.SetParent(_sparks.transform, false);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_view);
            Object.DestroyImmediate(_swing);
            Object.DestroyImmediate(_strike);
            Object.DestroyImmediate(_sparks.gameObject);
        }

        [Test]
        public void DedicatedVoiceDoesNotStopOrOverwriteAnotherUser()
        {
            var external = _view.AddComponent<AudioSource>();
            external.clip = _strike;
            external.volume = .25f;
            var a = new SoundHandler(_view);
            var b = new SoundHandler(_view);
            a.Present(new SoundCue(_strike, .8f));
            b.Present(new SoundCue(_strike, .6f));
            Assert.AreEqual(3, _view.GetComponents<AudioSource>().Length);
            a.Clear();
            a.Clear();
            var remaining = _view.GetComponents<AudioSource>();
            Assert.AreEqual(2, remaining.Length);
            Assert.AreSame(_strike, remaining[1].clip);
            Assert.AreEqual(.6f, remaining[1].volume, .001f);
            b.Clear();
            Assert.AreSame(external, _view.GetComponent<AudioSource>());
            Assert.AreSame(_strike, external.clip);
            Assert.AreEqual(.25f, external.volume, .001f);
        }

        [Test]
        public void MountedParticlesFollowAndWaitForTheLastChild()
        {
            var particles = new ParticleHandler(_view.transform);
            particles.Present(new ParticleCue(_sparks, Vector3.up));
            var instance = _view.transform.GetChild(0).GetComponent<ParticleSystem>();
            var child = instance.transform.GetChild(0).GetComponent<ParticleSystem>();
            _view.transform.position = new Vector3(3, 4, 5);
            Assert.AreEqual(new Vector3(3, 5, 5), instance.transform.position);
            instance.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            child.Play();
            child.Emit(1);
            Assert.IsTrue(child.IsAlive());
            particles.CollectFinished();
            Assert.IsTrue(instance != null);
            child.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            particles.CollectFinished();
            Assert.IsTrue(instance == null);
            Assert.AreEqual(0, _view.transform.childCount);
            particles.Clear();
            Assert.IsTrue(_sparks != null);
        }

        private sealed class CustomSwing : ICueHandler<AnimationCue>
        {
            public int Starts;
            public int Clears;
            public bool Fail;
            public void Present(AnimationCue cue)
            {
                if (!cue.Clip) return;
                Starts++;
                if (Fail) throw new InvalidOperationException("injected animation error");
            }
            public void Clear() => Clears++;
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void PresentationCannotChangeTheMiningTick(int mode)
        {
            var view = _view.AddComponent<PresentationView>();
            var custom = new CustomSwing { Fail = mode == 3 };
            if (mode > 0) view.BindDefaults(_animator);
            if (mode > 1) view.Animation.Bind(custom);
            var energy = 40;
            var ore = 0;
            var hits = 0;
            for (int tick = 0; tick < 5; tick++)
            {
                if (tick == 2)
                {
                    energy -= 7;
                    ore += 3;
                    hits++;
                    if (mode == 3)
                        LogAssert.Expect(LogType.Error, new Regex("Error handling cue .*injected animation error"));
                    view.Animation.Present(new AnimationCue(_swing));
                    view.Sound.Present(new SoundCue(_strike));
                    view.Particles.Present(new ParticleCue(_sparks));
                    Assert.AreEqual(mode > 0 ? 1 : 0, _view.GetComponents<AudioSource>().Length);
                    Assert.AreEqual(mode > 0 ? 1 : 0, _view.transform.childCount);
                }
                Assert.AreEqual(tick < 2 ? 40 : 33, energy);
                Assert.AreEqual(tick < 2 ? 0 : 3, ore);
            }
            view.StopAll();
            view.StopAll();
            Assert.AreEqual(1, hits);
            Assert.AreEqual(mode > 1 ? 1 : 0, custom.Starts);
            Assert.AreEqual(0, _view.GetComponents<AudioSource>().Length);
            Assert.AreEqual(0, _view.transform.childCount);
            view.Dispose();
            Assert.AreEqual(mode > 1 ? 1 : 0, custom.Clears);
        }

        [Test]
        public void DisposingTheViewStopsTheGraphAndOwnedObjects()
        {
            var view = _view.AddComponent<PresentationView>();
            view.BindDefaults(_animator);
            var animation = new AnimationHandler(_animator);
            view.Animation.Bind(animation);
            view.Animation.Present(new AnimationCue(_swing));
            Assert.IsTrue(animation.IsPlaying);
            view.Sound.Present(new SoundCue(_strike));
            view.Particles.Present(new ParticleCue(_sparks));
            view.Dispose();
            view.Dispose();
            Assert.IsFalse(animation.IsPlaying);
            Assert.AreEqual(0, _view.GetComponents<AudioSource>().Length);
            Assert.AreEqual(0, _view.transform.childCount);
        }
    }
}
