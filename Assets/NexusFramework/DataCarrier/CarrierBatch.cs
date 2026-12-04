using System;
using System.Collections.Generic;

namespace NexusFramework.DataCarrier
{
    public enum CarrierReadMode
    {
        Realtime,
        Snapshot
    }

    public partial interface ICarrier : ICarrierBatch
    {
        CarrierReadMode ReadMode { get; }

        /// <summary>实时模式读取当前值；快照模式只读取上一帧已发布的值。</summary>
        bool TryGetValue(int carrierId, Type traitType, string valueKey, out double value);

        /// <summary>实时模式返回写入结果；快照模式返回是否已受理，不代表已生效。</summary>
        bool ModifyValue(int carrierId, Type traitType, string valueKey, IReadOnlyList<CarrierModifier> modifiers);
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

    public enum CarrierOperationKind
    {
        CreateCarrier,
        AddTrait,
        ModifyValue,
        AddTag,
        DestroyCarrier
    }

    /// <summary>不可变的写入请求，可安全保留至执行帧。</summary>
    public sealed class CarrierOperation
    {
        private CarrierOperation(CarrierOperationKind kind, CarrierTarget target, string key = null,
            Type traitType = null, IReadOnlyList<CarrierModifier> modifiers = null)
        {
            Kind = kind;
            Target = target;
            Key = key;
            TraitType = traitType;
            if (modifiers != null)
            {
                var copy = new CarrierModifier[modifiers.Count];
                for (var i = 0; i < copy.Length; i++)
                    copy[i] = modifiers[i];
                Modifiers = Array.AsReadOnly(copy);
            }
        }

        public CarrierOperationKind Kind { get; }
        public CarrierTarget Target { get; }
        /// <summary>按操作类型保存载体类型键、Trait 创建描述、数值键或 Tag 键。</summary>
        public string Key { get; }
        public Type TraitType { get; }
        public IReadOnlyList<CarrierModifier> Modifiers { get; }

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

    public readonly struct CarrierOperationResult
    {
        internal CarrierOperationResult(int carrierId)
        {
            CarrierId = carrierId;
        }

        public bool Success => CarrierId > 0;
        /// <summary>成功操作的运行时载体句柄；失败为 0。</summary>
        public int CarrierId { get; }
    }

    public sealed class CarrierBatchResult
    {
        private CarrierBatchResult(CarrierBatchState state, int operationCount, IReadOnlyList<CarrierOperationResult> results)
        {
            State = state;
            OperationCount = operationCount;
            Results = results;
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

    /// <summary>只执行，不负责受理、快照发布或事件；后端负责自身的可见性和通知。</summary>
    public static class CarrierBatchExecutor
    {
        /// <summary>
        ///     依次执行创建、挂载 Trait、改值、加 Tag、销毁；同类型保持输入顺序。
        ///     快照调用方汇总同帧提交并启用合并，同一已解析数值目标只调用一次 MMC 写入。
        /// </summary>
        public static CarrierBatchResult Execute(IReadOnlyList<CarrierOperation> operations,
            Func<string, int> createCarrier, Func<int, Type, string, bool> addTrait,
            Func<int, Type, string, IReadOnlyList<CarrierModifier>, bool> modifyValue,
            Func<int, string, bool> addTag, Func<int, bool> destroyCarrier, bool combineValueWrites = false)
        {
            if (operations == null)
                return CarrierBatchResult.Rejected;

            var inputs = new CarrierOperation[operations.Count];
            var results = new CarrierOperationResult[inputs.Length];
            var references = new Dictionary<CarrierPendingReference, int>();
            var duplicateReferences = new HashSet<CarrierPendingReference>();
            for (var i = 0; i < inputs.Length; i++)
            {
                var operation = inputs[i] = operations[i];
                if (operation?.Kind == CarrierOperationKind.CreateCarrier &&
                    operation.Target.PendingReference is CarrierPendingReference reference)
                {
                    if (!references.TryAdd(reference, 0))
                        duplicateReferences.Add(reference);
                }
            }

            var writesByTarget = combineValueWrites
                ? new Dictionary<(int, Type, string), ValueWrite>()
                : null;
            var orderedWrites = combineValueWrites ? new List<ValueWrite>() : null;

            for (var phase = (int)CarrierOperationKind.CreateCarrier; phase <= (int)CarrierOperationKind.DestroyCarrier; phase++)
            {
                var kind = (CarrierOperationKind)phase;
                for (var i = 0; i < inputs.Length; i++)
                {
                    var operation = inputs[i];
                    if (operation == null || operation.Kind != kind)
                        continue;

                    var reference = operation.Target.PendingReference;
                    if (kind == CarrierOperationKind.CreateCarrier)
                    {
                        // 同一个引用多次创建存在歧义，不允许写入解析到其中任一实体。
                        if (string.IsNullOrWhiteSpace(operation.Key) ||
                            (reference != null && duplicateReferences.Contains(reference)))
                            continue;

                        var createdId = createCarrier?.Invoke(operation.Key) ?? 0;
                        if (createdId <= 0)
                            continue;

                        if (reference != null)
                            references[reference] = createdId;
                        results[i] = new CarrierOperationResult(createdId);
                        continue;
                    }

                    var carrierId = operation.Target.CarrierId;
                    if (reference != null)
                        references.TryGetValue(reference, out carrierId);
                    if (carrierId <= 0 ||
                        ((kind == CarrierOperationKind.AddTrait || kind == CarrierOperationKind.ModifyValue) && operation.TraitType == null) ||
                        ((kind == CarrierOperationKind.ModifyValue || kind == CarrierOperationKind.AddTag) && string.IsNullOrWhiteSpace(operation.Key)))
                        continue;

                    if (kind == CarrierOperationKind.ModifyValue && combineValueWrites)
                    {
                        var key = (carrierId, operation.TraitType, operation.Key);
                        if (!writesByTarget.TryGetValue(key, out var write))
                        {
                            write = new ValueWrite(carrierId, operation.TraitType, operation.Key);
                            writesByTarget.Add(key, write);
                            orderedWrites.Add(write);
                        }
                        write.Add(i, operation.Modifiers);
                        continue;
                    }

                    var success = kind switch
                    {
                        CarrierOperationKind.AddTrait => addTrait?.Invoke(carrierId, operation.TraitType, operation.Key),
                        CarrierOperationKind.ModifyValue => modifyValue?.Invoke(carrierId, operation.TraitType, operation.Key, operation.Modifiers),
                        CarrierOperationKind.AddTag => addTag?.Invoke(carrierId, operation.Key),
                        CarrierOperationKind.DestroyCarrier => destroyCarrier?.Invoke(carrierId),
                        _ => false
                    };
                    if (success == true)
                        results[i] = new CarrierOperationResult(carrierId);
                }

                if (kind == CarrierOperationKind.ModifyValue && combineValueWrites)
                    foreach (var write in orderedWrites)
                        write.Apply(modifyValue, results);
            }

            return CarrierBatchResult.Executed(results);
        }

        private sealed class ValueWrite
        {
            private readonly int mCarrierId;
            private readonly Type mTraitType;
            private readonly string mKey;
            private readonly List<int> mIndices = new();
            private readonly List<CarrierModifier> mModifiers = new();
            private bool mInvalid;

            public ValueWrite(int carrierId, Type traitType, string key)
            {
                mCarrierId = carrierId;
                mTraitType = traitType;
                mKey = key;
            }

            public void Add(int index, IReadOnlyList<CarrierModifier> modifiers)
            {
                mIndices.Add(index);
                if (modifiers == null)
                    mInvalid = true;
                else
                    mModifiers.AddRange(modifiers);
            }

            public void Apply(Func<int, Type, string, IReadOnlyList<CarrierModifier>, bool> modifyValue,
                CarrierOperationResult[] results)
            {
                if (mInvalid || modifyValue?.Invoke(mCarrierId, mTraitType, mKey, mModifiers.AsReadOnly()) != true)
                    return;

                foreach (var index in mIndices)
                    results[index] = new CarrierOperationResult(mCarrierId);
            }
        }
    }
}
