using System;
using System.Collections.Generic;
using System.Threading;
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
            internal Action<World, ECSSystemFrame.Context> Run;
        }

        private readonly List<SystemEntry> mRegisteredSystems = new();
        private SystemEntry[] mSystemOrder;

        internal bool CanRegisterBufferTrait(ECSCarrierService service, Type element) =>
            Thread.CurrentThread.ManagedThreadId == mOwnerThread && mStage == FrameStage.Dormant &&
            mSystemOrder == null && CanMutate && ReferenceEquals(Carriers, service) &&
            element.Assembly != mExtension?.GetType().Assembly;

        internal bool CanAccessSystemBuffers => Thread.CurrentThread.ManagedThreadId == mOwnerThread &&
            mStage == FrameStage.Executing && CanMutate;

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
                    frame.Invoke(system, prepare);
                    if (ClosingRequested) return;
                    system.Update();
                    world.EntityManager.CompleteAllTrackedJobs();
                    if (!ClosingRequested) frame.Invoke(system, collect);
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
            var frame = new ECSSystemFrame.Context(Carriers, elapsedSeconds, dirty);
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
        // 数值和变更集仍按帧共享。每次回调独占一个缓冲访问窗口，离开后旧引用不能再次取得权限。
        internal sealed class Context
        {
            internal ECSCarrierService Carriers;
            internal HashSet<int> Dirty;
            internal readonly float ElapsedSeconds;
            internal ECSSystemFrame Current { get; private set; }

            internal Context(ECSCarrierService carriers, float elapsedSeconds, HashSet<int> dirty) =>
                (Carriers, ElapsedSeconds, Dirty) = (carriers, elapsedSeconds, dirty);

            internal void Invoke<T>(T system, Action<T, ECSSystemFrame> callback) where T : SystemBase
            {
                if (callback == null) return;
                Current = new ECSSystemFrame(this);
                try { callback(system, Current); }
                finally { Current = null; }
            }

            internal void Close()
            {
                Carriers = null;
                Dirty = null;
            }
        }

        private readonly Context context;
        private ECSSystemFrame(Context context) => this.context = context;
        private ECSCarrierService Carriers => context.Carriers;
        private ECSCarrierService BufferCarriers => context.Current == this ? Carriers : null;
        public float ElapsedSeconds => context.ElapsedSeconds;

        /// <summary>取得本次回调中已通过 AddTrait 挂载该缓冲的载体 ID 副本，顺序未指定。</summary>
        public int[] GetBufferCarrierIds<TElement>() where TElement : unmanaged, IBufferElementData =>
            BufferCarriers?.GetStoredBufferCarrierIds<TElement>() ?? Array.Empty<int>();

        /// <summary>读取当前模拟值的副本。挂载为空时读取成功，失效或未挂载时返回 false。</summary>
        public bool TryReadBuffer<TElement>(int carrierId, out TElement[] items) where TElement : unmanaged, IBufferElementData
        {
            items = Array.Empty<TElement>();
            return BufferCarriers?.TryReadStoredBuffer(carrierId, out items) == true;
        }

        /// <summary>复制并替换已挂载的缓冲，空数组清空内容并保留挂载。null 或无权访问时拒绝写入。</summary>
        public bool TryWriteBuffer<TElement>(int carrierId, TElement[] items) where TElement : unmanaged, IBufferElementData
        {
            if (BufferCarriers?.TryWriteStoredBuffer(carrierId, items) != true) return false;
            context.Dirty.Add(carrierId);
            return true;
        }

        private bool Bind<T>(int id, string key, out ECSCarrierService.BoundAttribute target)
            where T : class, IDataTrait
        {
            target = default;
            return Carriers != null && Carriers.Runtime.CanMutate &&
                   Carriers.TryBindStoredAttribute(id, typeof(T), key, out target);
        }

        public bool TryGetValue<T>(int id, string key, out double value) where T : class, IDataTrait
        {
            value = default;
            return Bind<T>(id, key, out var target) && Carriers.TryGetStoredValue(target, out value);
        }

        public bool SetBaseValue<T>(int id, string key, double value) where T : class, IDataTrait
        {
            if (!Bind<T>(id, key, out var target) || !Carriers.TrySetStoredValue(target, value, out var changed))
                return false;
            if (changed) context.Dirty.Add(id);
            return true;
        }

        /// <summary>同一来源再次登记时替换原修改，传 null 撤销。</summary>
        public bool SetContribution<T>(int id, string key, string source, CarrierModifier? modifier)
            where T : class, IDataTrait
        {
            if (!IdKey.TryParse(source, true, out var parsed) || parsed.Value != source ||
                !Bind<T>(id, key, out var target) ||
                !Carriers.SetStoredContribution(target, source, modifier, out var changed)) return false;
            if (changed) context.Dirty.Add(id);
            return true;
        }
    }
}
