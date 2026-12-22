using System;
using System.Collections.Generic;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using Unity.Entities;

namespace NexusFramework.ECS
{
    public sealed partial class ECSRuntimeService
    {
        private sealed class SystemEntry
        {
            internal Type Type;
            internal Type[] After;
            internal Action<World, ECSSystemFrame> Run;
        }

        private readonly List<SystemEntry> mRegisteredSystems = new();
        private SystemEntry[] mSystemOrder;

        /// <summary>
        /// 在第一次开帧前登记当前 World 的项目系统。业务批次和内置扩展执行后每帧调用一次。
        /// prepare 读取权威输入，collect 在已跟踪作业完成后回写。依赖项按系统类型指定。
        /// </summary>
        public void RegisterSystem<T>(Action<T, ECSSystemFrame> prepare = null,
            Action<T, ECSSystemFrame> collect = null, params Type[] after) where T : SystemBase
        {
            CheckOwnerThread();
            if (mSystemOrder != null || mStage != FrameStage.Dormant || mStopping)
                throw new InvalidOperationException("The ECS system schedule is frozen.");
            if (after == null || Array.IndexOf(after, null) >= 0 || typeof(T).IsAbstract)
                throw new ArgumentException("Expected concrete systems and non-null dependencies.");
            if (mRegisteredSystems.Exists(x => x.Type == typeof(T)))
                throw new InvalidOperationException($"System {typeof(T).FullName} was registered twice.");

            mRegisteredSystems.Add(new SystemEntry
            {
                Type = typeof(T),
                After = (Type[])after.Clone(),
                Run = (world, frame) =>
                {
                    var system = world.GetOrCreateSystemManaged<T>();
                    prepare?.Invoke(system, frame);
                    if (ClosingRequested) return;
                    system.Update();
                    world.EntityManager.CompleteAllTrackedJobs();
                    if (!ClosingRequested) collect?.Invoke(system, frame);
                }
            });
        }

        private void FreezeSystems()
        {
            if (mSystemOrder != null) return;
            var ordered = new List<SystemEntry>();
            var visiting = new HashSet<Type>();
            var visited = new HashSet<Type>();
            foreach (var system in mRegisteredSystems) Visit(system);
            mSystemOrder = ordered.ToArray();

            void Visit(SystemEntry entry)
            {
                if (visited.Contains(entry.Type)) return;
                if (!visiting.Add(entry.Type))
                    throw new InvalidOperationException($"Cyclic ECS system dependency at {entry.Type.FullName}.");
                foreach (var type in entry.After)
                {
                    var dependency = mRegisteredSystems.Find(candidate => candidate.Type == type);
                    if (dependency == null)
                        throw new InvalidOperationException($"System {entry.Type.FullName} requires {type.FullName}.");
                    Visit(dependency);
                }
                visiting.Remove(entry.Type);
                visited.Add(entry.Type);
                ordered.Add(entry);
            }
        }

        private void RunSystems(float elapsedSeconds, HashSet<int> dirty)
        {
            if (mSystemOrder.Length == 0) return;
            var frame = new ECSSystemFrame(Carriers, elapsedSeconds, dirty);
            try
            {
                foreach (var entry in mSystemOrder)
                {
                    if (ClosingRequested) break;
                    entry.Run(mWorld, frame);
                }
            }
            finally { frame.Close(); }
        }
    }

    /// <summary>仅在本帧的项目系统回调中有效。公开读视图仍要等下一次开帧才会更新。</summary>
    public sealed class ECSSystemFrame
    {
        private ECSCarrierService carriers;
        private HashSet<int> dirty;
        public float ElapsedSeconds { get; }

        internal ECSSystemFrame(ECSCarrierService carriers, float elapsedSeconds, HashSet<int> dirty) =>
            (this.carriers, ElapsedSeconds, this.dirty) = (carriers, elapsedSeconds, dirty);

        internal void Close()
        {
            carriers = null;
            dirty = null;
        }

        private bool Bind<T>(int id, string key, out ECSCarrierService.BoundAttribute target)
            where T : class, IDataTrait
        {
            target = default;
            return carriers != null && carriers.Runtime.CanMutate &&
                   carriers.TryBindStoredAttribute(id, typeof(T), key, out target);
        }

        public bool TryGetValue<T>(int id, string key, out double value) where T : class, IDataTrait
        {
            value = default;
            return Bind<T>(id, key, out var target) && carriers.TryGetStoredValue(target, out value);
        }

        public bool SetBaseValue<T>(int id, string key, double value) where T : class, IDataTrait
        {
            if (!Bind<T>(id, key, out var target) || !carriers.TrySetStoredValue(target, value, out var changed))
                return false;
            if (changed) dirty.Add(id);
            return true;
        }

        /// <summary>同一来源再次登记时替换原修改，传 null 撤销。</summary>
        public bool SetContribution<T>(int id, string key, string source, CarrierModifier? modifier)
            where T : class, IDataTrait
        {
            if (!IdKey.TryParse(source, true, out var parsed) || parsed.Value != source ||
                !Bind<T>(id, key, out var target) ||
                !carriers.SetStoredContribution(target, source, modifier, out var changed)) return false;
            if (changed) dirty.Add(id);
            return true;
        }
    }
}
