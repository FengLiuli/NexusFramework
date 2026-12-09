using System;
using System.Collections.Generic;

namespace NexusFramework.ECS
{
    internal sealed class PagedSnapshotTable<T> where T : class
    {
        private const int PageBits = 5;
        private const int PageSize = 1 << PageBits;
        private const int PageMask = PageSize - 1;
        private const int RootShift = 30;
        private readonly Page mRoot;

        internal PagedSnapshotTable() { }

        private PagedSnapshotTable(Page root, int count)
        {
            mRoot = root;
            Count = count;
        }

        internal int Count { get; }

        internal bool TryGetValue(int id, out T value)
        {
            value = null;
            if (id <= 0) return false;

            var page = mRoot;
            for (var shift = RootShift; shift > 0 && page != null; shift -= PageBits)
                page = (Page)page.Slots[(id >> shift) & PageMask];
            if (page == null) return false;

            value = (T)page.Slots[id & PageMask];
            return value != null;
        }

        internal IEnumerable<KeyValuePair<int, T>> Entries() => Enumerate(mRoot, RootShift, 0);

        private static IEnumerable<KeyValuePair<int, T>> Enumerate(Page page, int shift, int prefix)
        {
            if (page == null) yield break;

            for (var i = 0; i < page.Slots.Length; i++)
            {
                var entry = page.Slots[i];
                if (entry == null) continue;

                var id = prefix | (i << shift);
                if (shift == 0)
                    yield return new KeyValuePair<int, T>(id, (T)entry);
                else
                    foreach (var descendant in Enumerate((Page)entry, shift - PageBits, id))
                        yield return descendant;
            }
        }

        internal Builder Edit() => new Builder(this);

        private sealed class Page
        {
            internal readonly object Owner;
            internal readonly object[] Slots;
            internal int Used;

            internal Page(object owner, Page source, int width)
            {
                Owner = owner;
                Slots = source == null ? new object[width] : (object[])source.Slots.Clone();
                Used = source == null ? 0 : source.Used;
            }
        }

        internal sealed class Builder
        {
            // 用独立令牌标记可写页，避免已发布的页反向持有构建器。
            private readonly object mOwner = new object();
            private Page mRoot;
            private int mCount;
            private bool mBuilt;

            internal Builder(PagedSnapshotTable<T> source)
            {
                mRoot = source.mRoot;
                mCount = source.Count;
            }

            internal void Set(int id, T value)
            {
                if (mBuilt) throw new InvalidOperationException("The snapshot builder has already been sealed.");
                if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));

                var delta = 0;
                mRoot = Set(mRoot, RootShift, id, value, ref delta);
                mCount += delta;
            }

            private Page Set(Page page, int shift, int id, T value, ref int delta)
            {
                var slot = (id >> shift) & PageMask;
                var previous = page == null ? null : page.Slots[slot];
                var next = shift == 0 ? (object)value : Set((Page)previous, shift - PageBits, id, value, ref delta);
                if (ReferenceEquals(previous, next)) return page;

                var change = previous == null ? 1 : next == null ? -1 : 0;
                if (shift == 0) delta = change;
                if (next == null && page.Used == 1) return null;

                if (page == null || !ReferenceEquals(page.Owner, mOwner))
                    page = new Page(mOwner, page, shift == RootShift ? 2 : PageSize);
                page.Slots[slot] = next;
                page.Used += change;
                return page;
            }

            internal PagedSnapshotTable<T> Build()
            {
                if (mBuilt) throw new InvalidOperationException("The snapshot builder has already been sealed.");
                mBuilt = true;
                return new PagedSnapshotTable<T>(mRoot, mCount);
            }
        }
    }
}
