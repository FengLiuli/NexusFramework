using System;
using System.Collections.Generic;

namespace NexusFramework.Identity
{
    /// <summary>当前架构内的域级 ID 发放与双向索引。0 为无效 ID，句柄不作为持久身份。</summary>
    public interface IIdService : IService
    {
        bool TryGetId(string domain, string key, out int id);
        bool TryGetKey(string domain, int id, out string key);
        bool IsAlive(string domain, int id);

        /// <summary>仅存活且带类型标记的 ID 返回 true；否则 typeId 为 0。</summary>
        bool TryGetTypeId(string domain, int id, out int typeId);

        /// <summary>返回已有键的 ID，或发放新 ID；失败返回 0。</summary>
        int Intern(string domain, string key, IdDomainAccess access = null);

        /// <summary>绑定正整数 ID；同键同 ID 幂等成功，冲突或无权写入返回 false。</summary>
        bool TryBind(string domain, string key, int id, IdDomainAccess access = null);

        /// <summary>发放无键 ID；typeId 为 0 表示无类型，失败返回 0。</summary>
        int Allocate(string domain, int typeId = 0, IdDomainAccess access = null);

        bool Release(string domain, int id, IdDomainAccess access = null);
        bool Release(string domain, string key, IdDomainAccess access = null);
    }

    /// <summary>由 Core 装配方持有并撤销的域写授权，不能跨 ID 服务实例使用。</summary>
    public interface IIdDomainConsumer
    {
        void BindIdDomain(IIdService ids, IdDomainAccess access);
    }

    public sealed class IdDomainAccess
    {
        private readonly IIdService mOwner;
        private bool mRevoked;

        internal IdDomainAccess(IIdService owner, string domain)
        {
            mOwner = owner ?? throw new ArgumentNullException(nameof(owner));
            if (string.IsNullOrWhiteSpace(domain))
                throw new ArgumentException("Domain name cannot be null or blank.", nameof(domain));
            Domain = domain.Trim();
        }

        public string Domain { get; }

        /// <summary>供 ID 服务实现校验授权；不发放或延长授权。</summary>
        public bool Allows(IIdService owner, string domain) =>
            !mRevoked && ReferenceEquals(mOwner, owner) && string.Equals(Domain, domain?.Trim(), StringComparison.Ordinal);

        internal void Revoke() => mRevoked = true;
    }

    /// <summary>
    ///     每架构独立的默认 ID 服务。应用域与 carrier.instance 以 LIFO 复用；
    ///     carrier.type、core.tag、gas.tag 不自动复用，但可显式恢复已释放的绑定。
    ///     非线程安全；调用方应在单线程使用或自行同步。
    /// </summary>
    public sealed class IDService : AbstractService, IIdService
    {
        internal const string CarrierTypeDomain = "carrier.type";
        internal const string CarrierInstanceDomain = "carrier.instance";
        internal const string CoreTagDomain = "core.tag";
        internal const string GasTagDomain = "gas.tag";

        private bool mClosed;
        private readonly Dictionary<string, DomainState> mDomains =
            new Dictionary<string, DomainState>(StringComparer.Ordinal);

        public bool TryGetId(string domain, string key, out int id)
        {
            id = 0;
            domain = domain?.Trim();
            return TryGetDomain(domain, out var state) && TryNormalizeKey(domain, key, out var normalized) &&
                   state.TryGetId(normalized, out id);
        }

        public bool TryGetKey(string domain, int id, out string key)
        {
            key = null;
            if (!TryGetDomain(domain?.Trim(), out var state) || !state.TryGetAlive(id, out var entry))
                return false;
            key = entry.Key;
            return key != null;
        }

        public bool IsAlive(string domain, int id) =>
            TryGetDomain(domain?.Trim(), out var state) && state.TryGetAlive(id, out _);

        public bool TryGetTypeId(string domain, int id, out int typeId)
        {
            typeId = 0;
            if (!TryGetDomain(domain?.Trim(), out var state) || !state.TryGetAlive(id, out var entry))
                return false;
            typeId = entry.TypeId;
            return typeId > 0;
        }

        public int Intern(string domain, string key, IdDomainAccess access = null)
        {
            domain = domain?.Trim();
            if (!CanWrite(domain, access) || !TryNormalizeKey(domain, key, out var normalized))
                return 0;
            var state = GetOrCreateDomain(domain);
            return state.TryGetId(normalized, out var id) ? id : state.Allocate(normalized, 0);
        }

        public bool TryBind(string domain, string key, int id, IdDomainAccess access = null)
        {
            domain = domain?.Trim();
            return id > 0 && CanWrite(domain, access) && TryNormalizeKey(domain, key, out var normalized) &&
                   GetOrCreateDomain(domain).TryBind(normalized, id);
        }

        public int Allocate(string domain, int typeId = 0, IdDomainAccess access = null)
        {
            domain = domain?.Trim();
            return typeId >= 0 && CanWrite(domain, access) ? GetOrCreateDomain(domain).Allocate(null, typeId) : 0;
        }

        public bool Release(string domain, int id, IdDomainAccess access = null)
        {
            domain = domain?.Trim();
            return CanWrite(domain, access) && TryGetDomain(domain, out var state) && state.Release(id);
        }

        public bool Release(string domain, string key, IdDomainAccess access = null)
        {
            domain = domain?.Trim();
            return CanWrite(domain, access) && TryGetDomain(domain, out var state) &&
                   TryNormalizeKey(domain, key, out var normalized) && state.TryGetId(normalized, out var id) &&
                   state.Release(id);
        }

        protected override void OnInit()
        {
        }

        protected override void OnDeinit()
        {
            if (Architecture is Architecture owner && !owner.IsDeinitializing(this))
                throw new InvalidOperationException("The owning architecture controls the ID service lifecycle.");
            mDomains.Clear();
            mClosed = true;
        }

        private bool CanWrite(string domain, IdDomainAccess access)
        {
            if (mClosed || string.IsNullOrEmpty(domain)) return false;
            if (access != null) return access.Allows(this, domain);
            return domain != CarrierTypeDomain && domain != CarrierInstanceDomain &&
                   domain != CoreTagDomain && domain != GasTagDomain;
        }

        private bool TryGetDomain(string domain, out DomainState state)
        {
            state = null;
            return domain != null && mDomains.TryGetValue(domain, out state);
        }

        private DomainState GetOrCreateDomain(string domain)
        {
            if (mDomains.TryGetValue(domain, out var state)) return state;
            state = new DomainState(domain != CarrierTypeDomain && domain != CoreTagDomain && domain != GasTagDomain);
            mDomains.Add(domain, state);
            return state;
        }

        private static bool TryNormalizeKey(string domain, string key, out string normalized)
        {
            // 标签已在所属服务完成层级规范化；与旧 Tag KeyIndex 一样，冒号只是普通字符。
            if (domain == CoreTagDomain || domain == GasTagDomain)
            {
                normalized = key?.Trim();
                return !string.IsNullOrEmpty(normalized);
            }

            var valid = IdKey.TryParse(key, false, out var parsed);
            normalized = parsed.Value;
            return valid;
        }

        private readonly struct Entry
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

        private sealed class DomainState
        {
            // KeyIndex/TypedAllocator 使用密集槽位，显式 Code 不能用于扩容。
            // 稀疏记录是唯一占用来源，键表仅作反查；显式绑定不推进顺序发号游标。
            private readonly Dictionary<int, Entry> mEntries = new Dictionary<int, Entry>();
            private readonly Dictionary<string, int> mIdsByKey = new Dictionary<string, int>(StringComparer.Ordinal);
            private readonly LinkedList<int> mFree;
            private int mNextId = 1;

            public DomainState(bool reuse)
            {
                if (reuse) mFree = new LinkedList<int>();
            }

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

                while (mNextId > 0)
                {
                    var id = mNextId;
                    mNextId = id == int.MaxValue ? 0 : id + 1;
                    if (!mEntries.TryGetValue(id, out var entry)) return Occupy(id, key, typeId);
                    if (!entry.IsAlive) mEntries.Remove(id); // 游标已越过，不必继续保留退役记录。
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
