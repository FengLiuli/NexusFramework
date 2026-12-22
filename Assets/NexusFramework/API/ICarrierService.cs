using System.Collections.Generic;
using System;

namespace NexusFramework.DataCarrier
{
    /// <summary>
    ///     载体管理器接口
    /// </summary>
    public interface ICarrierService : IService, ICarrier { }

    public interface ICarrier : ICarrierBatch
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

        CarrierReadMode ReadMode { get; }

        /// <summary>实时模式读取当前值；快照模式只读取上一帧已发布的值。</summary>
        bool TryGetValue(int carrierId, Type traitType, string valueKey, out double value);

        /// <summary>实时模式返回写入结果；快照模式返回是否已受理，不代表已生效。</summary>
        bool ModifyValue(int carrierId, Type traitType, string valueKey, IReadOnlyList<CarrierModifier> modifiers);
    }

    #region 批次契约

    public enum CarrierReadMode
    {
        Realtime,
        Snapshot
    }

    public interface ICarrierBatch
    {
        /// <summary>
        ///     实时模式在返回前执行；快照模式受理后，本帧仍只读旧快照。
        ///     批次不是事务：单项失败不会撤销其他成功操作。
        /// </summary>
        CarrierBatchResult Submit(IReadOnlyList<CarrierOperation> operations);
    }

    /// <summary>
    ///     一次待创建操作的引用，以对象身份区分，不是载体 ID，不能用于查询。
    ///     只在同一次执行中解析（实时的一次提交，或快照的一帧）。
    /// </summary>
    public sealed class CarrierPendingReference { }

    /// <summary>写入目标：已有句柄或本次执行中的待创建引用。</summary>
    public readonly struct CarrierTarget
    {
        private CarrierTarget(int carrierId, CarrierPendingReference pendingReference)
        {
            CarrierId = carrierId;
            PendingReference = pendingReference;
        }

        public int CarrierId { get; }
        public CarrierPendingReference PendingReference { get; }

        public static implicit operator CarrierTarget(int carrierId) => new(carrierId, null);
        public static implicit operator CarrierTarget(CarrierPendingReference reference) => new(0, reference);
    }

    public interface ICarrierBatchCapabilities
    {
        bool Supports(CarrierOperationKind kind);
    }

    public enum CarrierOperationKind
    {
        CreateCarrier,
        AddTrait,
        ModifyValue,
        AddTag,
        DestroyCarrier,
        RemoveTrait,
        RemoveTag,
        AddSourcedTag,
        RemoveSourcedTag,
        EvaluateRule,
        ModifyValuesAtomically
    }

    public readonly struct CarrierField : IEquatable<CarrierField>
    {
        public bool Equals(CarrierField other) => Target.CarrierId == other.Target.CarrierId &&
            ReferenceEquals(Target.PendingReference, other.Target.PendingReference) && TraitType == other.TraitType && Key == other.Key;
        public override bool Equals(object obj) => obj is CarrierField other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Target.CarrierId, Target.PendingReference, TraitType, Key);

        public CarrierField(CarrierTarget target, Type traitType, string key) =>
            (Target, TraitType, Key) = (target, traitType, key);

        public CarrierTarget Target { get; }
        public Type TraitType { get; }
        public string Key { get; }
    }

    public enum NumericRefresh { Capture, Dynamic, Automatic }
    public enum NumericValueKind { Base, Current }

    /// <summary>贡献幅值为所读字段乘以修改项中的倍率；不提供输入时使用固定幅值。</summary>
    public readonly struct NumericInput
    {
        public CarrierField Field { get; }
        public NumericValueKind Kind { get; }
        public NumericRefresh Refresh { get; }

        public NumericInput(CarrierField field, NumericValueKind kind, NumericRefresh refresh) =>
            (Field, Kind, Refresh) = (field, kind, refresh);

        internal double Read(NumericData value) => Kind == NumericValueKind.Base ? value.BaseValue : value.CurrentValue;
    }

    /// <summary>持续贡献按目标字段和完整来源键区分，不增加必需服务。</summary>
    public interface ICarrierNumerics
    {
        bool TryGetNumeric(CarrierField field, out NumericData value);
        bool AddContribution(CarrierField field, string source, CarrierModifier modifier, NumericInput? input = null);
        bool SetContributionActive(CarrierField field, string source, bool active);
        bool RemoveContribution(CarrierField field, string source);
        bool Recalculate(CarrierField field);
    }

    public sealed class CarrierValueWrite
    {
        public CarrierValueWrite(CarrierField field, IReadOnlyList<CarrierModifier> modifiers)
        {
            Field = field;
            Modifiers = CarrierOperation.Freeze(modifiers);
        }

        public CarrierField Field { get; }
        public IReadOnlyList<CarrierModifier> Modifiers { get; }
    }

    /// <summary>不可变的写入请求，可安全保留至执行帧。</summary>
    public sealed class CarrierOperation
    {
        private CarrierOperation(CarrierOperationKind kind, CarrierTarget target, string key = null,
            Type traitType = null, IReadOnlyList<CarrierModifier> modifiers = null, Guid source = default,
            string rule = null, double parameter = default, IReadOnlyList<CarrierField> reads = null,
            IReadOnlyList<CarrierValueWrite> writes = null)
        {
            Kind = kind;
            Target = target;
            Key = key;
            TraitType = traitType;
            Modifiers = Freeze(modifiers);
            Source = source;
            Rule = rule;
            Parameter = parameter;
            Reads = Freeze(reads) ?? Array.Empty<CarrierField>();
            Writes = Freeze(writes) ?? Array.Empty<CarrierValueWrite>();
        }

        internal static IReadOnlyList<T> Freeze<T>(IReadOnlyList<T> items)
        {
            if (items == null) return null;
            var copy = new T[items.Count];
            for (var i = 0; i < copy.Length; i++) copy[i] = items[i];
            return Array.AsReadOnly(copy);
        }

        public CarrierOperationKind Kind { get; }
        public CarrierTarget Target { get; }
        /// <summary>按操作类型保存载体类型键、Trait 创建描述、数值键或 Tag 键。</summary>
        public string Key { get; }
        public Type TraitType { get; }
        public IReadOnlyList<CarrierModifier> Modifiers { get; }
        public Guid Source { get; }
        public string Rule { get; }
        public double Parameter { get; }
        public IReadOnlyList<CarrierField> Reads { get; }
        public IReadOnlyList<CarrierValueWrite> Writes { get; }

        public static CarrierOperation RemoveTrait(CarrierTarget target, Type traitType) =>
            new(CarrierOperationKind.RemoveTrait, target, traitType: traitType);
        public static CarrierOperation RemoveTag(CarrierTarget target, string key) => new(CarrierOperationKind.RemoveTag, target, key);
        public static CarrierOperation AddSourcedTag(CarrierTarget target, string key, Guid source) => new(CarrierOperationKind.AddSourcedTag, target, key, source: source);
        public static CarrierOperation RemoveSourcedTag(CarrierTarget target, string key, Guid source) => new(CarrierOperationKind.RemoveSourcedTag, target, key, source: source);
        public static CarrierOperation EvaluateRule(CarrierField field, string rule, double parameter, IReadOnlyList<CarrierField> reads) =>
            new(CarrierOperationKind.EvaluateRule, field.Target, field.Key, field.TraitType, rule: rule, parameter: parameter, reads: reads);
        public static CarrierOperation ModifyValuesAtomically(IReadOnlyList<CarrierValueWrite> writes) =>
            new(CarrierOperationKind.ModifyValuesAtomically, default, writes: writes);

        public static CarrierOperation CreateCarrier(string typeName, CarrierPendingReference reference = null) =>
            new(CarrierOperationKind.CreateCarrier, reference, typeName);

        public static CarrierOperation AddTrait(CarrierTarget target, Type traitType, string descriptor = null) =>
            new(CarrierOperationKind.AddTrait, target, descriptor, traitType);

        public static CarrierOperation ModifyValue(CarrierTarget target, Type traitType, string valueKey,
            IReadOnlyList<CarrierModifier> modifiers) =>
            new(CarrierOperationKind.ModifyValue, target, valueKey, traitType, modifiers);

        public static CarrierOperation AddTag(CarrierTarget target, string tagKey) =>
            new(CarrierOperationKind.AddTag, target, tagKey);

        public static CarrierOperation DestroyCarrier(CarrierTarget target) =>
            new(CarrierOperationKind.DestroyCarrier, target);
    }

    public enum CarrierBatchState
    {
        Rejected,
        Queued,
        Executed
    }

    public enum CarrierOperationStatus
    {
        ValidationFailed,
        Succeeded,
        Conflict,
        Superseded,
        Cancelled,
        PublicationFailed
    }

    public readonly struct CarrierOperationResult
    {
        internal CarrierOperationResult(int carrierId) : this(CarrierOperationStatus.Succeeded, carrierId) { }

        public CarrierOperationResult(CarrierOperationStatus status, int carrierId = 0)
        {
            Status = status;
            CarrierId = status == CarrierOperationStatus.Succeeded ? carrierId : 0;
        }

        public CarrierOperationStatus Status { get; }
        public bool Success => Status == CarrierOperationStatus.Succeeded;
        public int CarrierId { get; }
    }

    public sealed class CarrierBatchReceipt
    {
        private List<Action<CarrierBatchReceipt>> mListeners = new();
        private bool mCompleting;

        internal CarrierBatchReceipt(Guid architecture, long executionFrame, long sequence, int count) =>
            (Architecture, ExecutionFrame, Sequence, OperationCount) = (architecture, executionFrame, sequence, count);

        public Guid Architecture { get; }
        public long ExecutionFrame { get; }
        public long Sequence { get; }
        public int OperationCount { get; }
        public bool IsCompleted => Results != null;
        public IReadOnlyList<CarrierOperationResult> Results { get; private set; }
        public Exception Error { get; private set; }

        public bool TryRegisterCompletion(Action<CarrierBatchReceipt> listener)
        {
            if (listener == null) throw new ArgumentNullException(nameof(listener));
            if (mListeners == null) return false;
            mListeners.Add(listener);
            return true;
        }

        internal void Complete(IReadOnlyList<CarrierOperationResult> results, Exception error)
        {
            if (mCompleting || IsCompleted) throw new InvalidOperationException("The receipt is completing or already complete.");
            mCompleting = true;
            try
            {
                var frozen = CarrierOperation.Freeze(results);
                if (frozen == null || frozen.Count != OperationCount) throw new ArgumentException("Incorrect result count.", nameof(results));
                Error = error;
                Results = frozen;
            }
            finally { mCompleting = false; }
            var listeners = mListeners;
            mListeners = null;
            foreach (var listener in listeners)
                try { listener(this); }
                catch (Exception ex) { TypeEventService.ReportCallbackError("carrier batch completion", ex); }
        }
    }

    public sealed class CarrierBatchCompletion
    {
        private readonly CarrierBatchReceipt mReceipt;
        internal CarrierBatchCompletion(CarrierBatchReceipt receipt) => mReceipt = receipt;
        public void Complete(IReadOnlyList<CarrierOperationResult> results, Exception error = null) => mReceipt.Complete(results, error);
    }

    public sealed class CarrierBatchResult
    {
        private CarrierBatchResult(CarrierBatchState state, int operationCount, IReadOnlyList<CarrierOperationResult> results,
            CarrierBatchReceipt receipt = null)
        {
            State = state;
            OperationCount = operationCount;
            Results = results;
            Receipt = receipt;
        }

        public CarrierBatchReceipt Receipt { get; }

        public static CarrierBatchResult Queued(Guid architecture, long frame, long sequence, int operationCount,
            out CarrierBatchCompletion completion)
        {
            if (operationCount < 0) throw new ArgumentOutOfRangeException(nameof(operationCount));
            var receipt = new CarrierBatchReceipt(architecture, frame, sequence, operationCount);
            completion = new CarrierBatchCompletion(receipt);
            return new CarrierBatchResult(CarrierBatchState.Queued, operationCount, Array.Empty<CarrierOperationResult>(), receipt);
        }

        public CarrierBatchState State { get; }
        public int OperationCount { get; }
        /// <summary>仅在执行后有逐项结果，顺序对应原始提交，而不是执行顺序。</summary>
        public IReadOnlyList<CarrierOperationResult> Results { get; }

        public static CarrierBatchResult Rejected { get; } =
            new(CarrierBatchState.Rejected, 0, Array.Empty<CarrierOperationResult>());

        public static CarrierBatchResult Queued(int operationCount)
        {
            if (operationCount < 0)
                throw new ArgumentOutOfRangeException(nameof(operationCount));

            return new CarrierBatchResult(CarrierBatchState.Queued, operationCount, Array.Empty<CarrierOperationResult>());
        }

        internal static CarrierBatchResult Executed(CarrierOperationResult[] results) =>
            new(CarrierBatchState.Executed, results.Length, Array.AsReadOnly(results));
    }

    #endregion

    #region 生命周期事件

    /// <summary>
    ///     载体被销毁后广播。索引清理先于本事件完成，订阅者不会看到已销毁的载体。
    /// </summary>
    public struct CarrierDestroyedEvent
    {
        public int Carrier;
    }

    #endregion

    #region 回调契约

    /// <summary>
    ///     CarrierManager 对外发送事件的回调接口。
    ///     由 Architecture 在初始化时注入，避免 Manager 直接依赖事件系统。
    /// </summary>
    public interface ICarrierEventCallback
    {
        void OnTagAdded(int carrier, string key);

        void OnTagRemoved(int carrier, string key);

        /// <summary>
        ///     载体已被销毁且索引已清理。由 CarrierManager.DestroyCarrier 在锁外触发，
        ///     接收方负责清理自身持有的该载体相关状态。
        /// </summary>
        void OnCarrierDestroyed(int carrier);
    }

    #endregion
}
