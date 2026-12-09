using System;
using System.Collections.Generic;

namespace NexusFramework.DataCarrier
{
    public sealed class BaseCarrierModel : AbstractModel, ICarrierModel
    {
        internal readonly Dictionary<int, TypePartition> Partitions = new();
        internal readonly Dictionary<int, TypePartition> Routes = new();
        internal readonly Dictionary<string, ICarrierIndex> IndexesByTable = new();

        protected override void OnInit() { }

        internal sealed class TypePartition
        {
            internal TypePartition(int typeId, string typeKey, string domain)
            {
                TypeId = typeId;
                TypeKey = typeKey;
                Domain = domain;
            }

            internal int TypeId { get; }
            internal string TypeKey { get; }
            internal string Domain { get; }
            internal readonly Dictionary<int, Dictionary<Type, IDataTrait>> TraitsByCarrier = new();
            internal readonly Dictionary<Type, HashSet<int>> TraitIndex = new();

            internal void IndexTrait(int carrierId, Type traitType)
            {
                if (!TraitIndex.TryGetValue(traitType, out var carriers))
                    TraitIndex[traitType] = carriers = new HashSet<int>();
                carriers.Add(carrierId);
            }

            internal void UnindexTrait(int carrierId, Type traitType)
            {
                if (TraitIndex.TryGetValue(traitType, out var carriers) &&
                    carriers.Remove(carrierId) && carriers.Count == 0)
                    TraitIndex.Remove(traitType);
            }
        }
    }
}
