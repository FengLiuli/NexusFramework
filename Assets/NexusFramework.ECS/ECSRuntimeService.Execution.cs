using System;
using System.Collections.Generic;
using NexusFramework.DataCarrier;
using Unity.Entities;
using Status = NexusFramework.DataCarrier.CarrierOperationStatus;
using NumericOperation = NexusFramework.ECS.ECSCarrierService.NumericOperation;
using BoundAttribute = NexusFramework.ECS.ECSCarrierService.BoundAttribute;

namespace NexusFramework.ECS
{
    public sealed partial class ECSRuntimeService
    {
        private HashSet<int> Execute(List<Submission> submissions)
        {
            var frame = mFrame - 1;
            var carriers = Carriers;
            var tags = Tags;
            var all = new List<Operation>();
            var extensionCommands = new List<Operation>();
            foreach (var submission in submissions)
                foreach (var operation in submission.Operations)
                    if (operation.Item != null) all.Add(operation);
                    else if (operation.Extension != null || operation.References != null) extensionCommands.Add(operation);
            var creations = new Dictionary<CarrierPendingReference, Creation>();
            var destroys = new Dictionary<int, Operation>();
            var dirty = new HashSet<int>();

            foreach (var op in all)
            {
                var target = op.Target;
                if (op.Item.Kind != CarrierOperationKind.CreateCarrier || !target.BelongsTo(mInstance, frame)) continue;
                if (creations.TryGetValue(target.Reference, out var previous)) previous.Duplicate = true;
                else creations.Add(target.Reference, new Creation(carriers.GetTypeId(op.Item.Key)));
            }

            foreach (var op in all)
            {
                if (op.Item.Kind != CarrierOperationKind.DestroyCarrier) continue;
                if (op.Target.Reference != null)
                {
                    if (!op.Target.BelongsTo(mInstance, frame) || !creations.TryGetValue(op.Target.Reference, out var creation) ||
                        creation.Duplicate || creation.Type == 0) continue;
                    if (creation.Cancelled) op.Set(Status.Conflict);
                    else { creation.Cancelled = true; op.Set(Status.Succeeded); }
                }
                else
                {
                    var result = ResolveExisting(op.Target);
                    if (result != Status.Succeeded) op.Set(result);
                    else if (!destroys.TryAdd(op.Target.Id, op)) op.Set(Status.Conflict);
                }
            }

            foreach (var op in all)
            {
                if (op.Item.Kind != CarrierOperationKind.CreateCarrier) continue;
                var target = op.Target;
                if (target.Reference == null)
                {
                    Create(op, carriers.GetTypeId(op.Item.Key));
                    continue;
                }
                if (!target.BelongsTo(mInstance, frame)) continue;
                var creation = creations[target.Reference];
                if (creation.Duplicate || creation.Type == 0) continue;
                if (creation.Cancelled) { op.Set(Status.Superseded); continue; }
                creation.Id = Create(op, creation.Type);
            }

            foreach (var op in all)
                if (op.Item.Kind == CarrierOperationKind.AddTrait)
                    ApplySingle(op, id => carriers.AttachBatchTrait(id, op.Item.TraitType, op.Item.Key));
            foreach (var op in all)
                if (op.Item.Kind == CarrierOperationKind.RemoveTrait)
                    ApplySingle(op, id => carriers.RemoveBatchTrait(id, op.Item.TraitType));

            var numeric = new List<NumericOperation>();
            var numericResults = new List<(Operation Op, int Id)>();
            foreach (var op in all)
            {
                var item = op.Item;
                if (item.Kind is not (CarrierOperationKind.ModifyValue or CarrierOperationKind.EvaluateRule)) continue;
                var result = Bind(op.Target, item.TraitType, item.Key, direct: true, out var id, out var slot);
                if (result != Status.Succeeded) { op.Set(result); continue; }
                if (item.Kind == CarrierOperationKind.ModifyValue) numeric.Add(new NumericOperation(slot, item.Modifiers));
                else
                {
                    var inputs = new BoundAttribute[item.Reads.Count];
                    var inputFailure = Status.Succeeded;
                    for (var i = 0; i < inputs.Length; i++)
                    {
                        var field = item.Reads[i];
                        var status = Bind(op.Reads[i], field.TraitType, field.Key, direct: false, out _, out inputs[i]);
                        inputFailure = CombineFailures(inputFailure, status);
                    }
                    numeric.Add(inputFailure == Status.Succeeded
                        ? new NumericOperation(slot, item.Rule, item.Parameter, inputs)
                        : new NumericOperation(slot, inputFailure));
                }
                numericResults.Add((op, id));
            }
            if (numeric.Count != 0)
            {
                var results = carriers.ApplyNumericBatch(numeric);
                if (ClosingRequested) return dirty;
                for (var i = 0; i < results.Length; i++)
                {
                    var (op, id) = numericResults[i];
                    op.Set(results[i], id);
                    if (results[i] == Status.Succeeded) dirty.Add(id);
                }
            }

            foreach (var op in all)
            {
                if (op.Item.Kind != CarrierOperationKind.ModifyValuesAtomically || op.Writes == null) continue;
                var writes = new NumericOperation[op.Writes.Length];
                var affected = new int[writes.Length];
                var failure = Status.Succeeded;
                for (var i = 0; i < writes.Length; i++)
                {
                    var write = op.Item.Writes[i];
                    if (write == null) { failure = CombineFailures(failure, Status.ValidationFailed); continue; }
                    var status = Bind(op.Writes[i], write.Field.TraitType, write.Field.Key, direct: false, out affected[i], out var slot);
                    failure = CombineFailures(failure, status);
                    if (status == Status.Succeeded) writes[i] = new NumericOperation(slot, write.Modifiers);
                }
                if (failure != Status.Succeeded) { op.Set(failure); continue; }
                var committed = carriers.ApplyAtomicStoredValues(writes);
                if (ClosingRequested) return dirty;
                if (!committed) continue;
                op.Set(Status.Succeeded);
                foreach (var id in affected) dirty.Add(id);
            }

            foreach (var op in all)
            {
                var item = op.Item;
                switch (item.Kind)
                {
                    case CarrierOperationKind.AddTag: ApplySingle(op, id => tags.AddStoredTag(id, item.Key)); break;
                    case CarrierOperationKind.RemoveTag: ApplySingle(op, id => tags.RemoveStoredTag(id, item.Key)); break;
                    case CarrierOperationKind.AddSourcedTag: ApplySingle(op, id => tags.AddStoredTag(id, item.Key, item.Source)); break;
                    case CarrierOperationKind.RemoveSourcedTag: ApplySingle(op, id => tags.RemoveStoredTag(id, item.Key, item.Source)); break;
                }
            }
            foreach (var op in all)
            {
                if (op.Item.Kind != CarrierOperationKind.DestroyCarrier ||
                    !destroys.TryGetValue(op.Target.Id, out var primary) || primary != op) continue;
                var destroyed = carriers.DestroyStoredCarrier(op.Target.Id, dirty);
                if (ClosingRequested) return dirty;
                if (!destroyed) throw new InvalidOperationException("The planned destruction failed.");
                op.Set(Status.Succeeded, op.Target.Id);
                dirty.Add(op.Target.Id);
            }
            foreach (var op in extensionCommands)
            {
                if (ClosingRequested) return dirty;
                // 引用组依赖已发布的根；销毁优先，整组复核后才允许挂载。
                if (op.References != null)
                {
                    op.Set(carriers.ApplyReferences(op.References, dirty));
                    continue;
                }
                var status = Resolve(op.Target, direct: true, out var id);
                var related = Entity.Null;
                if (op.Reads != null)
                {
                    var relatedStatus = Resolve(op.Reads[0], direct: false, out var relatedId);
                    if (relatedStatus == Status.Succeeded && !carriers.TryGetStoredEntity(relatedId, out related))
                        relatedStatus = Status.Conflict;
                    status = status == Status.Superseded ? status : CombineFailures(status, relatedStatus);
                }
                if (status == Status.Succeeded)
                {
                    if (carriers.TryGetStoredEntity(id, out var root))
                    {
                        status = mExtension.Execute(op.Extension, root, related, dirty);
                        if (status is not (Status.Succeeded or Status.ValidationFailed or Status.Conflict))
                            throw new InvalidOperationException($"The world extension returned an invalid operation status: {status}.");
                    }
                    else status = Status.Conflict;
                }
                op.Set(status, id);
                if (status == Status.Succeeded) dirty.Add(id);
            }
            return dirty;

            int Create(Operation op, int type)
            {
                if (type == 0) return 0;
                var id = carriers.CreateStoredCarrier(type);
                if (id <= 0) return 0;
                dirty.Add(id);
                op.Set(Status.Succeeded, id);
                return id;
            }

            void ApplySingle(Operation op, Func<int, bool> apply)
            {
                var result = Resolve(op.Target, direct: true, out var id);
                if (result != Status.Succeeded) { op.Set(result); return; }
                if (!apply(id)) return;
                op.Set(Status.Succeeded, id);
                dirty.Add(id);
            }

            Status Bind(BoundTarget target, Type trait, string key, bool direct, out int id, out BoundAttribute slot)
            {
                slot = default;
                var result = Resolve(target, direct, out id);
                if (result != Status.Succeeded) return result;
                return carriers.TryBindStoredAttribute(id, trait, key, out slot) ? Status.Succeeded : Status.ValidationFailed;
            }

            Status Resolve(BoundTarget target, bool direct, out int id)
            {
                id = 0;
                if (target.Reference != null)
                {
                    if (!target.BelongsTo(mInstance, frame) || !creations.TryGetValue(target.Reference, out var creation) ||
                        creation.Duplicate) return Status.ValidationFailed;
                    if (creation.Cancelled) return direct ? Status.Superseded : Status.Conflict;
                    id = creation.Id;
                    return id > 0 ? Status.Succeeded : Status.ValidationFailed;
                }

                var result = ResolveExisting(target);
                if (result != Status.Succeeded) return result;
                id = target.Id;
                return destroys.ContainsKey(id) ? Status.Conflict : Status.Succeeded;
            }

            Status ResolveExisting(BoundTarget target)
            {
                if (target.Entity == Entity.Null) return Status.ValidationFailed;
                return carriers.TryGetStoredEntity(target.Id, out var entity) && entity == target.Entity
                    ? Status.Succeeded : Status.Conflict;
            }
        }

        private static Status CombineFailures(Status first, Status next)
        {
            if (first == Status.Conflict || next == Status.Conflict) return Status.Conflict;
            return first == Status.Succeeded && next == Status.Succeeded ? Status.Succeeded : Status.ValidationFailed;
        }

        private sealed class Creation
        {
            internal readonly int Type;
            internal bool Duplicate;
            internal bool Cancelled;
            internal int Id;
            internal Creation(int type) => Type = type;
        }
    }
}
