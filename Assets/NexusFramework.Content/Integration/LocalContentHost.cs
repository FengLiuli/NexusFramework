using System;
using System.Collections.Generic;
using NexusFramework.Asset;
using NexusFramework.ContentPacks.Sdk;
using NexusFramework.Localization;
using Object = UnityEngine.Object;

namespace NexusFramework.ContentPacks
{
    /// <summary>向本地同步运行时提供可替换的装配入口。一个实例供一批内容独占。</summary>
    public sealed class LocalContentHost : ILocalPackHost
    {
        private readonly Func<PackStep, IPackOperation> _code, _data, _resource, _text;

        public LocalContentHost(Func<PackStep, IPackOperation> code = null,
            Func<PackStep, IPackOperation> data = null, Func<PackStep, IPackOperation> resource = null,
            Func<PackStep, IPackOperation> text = null)
        {
            (_code, _data, _resource, _text) = (code, data, resource, text);
        }

        public IPackOperation Prepare(PackStep step)
        {
            if (step == null) throw new ArgumentNullException(nameof(step));
            if (step.Phase != PackPhase.Mount)
            {
                if (_code != null) return _code(step);
                if (step.Phase == PackPhase.RegisterService)
                    throw new InvalidOperationException($"No service provider for {step.ServiceKey}.");
                return Empty.Instance;
            }

            var provide = step.Part.Kind switch
            {
                PartKind.Resource => _resource,
                PartKind.Data => _data,
                PartKind.Text => _text,
                _ => null
            };
            if (provide == null) throw new InvalidOperationException($"No {step.Part.Kind} provider for {step.Part.Key}.");
            return provide(step);
        }

        private sealed class Empty : IPackOperation
        {
            public static readonly Empty Instance = new();
            public void Apply() { }
            public void Dispose() { }
        }

        /// <summary>素材由指定服务持有。同步启动要求加载器在返回前完成，迟到凭据交回服务。</summary>
        public sealed class Assets<T> where T : Object
        {
            private readonly IAssetService _service;
            private readonly Func<PackStep, string> _path;
            private readonly Dictionary<(string pack, string key), IAssetLease<T>> _leases = new();

            public Assets(IAssetService service, Func<PackStep, string> path)
            {
                _service = service ?? throw new ArgumentNullException(nameof(service));
                _path = path ?? throw new ArgumentNullException(nameof(path));
            }

            public T Borrow(string pack, string key) =>
                _leases.TryGetValue((pack, key), out var lease) ? lease.Value : null;

            public IPackOperation Prepare(PackStep step) => new Mount(this, step);

            private sealed class Mount : IPackOperation
            {
                private readonly Assets<T> _owner;
                private readonly PackStep _step;
                private IAssetLease<T> _lease;
                private (string, string) Key => (_step.Pack.Id, _step.Part.Key);

                public Mount(Assets<T> owner, PackStep step) => (_owner, _step) = (owner, step);

                public void Apply()
                {
                    _lease = _owner._service.Load<T>(_owner._path(_step));
                    if (!_lease.IsDone) throw new InvalidOperationException($"Pending local asset {_step.Part.Key}.");
                    if (_lease.Error != null || _lease.Value == null)
                        throw new InvalidOperationException(_lease.Error ?? $"Missing asset {_step.Part.Key}.");
                    _owner._leases.Add(Key, _lease);
                }

                public void Dispose()
                {
                    var release = _lease;
                    if (release == null) return;
                    _lease = null;
                    if (_owner._leases.TryGetValue(Key, out var lease) && ReferenceEquals(release, lease))
                        _owner._leases.Remove(Key);
                    release.Dispose();
                }
            }
        }

        /// <summary>一份内容部件独占一张译文表。宿主应分配独立的目录或保留对应的来源和表名。</summary>
        public sealed class TextTable : IPackOperation
        {
            private readonly ILocalizationRegistry _catalog;
            private readonly PackStep _step;
            private readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> _columns;
            private string Table => _step.Pack.Id + ":" + _step.Part.Key;
            private bool _mounted;

            public TextTable(ILocalizationRegistry catalog, PackStep step,
                IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> columns)
            {
                _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
                _step = step ?? throw new ArgumentNullException(nameof(step));
                _columns = columns ?? throw new ArgumentNullException(nameof(columns));
            }

            public void Apply()
            {
                var pack = _step.Pack;
                _catalog.ReplaceTable(pack.Id, Table, new[] { _step.Part.TargetPackId }, pack.Priority, _columns);
                _mounted = true;
            }

            public void Dispose()
            {
                if (!_mounted) return;
                _catalog.RemoveTable(_step.Pack.Id, Table);
                _mounted = false;
            }
        }
    }
}
