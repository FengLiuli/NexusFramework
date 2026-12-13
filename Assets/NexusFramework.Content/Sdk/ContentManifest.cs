using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace NexusFramework.ContentPacks.Sdk
{
    public sealed class VersionRange
    {
        public Version Minimum { get; }
        public Version ExclusiveMaximum { get; }

        public VersionRange(Version minimum, Version exclusiveMaximum)
        {
            Minimum = ManifestRules.CheckVersion(minimum);
            ExclusiveMaximum = ManifestRules.CheckVersion(exclusiveMaximum);
            if (Minimum >= ExclusiveMaximum) throw new ArgumentException("Empty version range.");
        }

        public bool Contains(Version value) => value >= Minimum && value < ExclusiveMaximum;
    }

    public sealed class Dependency
    {
        public string Id { get; }
        public VersionRange Versions { get; }

        public Dependency(string id, VersionRange versions)
        {
            Id = ManifestRules.CheckId(id);
            Versions = versions ?? throw new ArgumentNullException(nameof(versions));
        }
    }

    public enum PartKind { Resource, Data, Text }

    public sealed class ContentPart
    {
        public PartKind Kind { get; }
        public string Key { get; }
        public string TargetPackId { get; }

        public ContentPart(PartKind kind, string key, string targetPackId = null)
        {
            if (!Enum.IsDefined(typeof(PartKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));
            Kind = kind;
            Key = ManifestRules.CheckKey(key);
            if (kind == PartKind.Text) TargetPackId = ManifestRules.CheckId(targetPackId);
            else if (targetPackId != null) throw new ArgumentException("Only text has a target.");
        }
    }

    public sealed class PackManifest
    {
        public string Id { get; }
        public Version Version { get; }
        public int Priority { get; }
        public VersionRange Sdk { get; }
        public IReadOnlyList<Dependency> Dependencies { get; }
        public IReadOnlyList<ContentPart> Parts { get; }
        public IReadOnlyList<string> Services { get; }

        public PackManifest(string id, Version version, int priority, VersionRange sdk,
            IEnumerable<Dependency> dependencies = null, IEnumerable<ContentPart> parts = null,
            IEnumerable<string> services = null)
        {
            Id = ManifestRules.CheckId(id);
            Version = ManifestRules.CheckVersion(version);
            if (id == "core" ? priority != 0 : priority <= 0) throw new ArgumentOutOfRangeException(nameof(priority));
            Priority = priority;
            Sdk = sdk ?? throw new ArgumentNullException(nameof(sdk));
            Dependencies = ManifestRules.Copy(dependencies, d => d.Id);
            Parts = ManifestRules.Copy(parts, p => p.Key);
            Services = ManifestRules.Copy(services, ManifestRules.CheckKey);
        }
    }

    public sealed class BundleManifest
    {
        public string Id { get; }
        public Version Version { get; }
        public IReadOnlyList<PackManifest> Packs { get; }
        public IReadOnlyList<Dependency> Dependencies { get; }

        public BundleManifest(string id, Version version, IEnumerable<PackManifest> packs,
            IEnumerable<Dependency> dependencies = null)
        {
            Id = ManifestRules.CheckId(id);
            Version = ManifestRules.CheckVersion(version);
            Packs = ManifestRules.Copy(packs, p => p.Id);
            if (Packs.Count == 0) throw new ArgumentException("Empty bundle.");
            Dependencies = ManifestRules.Copy(dependencies, d => d.Id);
        }
    }

    internal static class ManifestRules
    {
        private static readonly Regex Qualified = new Regex(@"\A[a-z0-9_-]+(?:\.[a-z0-9_-]+)+\z");

        internal static string CheckId(string id) => id == "core" ? id : CheckKey(id);

        internal static string CheckKey(string key)
        {
            if (key == null || key.Length > 64 || !Qualified.IsMatch(key))
                throw new ArgumentException($"Expected a namespaced key: '{key}'.");
            return key;
        }

        internal static Version CheckVersion(Version value)
        {
            if (value == null || value.Build < 0 || value.Revision >= 0)
                throw new ArgumentException("Expected major.minor.patch.");
            return value;
        }

        internal static IReadOnlyList<T> Copy<T>(IEnumerable<T> items, Func<T, string> key) where T : class
        {
            var copy = items?.ToArray() ?? Array.Empty<T>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in copy)
                if (item == null || !seen.Add(key(item))) throw new ArgumentException($"Null or duplicate {typeof(T).Name}.");
            return Array.AsReadOnly(copy);
        }
    }
}
