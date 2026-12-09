using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NexusFramework
{
    /// <summary>
    ///     架构工厂管理器
    /// </summary>
    public static class ArchitectureFactory
    {
        #region 架构ID分配器

        // 架构ID为 byte，最多 256 个架构；与运行时实例 id 无关（实例 id 由各架构的 IdRegistry 发放）。
        private const int MaxArchitectureId = 256;

        // 每个ID的占用位图。被架构实例占用或作为固定ID显式分配即为 true。
        private static readonly bool[] mIdOccupied = new bool[MaxArchitectureId];

        /// <summary>
        ///     显式登记一个固定/保留的架构ID，使其不参与动态分配。
        ///     适用于 Game/Session 等常驻框架——它们的ID必须稳定（如 UI 层硬编码 GetArchitecture(0)）。
        /// </summary>
        public static void ReserveId(byte id)
        {
            if (mIdOccupied[id])
            {
                Debug.LogWarning($"[ArchitectureFactory] 架构ID {id} 被重复保留");
                return;
            }
            mIdOccupied[id] = true;
        }

        /// <summary>
        ///     释放显式保留的架构ID，使其重新可被动态分配。
        /// </summary>
        public static void ReleaseId(byte id)
        {
            if (mCreatingIds.Contains(id) || ArchitectureInstances.ContainsKey(id) || mFailedCreations.ContainsKey(id))
                return;
            mIdOccupied[id] = false;
        }

        /// <summary>
        ///     该ID当前是否已被占用（实例占用或显式保留）。
        /// </summary>
        public static bool IsIdOccupied(byte id)
        {
            return mIdOccupied[id];
        }

        /// <summary>
        ///     分配一个可用的架构ID——从1起寻找首个空闲位（0 保留给常驻框架的固定ID）。
        ///     池耗尽（256个全占用）时返回 false。
        ///     注意：架构ID为 byte，动态分配的架构数量不得超过256。
        /// </summary>
        public static bool TryAllocateId(out byte id)
        {
            for (var i = 1; i < MaxArchitectureId; i++)
            {
                if (mIdOccupied[i]) continue;
                mIdOccupied[i] = true;
                id = (byte)i;
                return true;
            }

            id = 0;
            Debug.LogError($"[ArchitectureFactory] 架构ID池已耗尽（上限 {MaxArchitectureId}）——无法分配新架构");
            return false;
        }

        #endregion

        #region 架构注册表

        private static readonly Dictionary<string, Type> AllArchitectureTypes = new();

        // 创建中的 ID 不进入实例表；回滚失败的 ID 继续隔离，也不对外发布实例。
        private static readonly HashSet<byte> mCreatingIds = new();
        private static readonly Dictionary<byte, Exception> mFailedCreations = new();
        private static readonly HashSet<byte> mDestroyingIds = new();
        private static bool mResetting;

        // 架构实例管理
        private static readonly Dictionary<byte, IArchitecture> ArchitectureInstances = new();

        #endregion

        #region 架构类型注册

        /// <summary>
        ///     注册架构类型
        /// </summary>
        public static void RegisterArchitecture<T>(string typeName) where T : IArchitecture
        {
            AllArchitectureTypes[typeName] = typeof(T);
            Debug.Log($"Registered Frame architecture: {typeName} -> {typeof(T).Name}");
        }

        #endregion

        #region 通用架构获取

        /// <summary>
        ///     获取架构实例（通用方法）
        /// </summary>
        public static T GetArchitecture<T>() where T : class, IArchitecture
        {
            // 查找已创建的实例
            foreach (var instance in ArchitectureInstances.Values)
                if (instance is T targetInstance)
                    return targetInstance;

            return null;
        }

        /// <summary>
        ///     获取指定ID的架构实例
        /// </summary>
        public static IArchitecture GetArchitecture(byte instanceId)
        {
            ArchitectureInstances.TryGetValue(instanceId, out var architecture);
            return architecture;
        }

        #endregion

        #region 架构实例创建

        /// <summary>
        ///     创建架构实例。
        ///     instanceId 为 null 时从动态池自动分配一个空闲ID（不占用0——0默认作为常驻框架的固定ID）；
        ///     传入显式 instanceId 时以该固定ID创建。若ID已被占用则拒绝创建，避免静默覆盖。
        /// </summary>
        public static IArchitecture CreateArchitecture(string typeName = "Default", byte? instanceId = null)
        {
            if (mResetting)
            {
                Debug.LogError("Cannot create an architecture while the factory is resetting.");
                return null;
            }

            if (!AllArchitectureTypes.TryGetValue(typeName, out var architectureType))
            {
                Debug.LogError($"Frame architecture type '{typeName}' not registered");
                return null;
            }

            if (instanceId.HasValue)
            {
                var fixedId = instanceId.Value;
                if (mIdOccupied[fixedId])
                {
                    Debug.LogError($"[ArchitectureFactory] 架构ID {fixedId} 已被占用，拒绝创建 '{typeName}'");
                    return null;
                }

                mIdOccupied[fixedId] = true;
                return CreateArchitectureInstance(architectureType, typeName, fixedId);
            }

            if (!TryAllocateId(out var newId)) return null;
            return CreateArchitectureInstance(architectureType, typeName, newId);
        }

        /// <summary>
        ///     通用架构创建方法 - 支持自定义ID生成。
        ///     只有清理成功的创建失败才可归还 ID。
        /// </summary>
        private static IArchitecture CreateArchitectureInstance(Type architectureType, string typeName, byte instanceId)
        {
            IArchitecture instance = null;
            mCreatingIds.Add(instanceId);
            try
            {
                instance = (IArchitecture)Activator.CreateInstance(architectureType, instanceId);
                instance.Initialize();
                ArchitectureInstances.Add(instanceId, instance);
            }
            catch (Exception ex)
            {
                if (instance is Architecture { CleanupError: not null } failed)
                    mFailedCreations.Add(instanceId, failed.CleanupError);
                Debug.LogError($"Failed to create IArchitecture '{typeName}': {ex.Message}");
                return null;
            }
            finally
            {
                mCreatingIds.Remove(instanceId);
                ReleaseId(instanceId);
            }

            Debug.Log($"Created architecture instance: {instanceId}");
            return instance;
        }

        #endregion

        #region 架构实例管理

        /// <summary>
        ///     获取架构实例
        /// </summary>
        public static T GetArchitecture<T>(byte architectureId) where T : class, IArchitecture
        {
            if (ArchitectureInstances.TryGetValue(architectureId, out var instance)) return instance as T;
            return null;
        }

        /// <summary>
        ///     销毁架构实例并归还其ID。
        ///     顺序严格为：Shutdown（销毁Carrier/释放ECS资源）→ 移出注册表 → 最后归还ID。
        ///     必须先完成 Shutdown，否则该ID被立即复用时会与尚存活的旧Carrier撞号。
        /// </summary>
        public static bool DestroyArchitecture(byte architectureId) => !mResetting && DestroyInstance(architectureId);

        public static ShutdownRequest RequestDestroyArchitecture(byte architectureId)
        {
            if (mResetting || mDestroyingIds.Contains(architectureId) ||
                !ArchitectureInstances.TryGetValue(architectureId, out var instance) ||
                instance is not IArchitectureLifecycleCoordinator coordinator) return ShutdownRequest.Rejected;
            return coordinator.RequestShutdown(() => FinishDestroy(architectureId, instance));
        }

        private static bool DestroyInstance(byte architectureId)
        {
            if (!ArchitectureInstances.TryGetValue(architectureId, out var instance) ||
                instance is Architecture { IsTransitioning: true } ||
                instance is IArchitectureLifecycleCoordinator { HasProtectedExecution: true } || !mDestroyingIds.Add(architectureId))
                return false;

            try
            {
                instance.Shutdown();
                return FinishDestroy(architectureId, instance);
            }
            finally { mDestroyingIds.Remove(architectureId); }
        }

        private static bool FinishDestroy(byte architectureId, IArchitecture instance)
        {
            if (instance.State != ArchitectureState.Shutdown ||
                !ArchitectureInstances.TryGetValue(architectureId, out var registered) ||
                !ReferenceEquals(instance, registered)) return false;
            ArchitectureInstances.Remove(architectureId);
            mIdOccupied[architectureId] = false;
            Debug.Log($"Destroyed architecture instance: {architectureId}");
            return true;
        }

        /// <summary>
        ///     获取所有架构实例
        /// </summary>
        public static IEnumerable<IArchitecture> GetAllArchitectures()
        {
            return ArchitectureInstances.Values.ToList();
        }

        /// <summary>
        ///     获取指定类型的所有架构实例
        /// </summary>
        public static IEnumerable<T> GetArchitecturesByType<T>() where T : class, IArchitecture
        {
            return ArchitectureInstances.Values.OfType<T>().ToList();
        }

        #endregion

        #region 架构类型查询

        /// <summary>
        ///     获取已注册的架构类型
        /// </summary>
        public static IEnumerable<string> GetRegisteredFrameTypes()
        {
            return AllArchitectureTypes.Keys.ToList();
        }

        /// <summary>
        ///     检查架构类型是否已注册
        /// </summary>
        public static bool IsFrameTypeRegistered(string typeName)
        {
            return AllArchitectureTypes.ContainsKey(typeName);
        }
        
        #endregion

        #region 清理和重置
        
        /// <summary>
        ///     重置工厂，保留清理失败的 ID 并汇报失败；其他实例仍会关闭。
        /// </summary>
        public static void Reset()
        {
            if (mResetting || mCreatingIds.Count != 0 || mDestroyingIds.Count != 0 ||
                ArchitectureInstances.Values.Any(instance => instance is Architecture { IsTransitioning: true } ||
                    instance is IArchitectureLifecycleCoordinator { HasProtectedExecution: true }))
                throw new InvalidOperationException("Cannot reset the factory during an architecture transition.");

            mResetting = true;
            try
            {
                var errors = new List<Exception>(mFailedCreations.Values);
                foreach (var id in ArchitectureInstances.Keys.ToArray())
                {
                    try
                    {
                        if (!DestroyInstance(id))
                            errors.Add(new InvalidOperationException($"Architecture {id} did not shut down."));
                    }
                    catch (Exception error) { errors.Add(error); }
                }

                AllArchitectureTypes.Clear();
                for (var id = 0; id < MaxArchitectureId; id++) ReleaseId((byte)id);

                if (errors.Count != 0) throw new AggregateException("Architecture factory reset failed.", errors);
                Debug.Log("Reset ArchitectureFactory");
            }
            finally { mResetting = false; }
        }

        #endregion
    }

    
}