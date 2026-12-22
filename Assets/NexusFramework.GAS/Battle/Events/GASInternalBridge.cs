using System;
using System.Collections.Generic;
using Unity.Entities;

namespace NexusFramework.GAS.ECS
{
    public sealed class GASInternalBridge : IComponentData
    {
        private readonly List<Action> _pendingEvents = new();
        private readonly object _lock = new();

        public event Action OnBeforeDrain;
        public event Action<object> OnEventEnqueued;
        internal Action<object> CaptureEvent { get; set; }

        // GAS 过渡期通过已有 EntityManager 定位当前 World 的桥；没有转发系统时不投递事件。
        public static GASInternalBridge GetFor(EntityManager entityManager)
        {
            var forwarder = entityManager.WorldUnmanaged.GetExistingUnmanagedSystem<SEventForwarder>();
            return forwarder == SystemHandle.Null ? null : entityManager.GetComponentObject<GASInternalBridge>(forwarder);
        }

        public void Enqueue(Action action)
        {
            lock (_lock)
            {
                _pendingEvents.Add(action);
            }
        }

        public void Enqueue<T>(T evt) where T : struct
        {
            if (CaptureEvent is { } capture)
            {
                capture(evt);
                return;
            }
            lock (_lock) _pendingEvents.Add(() => OnEventEnqueued?.Invoke(evt));
        }

        public void Drain()
        {
            Action[] snapshot;
            lock (_lock)
            {
                if (_pendingEvents.Count == 0) return;
                snapshot = _pendingEvents.ToArray();
                _pendingEvents.Clear();
            }

            OnBeforeDrain?.Invoke();
            foreach (var action in snapshot)
                action?.Invoke();
        }

        public void Clear()
        {
            lock (_lock)
            {
                _pendingEvents.Clear();
            }
        }

        internal void Reset()
        {
            Clear();
            OnBeforeDrain = null;
            OnEventEnqueued = null;
        }
    }
}
