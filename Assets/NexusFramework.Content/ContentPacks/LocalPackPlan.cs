using System;
using System.Collections.Generic;
using System.Linq;
using NexusFramework.ContentPacks.Sdk;

namespace NexusFramework.ContentPacks
{
    internal sealed class LocalPackPlan
    {
        private readonly Dictionary<string, BundleManifest> _owners = new Dictionary<string, BundleManifest>(StringComparer.Ordinal);
        private readonly Dictionary<string, PackManifest> _selected = new Dictionary<string, PackManifest>(StringComparer.Ordinal);
        private readonly List<PackFailure> _failures;
        internal readonly List<PackStep> Steps = new List<PackStep>();
        internal readonly List<string> Order = new List<string>();

        internal LocalPackPlan(IEnumerable<BundleManifest> catalog, IEnumerable<string> enabled,
            Version sdk, Dictionary<string, ServicePolicy> policies, List<PackFailure> failures)
        {
            _failures = failures;
            var bundles = new Dictionary<string, BundleManifest>(StringComparer.Ordinal);
            var activeBundles = new Dictionary<string, BundleManifest>(StringComparer.Ordinal);
            var requested = new HashSet<string>(enabled, StringComparer.Ordinal);
            foreach (var bundle in catalog)
            {
                if (bundles.ContainsKey(bundle.Id)) Reject(bundle.Id, "Duplicate bundle.");
                else bundles.Add(bundle.Id, bundle);
                foreach (var pack in bundle.Packs)
                {
                    if (_owners.ContainsKey(pack.Id))
                    {
                        Reject(pack.Id, $"Duplicate pack in {_owners[pack.Id].Id} and {bundle.Id}.");
                        continue;
                    }
                    _owners.Add(pack.Id, bundle);
                    if (!requested.Remove(pack.Id)) continue;
                    activeBundles[bundle.Id] = bundle;
                    _selected.Add(pack.Id, pack);
                    if (!pack.Sdk.Contains(sdk)) Reject(pack.Id, $"Incompatible SDK {sdk}.");
                }
            }
            foreach (var id in requested) Reject(id, "Requested pack not found.");

            // Bundle 依赖仅检查本地可用性；不把同 Bundle 的兄弟包带入注册顺序。
            Sort(activeBundles, b => b.Dependencies, b => b.Version, b => 0);
            Order.AddRange(Sort(_selected, p => p.Dependencies, p => p.Version, p => p.Priority));
            foreach (var pack in _selected.Values)
            foreach (var part in pack.Parts)
                if (part.Kind == PartKind.Text && !_selected.ContainsKey(part.TargetPackId))
                    Reject(pack.Id, $"Inactive text target {part.TargetPackId} for {part.Key}.");

            var winners = SelectServices(policies);
            if (_failures.Count != 0) return;
            foreach (var id in Order)
            {
                var pack = _selected[id];
                foreach (var key in pack.Services)
                    if (policies[key] == ServicePolicy.Extensible || winners[key] == id)
                        Steps.Add(new PackStep(PackPhase.RegisterService, _owners[id].Id, pack, key));
            }
            foreach (var kind in new[] { PartKind.Resource, PartKind.Data, PartKind.Text })
            foreach (var id in Order)
            foreach (var part in _selected[id].Parts)
                if (part.Kind == kind) Steps.Add(new PackStep(PackPhase.Mount, _owners[id].Id, _selected[id], part: part));
            foreach (var phase in new[] { PackPhase.Resolve, PackPhase.Start })
            foreach (var id in Order)
                Steps.Add(new PackStep(phase, _owners[id].Id, _selected[id]));
        }

        private Dictionary<string, string> SelectServices(Dictionary<string, ServicePolicy> policies)
        {
            var winners = new Dictionary<string, string>(StringComparer.Ordinal);
            var claims = _selected.Values.SelectMany(pack => pack.Services.Select(key => new { key, pack }));
            foreach (var group in claims.GroupBy(c => c.key, c => c.pack, StringComparer.Ordinal))
            {
                var key = group.Key;
                if (!policies.TryGetValue(key, out var policy) || policy == ServicePolicy.Reserved)
                {
                    foreach (var pack in group) Reject(pack.Id, $"Reserved or unknown service {key}.");
                    continue;
                }
                if (policy == ServicePolicy.Extensible) continue;
                foreach (var tier in group.GroupBy(p => p.Priority).OrderBy(g => g.Key))
                {
                    var sources = tier.Select(p => p.Id).OrderBy(id => id, StringComparer.Ordinal).ToArray();
                    if (sources.Length > 1)
                        Reject(sources[0], $"Service {key} tied at {tier.Key}: {string.Join(", ", sources)}.");
                    winners[key] = sources[0];
                }
            }
            return winners;
        }

        private List<string> Sort<T>(Dictionary<string, T> nodes, Func<T, IReadOnlyList<Dependency>> dependencies,
            Func<T, Version> version, Func<T, int> priority)
        {
            var incoming = nodes.Keys.ToDictionary(id => id, id => 0, StringComparer.Ordinal);
            var children = nodes.Keys.ToDictionary(id => id, id => new List<string>(), StringComparer.Ordinal);
            foreach (var pair in nodes)
            foreach (var dependency in dependencies(pair.Value))
            {
                if (!nodes.TryGetValue(dependency.Id, out var target))
                {
                    Reject(pair.Key, $"Missing active dependency {dependency.Id}.");
                    continue;
                }
                if (!dependency.Versions.Contains(version(target)))
                    Reject(pair.Key, $"Incompatible dependency {dependency.Id} {version(target)}.");
                if (priority(target) > priority(pair.Value))
                    Reject(pair.Key, $"Dependency {dependency.Id} has higher priority.");
                children[dependency.Id].Add(pair.Key);
                incoming[pair.Key]++;
            }

            // 保证 Config 接受的优先级不倒退，同级先满足依赖，再按 ID 排序。
            var ready = new SortedSet<string>(Comparer<string>.Create((a, b) =>
            {
                var diff = priority(nodes[a]).CompareTo(priority(nodes[b]));
                return diff != 0 ? diff : string.CompareOrdinal(a, b);
            }));
            foreach (var pair in incoming) if (pair.Value == 0) ready.Add(pair.Key);
            var order = new List<string>();
            while (ready.Count > 0)
            {
                var id = ready.Min;
                ready.Remove(id);
                order.Add(id);
                foreach (var child in children[id]) if (--incoming[child] == 0) ready.Add(child);
            }
            foreach (var pair in incoming)
                if (pair.Value != 0) Reject(pair.Key, "Blocked by dependency cycle.");
            return order;
        }

        private void Reject(string id, string message) => _failures.Add(new PackFailure("Validate", id, message));
    }
}
