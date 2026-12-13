using System;
using System.Collections.Generic;
using System.Text;
using NexusFramework.DataCarrier;
using NexusFramework.Identity;
using Unity.Collections;
using Unity.Entities;

namespace NexusFramework.ECS
{
    // 这里只保存业务关系。根的生命周期、业务键与当前 ID 的对应表由宿主负责重建。
    [Serializable]
    public sealed class CarrierReferenceArchive
    {
        public const int CurrentVersion = 1;
        public int SchemaVersion;
        public Entry[] Entries;

        [Serializable]
        public struct Entry
        {
            public string SourceKey;
            public string SourceType;
            public string TargetKey;
            public string TargetType;
            public string DefinitionKey;
        }
    }

    public sealed partial class ECSCarrierService
    {
        #region 非战斗引用档

        // 每个来源一个引用槽；只对显式指定的来源保存，缺失或悬空不能静默漏存。
        public bool TrySaveReferences(int[] sources, IReadOnlyDictionary<string, int> instances,
            out CarrierReferenceArchive archive)
        {
            archive = null;
            var snapshot = Runtime.Published;
            if (sources == null || sources.Length == 0 || !TryIndexInstances(instances, out _, out var keys) ||
                !ReferenceEquals(snapshot, Runtime.Published)) return false;
            var entries = new CarrierReferenceArchive.Entry[sources.Length];
            var seen = new HashSet<int>();
            for (var i = 0; i < entries.Length; i++)
            {
                var id = sources[i];
                if (!seen.Add(id) || !keys.TryGetValue(id, out var source) ||
                    !TryGetReference(id, out var targetId, out var definition) || !keys.TryGetValue(targetId, out var target))
                    return false;
                entries[i] = new CarrierReferenceArchive.Entry
                {
                    SourceKey = source, SourceType = GetTypeName(GetCarrierTypeId(id)),
                    TargetKey = target, TargetType = GetTypeName(GetCarrierTypeId(targetId)), DefinitionKey = definition
                };
            }
            archive = new CarrierReferenceArchive { SchemaVersion = CarrierReferenceArchive.CurrentVersion, Entries = entries };
            return true;
        }

        // 首次建立关系和读档共用一条路径。目录来自本次重建，不能从档案反推缺失定义。
        public CarrierBatchResult RestoreReferences(CarrierReferenceArchive archive,
            IReadOnlyDictionary<string, int> instances, IEnumerable<string> definitionKeys, out string error)
        {
            if (archive == null || archive.SchemaVersion != CarrierReferenceArchive.CurrentVersion)
                return Reject("Unsupported reference archive version.", out error);
            // 宿主目录的枚举器可重入并推进帧，不能拿旧目录在新快照上重新解析裸 ID。
            var snapshot = Runtime.Published;
            var entries = archive.Entries;
            if (entries == null || entries.Length == 0 || definitionKeys == null ||
                !TryIndexInstances(instances, out var ids, out _))
                return Reject("Invalid reference archive or instance directory.", out error);

            var definitions = new HashSet<string>(definitionKeys, StringComparer.Ordinal);
            var seen = new HashSet<int>();
            var bindings = new ReferenceBinding[entries.Length];
            if (!ReferenceEquals(snapshot, Runtime.Published))
                return Reject("Published snapshot changed during reference resolution.", out error);
            for (var i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                if (entry.SourceKey == null || !ids.TryGetValue(entry.SourceKey, out var source) || !seen.Add(source) ||
                    !snapshot.TryGet(source, out var from) || GetTypeName(from.TypeId) != entry.SourceType)
                    return Reject($"Invalid or duplicate source at entry {i}: '{entry.SourceKey}'.", out error);
                if (entry.TargetKey == null || !ids.TryGetValue(entry.TargetKey, out var target) ||
                    !snapshot.TryGet(target, out var to) || GetTypeName(to.TypeId) != entry.TargetType)
                    return Reject($"Invalid target at entry {i}: '{entry.TargetKey}'.", out error);
                var key = entry.DefinitionKey;
                if (!IsStableKey(key) || !definitions.Contains(key) || Encoding.UTF8.GetByteCount(key) > FixedString512Bytes.UTF8MaxLengthInBytes)
                    return Reject($"Invalid definition at entry {i}: '{key}'.", out error);
                bindings[i] = new ReferenceBinding(source, from.Entity, target, to.Entity, key);
            }
            var result = Runtime.SubmitReferences(bindings);
            error = result.State == CarrierBatchState.Queued ? null : "The runtime is not accepting references.";
            return result;
        }

        private static CarrierBatchResult Reject(string message, out string error)
        {
            error = message;
            return CarrierBatchResult.Rejected;
        }

        private static bool IsStableKey(string value)
        {
            if (!IdKey.TryParse(value, true, out var key) || key.Value != value) return false;
            for (var i = 0; i < value.Length; i++)
            {
                if (char.IsWhiteSpace(value[i]) || char.IsControl(value[i])) return false;
                if (!char.IsSurrogate(value[i])) continue;
                if (!char.IsSurrogatePair(value, i)) return false;
                i++;
            }
            return true;
        }

        private bool TryIndexInstances(IReadOnlyDictionary<string, int> instances,
            out Dictionary<string, int> ids, out Dictionary<int, string> keys)
        {
            ids = new Dictionary<string, int>(StringComparer.Ordinal);
            keys = new Dictionary<int, string>();
            if (instances == null) return false;
            foreach (var pair in instances)
                if (!IsStableKey(pair.Key) || !IsStableKey(GetTypeName(GetCarrierTypeId(pair.Value))) ||
                    !ids.TryAdd(pair.Key, pair.Value) || !keys.TryAdd(pair.Value, pair.Key)) return false;
            return true;
        }

        public bool TryGetReference(int sourceId, out int targetId, out string definitionKey)
        {
            targetId = 0;
            definitionKey = null;
            var snapshot = Runtime.Published;
            if (!snapshot.TryGet(sourceId, out var row) || row.Reference == null ||
                !snapshot.TryGet(row.Reference.TargetId, out var target) || target.Entity != row.Reference.Target) return false;
            targetId = row.Reference.TargetId;
            definitionKey = row.Reference.DefinitionKey;
            return true;
        }

        #endregion

        #region 引用组件与发布投影

        internal struct ReferenceSlot : IComponentData
        {
            public int TargetId;
            public Entity Target;
            public FixedString512Bytes DefinitionKey;
        }

        internal readonly struct ReferenceBinding
        {
            internal readonly int SourceId;
            internal readonly Entity Source;
            internal readonly ReferenceSlot Slot;

            internal ReferenceBinding(int sourceId, Entity source, int targetId, Entity target, string definitionKey)
            {
                SourceId = sourceId;
                Source = source;
                Slot = new ReferenceSlot { TargetId = targetId, Target = target, DefinitionKey = new FixedString512Bytes(definitionKey) };
            }
        }

        internal CarrierOperationStatus ApplyReferences(ReferenceBinding[] bindings, HashSet<int> dirty)
        {
            foreach (var binding in bindings)
                if (!TryGetStoredEntity(binding.SourceId, out var source) || source != binding.Source ||
                    !TryGetStoredEntity(binding.Slot.TargetId, out var target) || target != binding.Slot.Target)
                    return CarrierOperationStatus.Conflict;

            var entities = Runtime.Entities;
            foreach (var binding in bindings)
            {
                if (entities.HasComponent<ReferenceSlot>(binding.Source)) entities.SetComponentData(binding.Source, binding.Slot);
                else entities.AddComponentData(binding.Source, binding.Slot);
                dirty.Add(binding.SourceId);
            }
            return CarrierOperationStatus.Succeeded;
        }

        internal sealed class ReferenceView
        {
            internal readonly int TargetId;
            internal readonly Entity Target;
            internal readonly string DefinitionKey;

            internal ReferenceView(ReferenceSlot slot) =>
                (TargetId, Target, DefinitionKey) = (slot.TargetId, slot.Target, slot.DefinitionKey.ToString());
        }

        private ReferenceView CaptureReference(Entity entity) => Runtime.Entities.HasComponent<ReferenceSlot>(entity)
            ? new ReferenceView(Runtime.Entities.GetComponentData<ReferenceSlot>(entity)) : null;

        #endregion
    }
}
