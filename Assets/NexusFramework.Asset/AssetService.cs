using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NexusFramework.Asset
{
    /// <summary>加载器在 Unity 主线程完成一次请求，把资源和释放责任一起交给调用方。</summary>
    public interface IAssetLoader
    {
        void Begin(string key, Type type, Action<LoadedAsset> complete);
    }

    public sealed class LoadedAsset : IDisposable
    {
        private Action _release;
        public Object Value { get; private set; }
        public string Error { get; }

        public LoadedAsset(Object value, Action release, string error = null) =>
            (Value, _release, Error) = (value, release, error);

        public void Dispose()
        {
            var release = _release;
            _release = null;
            Value = null;
            release?.Invoke();
        }
    }

    public interface IAssetLease<out T> : IDisposable where T : Object
    {
        bool IsDone { get; }
        bool IsReleased { get; }
        T Value { get; }
        string Error { get; }
    }

    public interface IAssetService : IService
    {
        IAssetLease<T> Load<T>(string key, Action<IAssetLease<T>> ready = null) where T : Object;
    }

    /// <summary>每个宿主按资源键和请求类型共享正在加载和已经加载的结果。仅从主线程调用。</summary>
    public sealed class AssetService : AbstractService, IAssetService
    {
        private readonly IAssetLoader _loader;
        private readonly Dictionary<(string, Type), IDisposable> _entries = new();
        private readonly HashSet<IDisposable> _owned = new();
        private bool _running;

        public AssetService(IAssetLoader loader) => _loader = loader ?? throw new ArgumentNullException(nameof(loader));
        protected override void OnInit() => _running = true;

        protected override void OnDeinit()
        {
            _running = false;
            var entries = new List<IDisposable>(_owned);
            _entries.Clear();
            foreach (var entry in entries) entry.Dispose();
        }

        public IAssetLease<T> Load<T>(string key, Action<IAssetLease<T>> ready = null) where T : Object
        {
            if (!_running) throw new InvalidOperationException("Asset service is not running.");
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Expected a resource key.", nameof(key));
            var id = (key, typeof(T));
            if (_entries.TryGetValue(id, out var found)) return ((Entry<T>)found).Borrow(ready);

            var entry = new Entry<T>(this, key);
            _entries.Add(id, entry);
            _owned.Add(entry);
            var request = entry.Borrow(ready);
            try { _loader.Begin(key, typeof(T), entry.Complete); }
            catch (Exception error) { entry.Complete(new LoadedAsset(null, null, error.GetBaseException().Message)); }
            return request;
        }

        private sealed class Entry<T> : IDisposable where T : Object
        {
            private readonly AssetService _owner;
            private readonly string _key;
            private readonly List<Lease> _readers = new();
            private LoadedAsset _result;
            private bool _done, _closed;
            private string _error;

            public Entry(AssetService owner, string key) => (_owner, _key) = (owner, key);

            public IAssetLease<T> Borrow(Action<IAssetLease<T>> ready)
            {
                var lease = new Lease(this, ready);
                _readers.Add(lease);
                if (_done) lease.Notify();
                return lease;
            }

            public void Complete(LoadedAsset result)
            {
                if (_closed || _done)
                {
                    if (!ReferenceEquals(_result, result)) Release(result);
                    return;
                }
                _done = true;
                _error = result?.Error;
                if (string.IsNullOrEmpty(_error) && (result?.Value == null || !(result.Value is T)))
                    _error = $"Missing or incompatible {typeof(T).Name} at '{_key}'.";
                if (string.IsNullOrEmpty(_error)) _result = result;
                else
                {
                    // 失败允许立即重试，旧请求的释放不能影响同键的新加载。
                    Forget();
                    Release(result);
                }

                foreach (var lease in _readers.ToArray()) lease.Notify();
            }

            private void Forget()
            {
                var id = (_key, typeof(T));
                if (_owner._entries.TryGetValue(id, out var current) && ReferenceEquals(this, current))
                    _owner._entries.Remove(id);
            }

            private static void Release(LoadedAsset result)
            {
                try { result?.Dispose(); }
                catch (Exception e) { Debug.LogWarning($"[NF.Asset] Release failed: {e.GetBaseException().Message}"); }
            }

            public void Dispose()
            {
                if (_closed) return;
                _closed = true;
                Forget();
                _owner._owned.Remove(this);
                foreach (var lease in _readers) lease.Invalidate();
                _readers.Clear();
                var result = _result;
                _result = null;
                Release(result);
            }

            private sealed class Lease : IAssetLease<T>
            {
                private Entry<T> _entry;
                private Action<IAssetLease<T>> _ready;
                public Lease(Entry<T> entry, Action<IAssetLease<T>> ready) => (_entry, _ready) = (entry, ready);
                public bool IsDone => _entry == null || _entry._done;
                public bool IsReleased => _entry == null;
                public T Value => _entry?._result?.Value as T;
                public string Error => _entry?._error;

                public void Notify()
                {
                    var callback = _ready;
                    _ready = null;
                    if (_entry == null) return;
                    try { callback?.Invoke(this); }
                    catch (Exception e) { Debug.LogWarning($"[NF.Asset] Reader failed: {e.GetBaseException().Message}"); }
                }

                public void Invalidate() => (_entry, _ready) = (null, null);

                public void Dispose()
                {
                    var entry = _entry;
                    if (entry == null) return;
                    Invalidate();
                    entry._readers.Remove(this);
                    if (entry._readers.Count == 0) entry.Dispose();
                }
            }
        }
    }

    /// <summary>使用 Resources 中由本服务独占加载的普通资源。预制体及其组件应使用专门的实例化后端。</summary>
    public sealed class ResourcesAssetLoader : IAssetLoader
    {
        public void Begin(string key, Type type, Action<LoadedAsset> complete)
        {
            if (typeof(GameObject).IsAssignableFrom(type) || typeof(Component).IsAssignableFrom(type) || type == typeof(Object))
            {
                complete(new LoadedAsset(null, null, $"Unsupported Resources type: {type.Name}"));
                return;
            }
            var value = Resources.Load(key, type);
            if (value == null) complete(new LoadedAsset(null, null, $"Resource '{key}' was not found."));
            else complete(new LoadedAsset(value, () => Resources.UnloadAsset(value)));
        }
    }
}
