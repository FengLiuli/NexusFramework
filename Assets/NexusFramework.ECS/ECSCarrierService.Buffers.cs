using System;
using System.Collections.Generic;
using NexusFramework.DataCarrier;
using Unity.Entities;

namespace NexusFramework.ECS
{
    public sealed partial class ECSCarrierService
    {
        private readonly Dictionary<Type, BufferTraitDefinition> mBufferTraits = new();
        private readonly Dictionary<Type, BufferTraitDefinition> mBufferElements = new();

        private sealed class BufferTraitDefinition
        {
            internal readonly ComponentType Component;
            internal readonly Func<EntityManager, Entity, IDataTrait> Project;
            // 同型缓冲可能属于其他系统。这里只登记 AddTrait 成功取得的根，内容始终在根的 DynamicBuffer 上。
            internal readonly HashSet<Entity> Mounts = new();

            internal BufferTraitDefinition(ComponentType component, Func<EntityManager, Entity, IDataTrait> project) =>
                (Component, Project) = (component, project);

            internal bool IsMounted(EntityManager entities, Entity entity) =>
                Mounts.Contains(entity) && entities.HasComponent(entity, Component);
        }

        /// <summary>
        /// 在本 World 创建后、首次开帧前登记缓冲与快照投影。每个 Trait 和元素类型各占一个登记位。
        /// 投影接收缓冲副本，须返回登记类型的实例。该类型需有无参构造并支持快照序列化。
        /// </summary>
        public bool RegisterBufferTrait<TTrait, TElement>(Func<IReadOnlyList<TElement>, TTrait> project)
            where TTrait : class, IDataTrait where TElement : unmanaged, IBufferElementData
        {
            var trait = typeof(TTrait);
            var element = typeof(TElement);
            if (!Runtime.CanRegisterBufferTrait(this, element) || project == null || mTraitAttributeSets.ContainsKey(trait) ||
                mBufferTraits.ContainsKey(trait) || mBufferElements.ContainsKey(element) ||
                !CanConstructProjection(trait) || typeof(UnityEngine.Object).IsAssignableFrom(trait) ||
                !IsSupportedBufferElement<TElement>()) return false;

            var definition = new BufferTraitDefinition(ComponentType.ReadWrite<TElement>(),
                (entities, entity) => project(Array.AsReadOnly(CopyBuffer<TElement>(entities, entity))));
            mBufferTraits.Add(trait, definition);
            mBufferElements.Add(element, definition);
            return true;
        }

        // 扩展也可能晚于项目缓冲安装。两种装配顺序都保留扩展程序集自己的缓冲。
        internal bool HasBufferElementFrom(System.Reflection.Assembly assembly)
        {
            foreach (var element in mBufferElements.Keys)
                if (element.Assembly == assembly) return true;
            return false;
        }

        private static bool IsSupportedBufferElement<TElement>() where TElement : unmanaged, IBufferElementData
        {
            var assembly = typeof(TElement).Assembly;
            if (assembly == typeof(ECSCarrierService).Assembly || assembly == typeof(IBufferElementData).Assembly) return false;

            // 未向 Entities 登记的封闭泛型等类型不能挂载。
            TypeIndex index;
            try { index = TypeManager.GetTypeIndex<TElement>(); }
            catch (ArgumentException) { return false; }

            // 挂载只有存在、移除两态。根销毁时不另行清理元素、管理启用位或引用计数。
            if (!index.IsBuffer || index.IsCleanupComponent || index.IsEnableable || index.IsRefCounted) return false;
            // 按值复制不应带出 Entity、原生存储或可变对象引用。
            if (index.HasEntityReferences || index.HasNativeContainer || !index.IsChunkSerializable) return false;
            ref readonly var info = ref TypeManager.GetTypeInfo(index);
            return !info.HasBlobAssetRefs && !info.HasUnityObjectRefs;
        }

        private bool AttachStoredBuffer(int id, BufferTraitDefinition definition)
        {
            if (!Runtime.CanMutate || !TryGetStoredEntity(id, out var entity) ||
                !Runtime.Entities.AddComponent(entity, definition.Component)) return false;
            definition.Mounts.Add(entity);
            return true;
        }

        private bool RemoveStoredBuffer(int id, BufferTraitDefinition definition)
        {
            if (!Runtime.CanMutate || !TryGetStoredEntity(id, out var entity) || !definition.Mounts.Contains(entity) ||
                !Runtime.Entities.RemoveComponent(entity, definition.Component)) return false;
            definition.Mounts.Remove(entity);
            return true;
        }

        internal int[] GetStoredBufferCarrierIds<TElement>() where TElement : unmanaged, IBufferElementData
        {
            if (!Runtime.CanAccessSystemBuffers || !mBufferElements.TryGetValue(typeof(TElement), out var definition) ||
                definition.Mounts.Count == 0) return Array.Empty<int>();
            var entities = Runtime.Entities;
            var ids = new int[definition.Mounts.Count];
            var count = 0;
            foreach (var entity in definition.Mounts)
                if (entities.HasBuffer<TElement>(entity)) ids[count++] = entities.GetComponentData<CarrierRoot>(entity).Id;
            if (count != ids.Length) Array.Resize(ref ids, count);
            return ids;
        }

        private bool TryBindBuffer<TElement>(int id, out Entity entity) where TElement : unmanaged, IBufferElementData
        {
            entity = Entity.Null;
            return Runtime.CanAccessSystemBuffers && mBufferElements.TryGetValue(typeof(TElement), out var definition) &&
                TryGetStoredEntity(id, out entity) && definition.IsMounted(Runtime.Entities, entity);
        }

        private static TElement[] CopyBuffer<TElement>(EntityManager entities, Entity entity)
            where TElement : unmanaged, IBufferElementData =>
            entities.GetBuffer<TElement>(entity, isReadOnly: true).AsNativeArray().ToArray();

        internal bool TryReadStoredBuffer<TElement>(int id, out TElement[] items) where TElement : unmanaged, IBufferElementData
        {
            items = Array.Empty<TElement>();
            if (!TryBindBuffer<TElement>(id, out var entity)) return false;
            items = CopyBuffer<TElement>(Runtime.Entities, entity);
            return true;
        }

        internal bool TryWriteStoredBuffer<TElement>(int id, TElement[] items) where TElement : unmanaged, IBufferElementData
        {
            if (items == null || !TryBindBuffer<TElement>(id, out var entity)) return false;
            var buffer = Runtime.Entities.GetBuffer<TElement>(entity);
            if (items.Length == 0) buffer.Clear();
            else buffer.CopyFrom(items);
            return true;
        }
    }
}
