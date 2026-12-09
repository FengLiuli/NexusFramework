using System.Collections.Generic;

namespace NexusFramework.DataCarrier
{
    public sealed class BaseTagModel : AbstractModel, ITagModel
    {
        internal readonly Dictionary<int, int[]> AncestorsBySlot = new();
        internal readonly Dictionary<int, HashSet<int>> TagsByCarrier = new();
        internal readonly Dictionary<int, HashSet<int>> CarriersBySlot = new();

        internal void AddReverseEntry(int carrierId, int slot)
        {
            if (!CarriersBySlot.TryGetValue(slot, out var carriers))
            {
                carriers = new HashSet<int>();
                CarriersBySlot[slot] = carriers;
            }

            carriers.Add(carrierId);
        }

        internal void RemoveReverseEntry(int carrierId, int slot)
        {
            if (!CarriersBySlot.TryGetValue(slot, out var carriers))
                return;

            carriers.Remove(carrierId);
            if (carriers.Count == 0)
                CarriersBySlot.Remove(slot);
        }

        protected override void OnInit() { }
    }
}
