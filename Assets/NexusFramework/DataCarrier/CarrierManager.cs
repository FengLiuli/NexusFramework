using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NexusFramework.Identity;
using UnityEngine;

namespace NexusFramework.DataCarrier
{
    /// <summary>
    ///     载体管理器接口
    /// </summary>
    public interface ICarrierService : IService, ICarrier { }

    public partial interface ICarrier
    {
        // 统计信息
        int TotalCarrierCount { get; }

        int TotalTraitCount { get; }

        // 类型注册
        int RegisterType(string typeName);
        bool IsTypeRegistered(string typeName);
        int GetTypeId(string typeName);
        string GetTypeName(int typeId);

        // 载体管理
        int CreateCarrier(int typeId);
        int CreateCarrier(string typeName);
        bool DestroyCarrier(int carrierId);
        bool IsCarrierValid(int carrierId);
        int GetCarrierTypeId(int carrierId);
        IEnumerable<int> GetCarriersByType(int typeId);
        int GetCarrierCount(int typeId);

        /// <summary>全部载体。用于需要跨类型遍历的场景（如按 Tag 反查）。</summary>
        IEnumerable<int> GetAllCarriers();

        // 特征管理
        bool AddTrait(int carrierId, Type traitType, string serializedData = null);
        bool AddTrait<T>(int carrierId) where T : class, IDataTrait;
        bool RemoveTrait<T>(int carrierId) where T : class, IDataTrait;
        T GetTrait<T>(int carrierId) where T : class, IDataTrait;
        bool HasTrait<T>(int carrierId) where T : class, IDataTrait;
        IEnumerable<IDataTrait> GetAllTraits(int carrierId);
        IEnumerable<Type> GetTraitTypes(int carrierId);

        // 查询功能
        IEnumerable<int> FindCarriersWithTrait<T>() where T : class, IDataTrait;
        IEnumerable<int> FindCarriersWithTraits(params Type[] traitTypes);

        // 索引表管理
        /// <summary>注册索引表（以 index.Name 为键）。重名不同实例被拒绝（保留先者）。</summary>
        void RegisterIndex(ICarrierIndex index);

        /// <summary>按表名注销。返回是否确实移除。</summary>
        bool UnregisterIndex(string name);

        /// <summary>按表名获取（非泛型）。不存在返回 null。</summary>
        ICarrierIndex GetIndex(string name);

        /// <summary>按表名 + 类型安全获取。名字不存在或类型不符返回 false。</summary>
        bool TryGetIndex<TIndex>(string name, out TIndex index) where TIndex : class, ICarrierIndex;

        /// <summary>全部索引（快照副本，用于诊断）。</summary>
        IReadOnlyCollection<ICarrierIndex> GetAllIndexes();

    }

    public sealed class BaseCarrierService : AbstractService, ICarrierService, IIdDomainConsumer, IComponentDependencies
    {
        private const string TypeDomain = IDService.CarrierTypeDomain;
        private const string InstanceDomain = IDService.CarrierInstanceDomain;
        private static readonly IReadOnlyCollection<Type> Dependencies = Array.AsReadOnly(new[] { typeof(IIdService), typeof(ITagService) });
        private readonly Dictionary<int, Dictionary<Type, IDataTrait>> carrierTraits = new();
        private readonly Dictionary<int, HashSet<int>> carriersByType = new();
        private readonly Dictionary<Type, HashSet<int>> traitReverseIndex = new();
        private readonly Dictionary<string, ICarrierIndex> indexesByTable = new();
        private readonly object lockObject = new();
        private IIdService ids;
        private IdDomainAccess typeAccess;
        private IdDomainAccess instanceAccess;
        private readonly Func<int, bool> canDestroy;
        private readonly List<int> pendingReleases = new();
        private int releaseDeferralDepth;
        private bool disposed = true;

        public BaseCarrierService(Func<int, bool> canDestroy = null) => this.canDestroy = canDestroy;
        private ITagService TagService => Architecture.GetService<ITagService>();

        public IReadOnlyCollection<Type> RequiredContracts => Dependencies;
        public CarrierReadMode ReadMode => CarrierReadMode.Realtime;

        void IIdDomainConsumer.BindIdDomain(IIdService service, IdDomainAccess access)
        {
            if (!access.Allows(service, access.Domain)) throw new ArgumentException("Invalid ID domain access.", nameof(access));
            ids = service;
            if (access.Domain == TypeDomain) typeAccess = access;
            else if (access.Domain == InstanceDomain) instanceAccess = access;
        }

        protected override void OnInit() => disposed = false;

        protected override void OnDeinit()
        {
            lock (lockObject)
            {
                disposed = true;
                foreach (var traits in carrierTraits.Values)
                    foreach (var trait in traits.Values) DestroyTrait(trait);
                carrierTraits.Clear();
                carriersByType.Clear();
                traitReverseIndex.Clear();
                indexesByTable.Clear();
            }
        }

        public CarrierBatchResult Submit(IReadOnlyList<CarrierOperation> operations)
        {
            if (disposed) return CarrierBatchResult.Rejected;
            BeginDeferredReleases();
            try
            {
                return CarrierBatchExecutor.Execute(operations, CreateCarrier, AddTrait, ModifyValue, TagService.AddTag, DestroyCarrier);
            }
            finally { EndDeferredReleases(); }
        }

        private void BeginDeferredReleases()
        {
            lock (lockObject) releaseDeferralDepth++;
        }

        private void EndDeferredReleases()
        {
            lock (lockObject)
            {
                if (--releaseDeferralDepth != 0 || pendingReleases.Count == 0) return;
                if (disposed)
                {
                    pendingReleases.Clear();
                    return;
                }

                // 先摘除本轮记录，避免替代 ID 服务同步重入时再次释放旧句柄。
                var releases = pendingReleases.ToArray();
                pendingReleases.Clear();
                foreach (var carrierId in releases) ids.Release(InstanceDomain, carrierId, instanceAccess);
            }
        }

        #region 数据存储

        #endregion

        #region 类型注册

        public int RegisterType(string typeName)
        {
            lock (lockObject)
            {
                if (disposed)
                    return 0;

                var id = ids.Intern(TypeDomain, typeName, typeAccess);
                if (id <= 0)
                    return 0;

                if (!carriersByType.ContainsKey(id))
                    carriersByType[id] = new HashSet<int>();

                return id;
            }
        }

        public bool IsTypeRegistered(string typeName)
        {
            lock (lockObject) return !disposed && ids.TryGetId(TypeDomain, typeName, out _);
        }

        public int GetTypeId(string typeName)
        {
            lock (lockObject) return !disposed && ids.TryGetId(TypeDomain, typeName, out var id) ? id : 0;
        }

        public string GetTypeName(int typeId)
        {
            lock (lockObject) return !disposed && ids.TryGetKey(TypeDomain, typeId, out var key) ? key : null;
        }

        #endregion

        #region 载体管理

        public int CreateCarrier(int typeId)
        {
            if (typeId == 0)
            {
                Debug.LogError("Cannot create carrier with Invalid type");
                return 0;
            }

            lock (lockObject)
            {
                if (disposed || !ids.IsAlive(TypeDomain, typeId))
                {
                    Debug.LogError($"Type ID {typeId} is not registered");
                    return 0;
                }

                var id = ids.Allocate(InstanceDomain, typeId, instanceAccess);
                if (id == 0)
                {
                    Debug.LogError("Carrier instance allocator exhausted");
                    return 0;
                }

                var carrierId = id;
                carrierTraits[carrierId] = new Dictionary<Type, IDataTrait>();

                if (!carriersByType.TryGetValue(typeId, out var carriers))
                {
                    carriers = new HashSet<int>();
                    carriersByType[typeId] = carriers;
                }

                carriers.Add(carrierId);
                return carrierId;
            }
        }

        public int CreateCarrier(string typeName)
        {
            var typeId = RegisterType(typeName);
            return typeId == 0 ? 0 : CreateCarrier(typeId);
        }

        public bool DestroyCarrier(int carrierId)
        {
            if (carrierId <= 0 || canDestroy?.Invoke(carrierId) == false)
                return false;

            ICarrierIndex[] indexSnapshot;
            lock (lockObject)
            {
                if (!carrierTraits.TryGetValue(carrierId, out var traits)) return false;
                carrierTraits.Remove(carrierId);
                foreach (var pair in traits)
                {
                    if (traitReverseIndex.TryGetValue(pair.Key, out var carriersById)) carriersById.Remove(carrierId);
                    DestroyTrait(pair.Value);
                }

                if (ids.TryGetTypeId(InstanceDomain, carrierId, out var typeId) &&
                    carriersByType.TryGetValue(typeId, out var carriersOfType)) carriersOfType.Remove(carrierId);
                indexSnapshot = indexesByTable.Count == 0 ? Array.Empty<ICarrierIndex>() : indexesByTable.Values.ToArray();
            }

            // 锁外协调其他服务；通知完成前不允许复用旧句柄。
            var clean = true;
            foreach (var index in indexSnapshot)
            {
                try { index.OnCarrierRemoved(carrierId); }
                catch (Exception error)
                {
                    clean = false;
                    Debug.LogError($"Carrier index '{index.Name}' OnCarrierRemoved failed: {error.Message}");
                }
            }
            TagService.OnCarrierDestroyed(carrierId);
            Architecture.SendEvent(new CarrierDestroyedEvent { Carrier = carrierId });
            lock (lockObject)
            {
                if (!clean || disposed) return true;
                if (releaseDeferralDepth != 0) pendingReleases.Add(carrierId);
                else ids.Release(InstanceDomain, carrierId, instanceAccess);
                return true;
            }
        }

        public bool IsCarrierValid(int carrierId)
        {
            lock (lockObject) return carrierTraits.ContainsKey(carrierId);
        }

        public int GetCarrierTypeId(int carrierId)
        {
            lock (lockObject) return carrierTraits.ContainsKey(carrierId) &&
                ids.TryGetTypeId(InstanceDomain, carrierId, out var typeId) ? typeId : 0;
        }

        public IEnumerable<int> GetCarriersByType(int typeId)
        {
            lock (lockObject)
            {
                return carriersByType.TryGetValue(typeId, out var carriers)
                    ? carriers.ToList()
                    : Enumerable.Empty<int>();
            }
        }

        public int GetCarrierCount(int typeId)
        {
            lock (lockObject)
            {
                return carriersByType.TryGetValue(typeId, out var carriers) ? carriers.Count : 0;
            }
        }

        public IEnumerable<int> GetAllCarriers()
        {
            lock (lockObject)
            {
                return carrierTraits.Keys.ToList();
            }
        }

        #endregion

        #region 特征管理

        public bool AddTrait<T>(int carrierId) where T : class, IDataTrait => AddTrait(carrierId, typeof(T));

        public bool AddTrait(int carrierId, Type traitType, string serializedData = null)
        {
            if (traitType == null || traitType.IsAbstract || !typeof(IDataTrait).IsAssignableFrom(traitType)) return false;
            lock (lockObject)
            {
                if (!carrierTraits.TryGetValue(carrierId, out var traits) || traits.ContainsKey(traitType)) return false;
                var trait = CreateTraitInstance(traitType);
                if (trait == null) return false;
                try
                {
                    if (serializedData != null) trait.FromJson(serializedData);
                    if (carrierTraits.TryGetValue(carrierId, out var current) && ReferenceEquals(current, traits) &&
                        AttachTrait(carrierId, traits, traitType, trait)) return true;
                }
                catch (Exception error)
                {
                    Debug.LogWarning($"Failed to initialize trait '{traitType.FullName}': {error.Message}");
                }
                DestroyTrait(trait);
                return false;
            }
        }

        private bool AttachTrait(int carrierId, Dictionary<Type, IDataTrait> traits, Type traitType, IDataTrait trait)
        {
            if (!traits.TryAdd(traitType, trait)) return false;
            if (!traitReverseIndex.TryGetValue(traitType, out var carriers))
                traitReverseIndex[traitType] = carriers = new HashSet<int>();
            carriers.Add(carrierId);
            return true;
        }

        public bool TryGetValue(int carrierId, Type traitType, string valueKey, out double value)
        {
            lock (lockObject)
            {
                value = default;
                return GetNumericTrait(carrierId, traitType)?.TryGetValue(valueKey, out value) == true;
            }
        }

        public bool ModifyValue(int carrierId, Type traitType, string valueKey, IReadOnlyList<CarrierModifier> modifiers)
        {
            lock (lockObject)
            {
                var trait = GetNumericTrait(carrierId, traitType);
                return trait != null && trait.TryGetValue(valueKey, out var current)
                    && CarrierMmc.TryEvaluate(current, modifiers, out var result) && trait.TrySetValue(valueKey, result);
            }
        }

        private ICarrierNumericTrait GetNumericTrait(int carrierId, Type traitType) =>
            traitType != null && carrierTraits.TryGetValue(carrierId, out var traits)
                && traits.TryGetValue(traitType, out var trait) ? trait as ICarrierNumericTrait : null;

        public bool RemoveTrait<T>(int carrierId) where T : class, IDataTrait
        {
            lock (lockObject)
            {
                if (!carrierTraits.TryGetValue(carrierId, out var traits))
                    return false;

                var traitType = typeof(T);

                if (traitReverseIndex.TryGetValue(traitType, out var carriers))
                    carriers.Remove(carrierId);

                if (!traits.Remove(traitType, out var trait)) return false;
                DestroyTrait(trait);
                return true;
            }
        }

        public T GetTrait<T>(int carrierId) where T : class, IDataTrait
        {
            lock (lockObject)
            {
                if (!carrierTraits.TryGetValue(carrierId, out var traits))
                    return null;

                var traitType = typeof(T);

                return traits.TryGetValue(traitType, out var trait)
                    ? CopyTrait(trait) as T
                    : null;
            }
        }

        public bool HasTrait<T>(int carrierId) where T : class, IDataTrait
        {
            lock (lockObject)
            {
                if (!carrierTraits.TryGetValue(carrierId, out var traits))
                    return false;

                return traits.ContainsKey(typeof(T));
            }
        }

        public IEnumerable<IDataTrait> GetAllTraits(int carrierId)
        {
            lock (lockObject)
            {
                return carrierTraits.TryGetValue(carrierId, out var traits)
                    ? traits.Values.Select(CopyTrait).ToList()
                    : Enumerable.Empty<IDataTrait>();
            }
        }

        public IEnumerable<Type> GetTraitTypes(int carrierId)
        {
            lock (lockObject)
            {
                return carrierTraits.TryGetValue(carrierId, out var traits)
                    ? traits.Keys.ToList()
                    : Enumerable.Empty<Type>();
            }
        }

        #endregion

        #region 查询功能

        public IEnumerable<int> FindCarriersWithTrait<T>() where T : class, IDataTrait
        {
            lock (lockObject)
            {
                var traitType = typeof(T);
                return traitReverseIndex.TryGetValue(traitType, out var carriers)
                    ? carriers.ToList()
                    : Enumerable.Empty<int>();
            }
        }

        public IEnumerable<int> FindCarriersWithTraits(params Type[] traitTypes)
        {
            if (traitTypes == null || traitTypes.Length == 0)
                return Enumerable.Empty<int>();

            lock (lockObject)
            {
                IEnumerable<int> result = null;
                foreach (var traitType in traitTypes)
                {
                    if (!traitReverseIndex.TryGetValue(traitType, out var carriers))
                        return Enumerable.Empty<int>();

                    if (result == null)
                        result = carriers;
                    else
                        result = result.Intersect(carriers);
                }

                return result?.ToList() ?? Enumerable.Empty<int>();
            }
        }

        #endregion

        #region 索引表管理

        public void RegisterIndex(ICarrierIndex index)
        {
            if (index == null || string.IsNullOrEmpty(index.Name))
            {
                Debug.LogWarning("[CarrierManager] RegisterIndex skipped: null index or empty name");
                return;
            }

            lock (lockObject)
            {
                if (disposed)
                {
                    Debug.LogWarning($"[CarrierManager] RegisterIndex skipped: manager disposed (table '{index.Name}')");
                    return;
                }

                if (indexesByTable.TryGetValue(index.Name, out var existing))
                {
                    if (ReferenceEquals(existing, index)) return;
                    Debug.LogWarning(
                        $"[CarrierManager] RegisterIndex skipped: table name '{index.Name}' already registered by {existing.GetType().Name}");
                    return;
                }

                indexesByTable[index.Name] = index;
            }

            if (index is ICarrierIndexOwner owned) owned.SetOwner(this);
        }

        public bool UnregisterIndex(string name)
        {
            lock (lockObject)
            {
                return indexesByTable.Remove(name);
            }
        }

        public ICarrierIndex GetIndex(string name)
        {
            lock (lockObject)
            {
                return indexesByTable.GetValueOrDefault(name);
            }
        }

        public bool TryGetIndex<TIndex>(string name, out TIndex index) where TIndex : class, ICarrierIndex
        {
            lock (lockObject)
            {
                if (indexesByTable.TryGetValue(name, out var v) && v is TIndex typed)
                {
                    index = typed;
                    return true;
                }

                index = null;
                return false;
            }
        }

        public IReadOnlyCollection<ICarrierIndex> GetAllIndexes()
        {
            lock (lockObject)
            {
                return indexesByTable.Values.ToArray();
            }
        }

        #endregion

        #region 序列化

        public string SerializeCarrier(int carrierId)
        {
            if (carrierId <= 0)
                return null;

            // Tag 从 Tag 服务读取，且必须在进入本类锁之前取完。
            var tags = TagService?.GetTags(carrierId)
                           .OrderBy(key => key, StringComparer.Ordinal)
                           .ToArray()
                       ?? Array.Empty<string>();

            lock (lockObject)
            {
                // 存在性检查放进锁内：锁外判活后并发销毁会让下面的索引抛 KeyNotFound。
                if (!carrierTraits.TryGetValue(carrierId, out var traits))
                    return null;

                var typeId = GetCarrierTypeId(carrierId);
                var typeKey = GetTypeName(typeId);
                if (string.IsNullOrEmpty(typeKey))
                {
                    Debug.LogWarning($"[Carrier] Cannot serialize {carrierId}: type key not found.");
                    return null;
                }

                var carrierData = new CarrierSerializationData
                {
                    typeKey = typeKey,
                    traits = traits.Values.Select(SerializeTrait).ToArray(),
                    tags = tags
                };

                return JsonUtility.ToJson(carrierData);
            }
        }

        public int DeserializeCarrier(string json)
        {
            try
            {
                var carrierData = JsonUtility.FromJson<CarrierSerializationData>(json);
                if (carrierData == null || string.IsNullOrEmpty(carrierData.typeKey))
                {
                    Debug.LogWarning("[Carrier] Deserialization rejected: missing typeKey.");
                    return 0;
                }

                var typeId = RegisterType(carrierData.typeKey);
                if (typeId == 0)
                {
                    Debug.LogWarning($"[Carrier] Unknown typeKey '{carrierData.typeKey}'.");
                    return 0;
                }

                // 用户回调可以销毁载体；恢复结束前不能把它的句柄分配给其他实例。
                BeginDeferredReleases();
                try { return RestoreCarrier(typeId, carrierData); }
                finally { EndDeferredReleases(); }
            }
            catch (Exception ex)
            {
                Debug.LogError($"Failed to deserialize carrier: {ex.Message}");
                return 0;
            }
        }

        private int RestoreCarrier(int typeId, CarrierSerializationData carrierData)
        {
            var carrierId = CreateCarrier(typeId);
            if (carrierId <= 0) return 0;

            Dictionary<Type, IDataTrait> traits;
            lock (lockObject)
            {
                if (!carrierTraits.TryGetValue(carrierId, out traits)) return 0;
                foreach (var traitData in carrierData.traits ?? Array.Empty<TraitSerializationData>())
                {
                    if (!IsRestoreTarget(carrierId, traits)) return 0;
                    var traitType = ResolveTraitType(traitData);
                    if (traitType == null || !typeof(IDataTrait).IsAssignableFrom(traitType))
                    {
                        Debug.LogWarning(
                            $"[Carrier] Unknown trait type '{traitData.typeName}' " +
                            $"when restoring {carrierId}, skipped");
                        continue;
                    }

                    var trait = CreateTraitInstance(traitType);
                    if (trait == null) continue;

                    var attached = false;
                    try
                    {
                        if (!IsRestoreTarget(carrierId, traits)) return 0;
                        try
                        {
                            trait.FromJson(traitData.data);
                        }
                        catch (Exception ex)
                        {
                            Debug.LogWarning(
                                $"[Carrier] Failed to restore trait '{traitType.Name}' " +
                                $"on {carrierId}: {ex.Message}");
                            continue;
                        }

                        if (!IsRestoreTarget(carrierId, traits)) return 0;
                        if (trait is IIdRefTrait idRefTrait && traitData.idRefs is { Length: > 0 })
                        {
                            var refs = ResolveSerializedRefs(traitData.idRefs);
                            try
                            {
                                idRefTrait.ApplyIdRefs(refs);
                            }
                            catch (Exception ex)
                            {
                                Debug.LogWarning(
                                    $"[Carrier] Failed to apply id refs to trait '{traitType.Name}' " +
                                    $"on {carrierId}: {ex.Message}");
                            }

                            if (!IsRestoreTarget(carrierId, traits)) return 0;
                        }

                        attached = AttachTrait(carrierId, traits, traitType, trait);
                    }
                    finally
                    {
                        if (!attached) DestroyTrait(trait);
                    }
                }

                if (!IsRestoreTarget(carrierId, traits)) return 0;
            }

            // 锁外恢复 Tag。反序列化路径不广播 TagAdded。
            if (carrierData.tags is { Length: > 0 })
                TagService?.RestoreTags(carrierId, carrierData.tags);

            lock (lockObject) return IsRestoreTarget(carrierId, traits) ? carrierId : 0;
        }

        private bool IsRestoreTarget(int carrierId, Dictionary<Type, IDataTrait> traits) =>
            carrierTraits.TryGetValue(carrierId, out var current) && ReferenceEquals(current, traits);

        private TraitSerializationData SerializeTrait(IDataTrait trait)
        {
            var data = new TraitSerializationData
            {
                typeName = trait.TraitTypeName,
                assemblyQualifiedName = trait.GetType().AssemblyQualifiedName
            };
            if (trait is not IIdRefTrait)
            {
                data.data = trait.ToJson();
                return data;
            }

            var copy = CopyTrait(trait);
            try
            {
                var refs = new List<IdRef>();
                ((IIdRefTrait)copy).CaptureIdRefs(refs);
                data.idRefs = BuildSerializedRefs(refs);
                data.data = copy.ToJson();
                return data;
            }
            finally { DestroyTrait(copy); }
        }

        private IdRefSerializationData[] BuildSerializedRefs(List<IdRef> refs)
        {
            if (refs.Count == 0)
                return null;

            var result = new IdRefSerializationData[refs.Count];
            for (var i = 0; i < refs.Count; i++)
            {
                var reference = refs[i];
                ids.TryGetKey(reference.Domain, reference.Id, out var key);

                if (string.IsNullOrEmpty(key))
                {
                    Debug.LogWarning(
                        $"[Carrier] Cannot resolve id ref '{reference.Domain}' #{reference.Id}; " +
                        "it will not survive a save/load round trip.");
                }

                result[i] = new IdRefSerializationData { domain = reference.Domain, key = key };
            }

            return result;
        }

        private List<IdRef> ResolveSerializedRefs(IdRefSerializationData[] serialized)
        {
            var refs = new List<IdRef>(serialized.Length);
            foreach (var item in serialized)
            {
                var id = 0;
                var resolved = !string.IsNullOrEmpty(item.domain)
                               && !string.IsNullOrEmpty(item.key)
                               && ids.TryGetId(item.domain, item.key, out id);

                if (!resolved)
                {
                    Debug.LogWarning(
                        $"[Carrier] Cannot resolve id ref key '{item.domain}:{item.key}'; " +
                        "the reference will be restored as 0.");
                    id = 0;
                }

                refs.Add(new IdRef { Domain = item.domain, Id = id, Key = item.key });
            }

            return refs;
        }

        private static Type ResolveTraitType(TraitSerializationData traitData)
        {
            if (!string.IsNullOrEmpty(traitData.assemblyQualifiedName))
            {
                var qualified = Type.GetType(traitData.assemblyQualifiedName, false);
                if (qualified != null) return qualified;
            }

            return TraitTypeRegistry.Resolve(traitData.typeName);
        }

        private static IDataTrait CopyTrait(IDataTrait trait)
        {
            var copy = CreateTraitInstance(trait.GetType());
            if (copy == null) throw new InvalidOperationException("Cannot copy carrier trait.");
            try
            {
                copy.FromJson(trait.ToJson());
                return copy;
            }
            catch
            {
                DestroyTrait(copy);
                throw;
            }
        }

        private static void DestroyTrait(IDataTrait trait)
        {
            if (trait is not ScriptableObject asset) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(asset);
            else UnityEngine.Object.DestroyImmediate(asset);
        }

        private static IDataTrait CreateTraitInstance(Type traitType)
        {
            try
            {
                return typeof(ScriptableObject).IsAssignableFrom(traitType)
                    ? ScriptableObject.CreateInstance(traitType) as IDataTrait
                    : Activator.CreateInstance(traitType) as IDataTrait;
            }
            catch (MissingMethodException)
            {
#pragma warning disable 0618
                return System.Runtime.Serialization.FormatterServices.GetUninitializedObject(traitType) as IDataTrait;
#pragma warning restore 0618
            }
            catch (Exception ex)
            {
                Debug.LogWarning(
                    $"[Carrier] Failed to instantiate trait type '{traitType.FullName}': {ex.Message}");
                return null;
            }
        }

        public void SaveToFile(string filePath)
        {
            try
            {
                var allCarriers = carrierTraits.Keys.Select(SerializeCarrier).ToArray();
                var saveData = new CarrierManagerSaveData { carriers = allCarriers };
                var json = JsonUtility.ToJson(saveData, true);
                File.WriteAllText(filePath, json);
                Debug.Log($"Saved {allCarriers.Length} carriers to {filePath}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"Failed to save carriers to file: {ex.Message}");
            }
        }

        public void LoadFromFile(string filePath)
        {
            try
            {
                if (!File.Exists(filePath))
                {
                    Debug.LogWarning($"Save file not found: {filePath}");
                    return;
                }

                var json = File.ReadAllText(filePath);
                var saveData = JsonUtility.FromJson<CarrierManagerSaveData>(json);

                foreach (var carrierJson in saveData.carriers) DeserializeCarrier(carrierJson);

                Debug.Log($"Loaded {saveData.carriers.Length} carriers from {filePath}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"Failed to load carriers from file: {ex.Message}");
            }
        }

        #endregion

        #region 统计信息

        public int TotalCarrierCount
        {
            get
            {
                lock (lockObject)
                {
                    return carrierTraits.Count;
                }
            }
        }

        public int TotalTraitCount
        {
            get
            {
                lock (lockObject)
                {
                    return carrierTraits.Values.Sum(traits => traits.Count);
                }
            }
        }

        #endregion
    }

    #region 序列化数据结构

    [Serializable]
    public class TraitSerializationData
    {
        /// <summary>短名，兼容旧存档。</summary>
        public string typeName;

        /// <summary>程序集限定名，新存档优先使用；旧存档缺此字段时为 null。</summary>
        public string assemblyQualifiedName;

        public string data;

        /// <summary>
        ///     Trait 内运行时 id 引用对应的稳定 key。旧存档缺此字段时为 null。
        /// </summary>
        public IdRefSerializationData[] idRefs;
    }

    /// <summary>Trait 内一处 id 引用的存档形态：只写域名与稳定 key。</summary>
    [Serializable]
    public class IdRefSerializationData
    {
        public string domain;
        public string key;
    }

    [Serializable]
    public class CarrierSerializationData
    {
        /// <summary>稳定的类型键；读档时据此重建类型 id。</summary>
        public string typeKey;

        public TraitSerializationData[] traits;

        /// <summary>归一化后的 Tag 键，按序写入以保证确定性。</summary>
        public string[] tags;
    }

    [Serializable]
    public class CarrierManagerSaveData
    {
        public string[] carriers;
    }

    #endregion
}
