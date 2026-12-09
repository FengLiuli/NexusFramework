using System;
using System.Collections.Generic;

namespace NexusFramework.Identity
{
    public sealed class IDModel : AbstractModel, IIDModel
    {
        internal readonly Dictionary<string, DomainState> Domains = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, IdSequence> SharedSequences = new(StringComparer.Ordinal);

        internal IdSequence GetSharedSequence(string scope)
        {
            if (!SharedSequences.TryGetValue(scope, out var sequence))
                SharedSequences.Add(scope, sequence = new IdSequence());
            return sequence;
        }

        protected override void OnInit() { }

        internal sealed class IdSequence
        {
            private int mNextId = 1;

            internal int Take() => TakeNext(ref mNextId);
        }

        private static int TakeNext(ref int next)
        {
            var id = next;
            next = id == int.MaxValue || id == 0 ? 0 : id + 1;
            return id;
        }

        internal readonly struct Entry
        {
            public static readonly Entry Retired = new Entry(null, -1);

            public Entry(string key, int typeId)
            {
                Key = key;
                TypeId = typeId;
                FreeNode = null;
            }

            public Entry(LinkedListNode<int> freeNode)
            {
                Key = null;
                TypeId = -1;
                FreeNode = freeNode;
            }

            public string Key { get; }
            public int TypeId { get; }
            public LinkedListNode<int> FreeNode { get; }
            public bool IsAlive => TypeId >= 0;
        }

        internal sealed class DomainState
        {
            // KeyIndex/TypedAllocator 使用密集槽位，显式 Code 不能用于扩容。
            // 稀疏记录是唯一占用来源，键表仅作反查；显式绑定不推进顺序发号游标。
            private readonly Dictionary<int, Entry> mEntries = new Dictionary<int, Entry>();
            private readonly Dictionary<string, int> mIdsByKey = new Dictionary<string, int>(StringComparer.Ordinal);
            private readonly LinkedList<int> mFree;
            private readonly IdSequence mSharedSequence;
            private int mNextId = 1;

            public DomainState(bool reuse, IdDomainKeyMode keyMode, IdSequence sharedSequence = null)
            {
                KeyMode = keyMode;
                mSharedSequence = sharedSequence;
                if (reuse) mFree = new LinkedList<int>();
            }

            public IdDomainKeyMode KeyMode { get; }

            public bool TryGetId(string key, out int id) => mIdsByKey.TryGetValue(key, out id);

            public bool TryGetAlive(int id, out Entry entry) =>
                mEntries.TryGetValue(id, out entry) && entry.IsAlive;

            public bool TryBind(string key, int id)
            {
                if (mIdsByKey.TryGetValue(key, out var existing)) return existing == id;
                if (mEntries.TryGetValue(id, out var entry))
                {
                    if (entry.IsAlive) return false;
                    if (entry.FreeNode != null) mFree.Remove(entry.FreeNode);
                }
                Occupy(id, key, 0);
                return true;
            }

            public int Allocate(string key, int typeId)
            {
                // 保留现有 IdAllocator 的正数顺序发号和 LIFO 回收语义。
                var free = mFree?.Last;
                if (free != null)
                {
                    mFree.RemoveLast();
                    return Occupy(free.Value, key, typeId);
                }

                if (mSharedSequence != null)
                {
                    var id = mSharedSequence.Take();
                    return id > 0 ? Occupy(id, null, typeId) : 0;
                }

                int next;
                while ((next = TakeNext(ref mNextId)) > 0)
                {
                    if (!mEntries.TryGetValue(next, out var entry)) return Occupy(next, key, typeId);
                    if (!entry.IsAlive) mEntries.Remove(next); // 游标已越过，不必继续保留退役记录。
                }
                return 0;
            }

            public bool Release(int id)
            {
                if (!TryGetAlive(id, out var entry)) return false;
                if (entry.Key != null) mIdsByKey.Remove(entry.Key);

                if (mFree != null)
                    mEntries[id] = new Entry(mFree.AddLast(id));
                else if (mNextId > 0 && id >= mNextId)
                    mEntries[id] = Entry.Retired; // 只阻止自动回收；固定 Code 仍可显式恢复。
                else
                    mEntries.Remove(id);
                return true;
            }

            private int Occupy(int id, string key, int typeId)
            {
                mEntries[id] = new Entry(key, typeId);
                if (key != null) mIdsByKey.Add(key, id);
                return id;
            }
        }
    }
}
