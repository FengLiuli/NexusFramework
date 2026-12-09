using System.Collections.Generic;
using System;

namespace NexusFramework.Identity
{
    /// <summary>当前架构内的域级 ID 发放与双向索引。0 为无效 ID，句柄不作为持久身份。</summary>
    public interface IIDService : IService
    {
        /// <summary>由架构装配调用；使用保留表的 TryGetWritePolicy 校验域写入。</summary>
        void BindDomainReservations(IdDomainReservations reservations);

        /// <summary>凭有效域授权提前开域；重复调用不改变已有状态。</summary>
        bool TryOpenDomain(string domain, IdDomainAccess access);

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

    #region 域声明与授权

    public enum IdDomainKeyMode
    {
        IdKey,
        PlainText
    }

    public sealed class IdDomainDeclaration
    {
        public IdDomainDeclaration(string name, bool reuseReleasedIds = true,
            IdDomainKeyMode keyMode = IdDomainKeyMode.IdKey, bool isPrefix = false, bool shareNewIds = false)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Domain name cannot be null or blank.", nameof(name));
            Name = name.Trim();
            if (isPrefix && (Name.Length == 1 || !Name.EndsWith("/", StringComparison.Ordinal)))
                throw new ArgumentException("A domain prefix must have a name followed by '/'.", nameof(name));
            if (keyMode != IdDomainKeyMode.IdKey && keyMode != IdDomainKeyMode.PlainText)
                throw new ArgumentOutOfRangeException(nameof(keyMode));
            if (shareNewIds && (!isPrefix || !reuseReleasedIds))
                throw new ArgumentException("Shared new IDs require a reusable domain prefix.", nameof(shareNewIds));
            IsPrefix = isPrefix;
            ReuseReleasedIds = reuseReleasedIds;
            KeyMode = keyMode;
            ShareNewIds = shareNewIds;
        }

        public string Name { get; }
        public bool IsPrefix { get; }
        public bool ReuseReleasedIds { get; }
        public IdDomainKeyMode KeyMode { get; }

        /// <summary>同一前缀的子域共用新号游标，只允许无键发号，回收仍各域独立。</summary>
        public bool ShareNewIds { get; }

        internal bool Reserves(string name) => IsPrefix
            ? name.StartsWith(Name, StringComparison.Ordinal)
            : string.Equals(Name, name, StringComparison.Ordinal);
    }

    public interface IIdDomainConsumer
    {
        IReadOnlyList<IdDomainDeclaration> IdDomains { get; }
        void BindIdDomain(IIDService ids, IdDomainAccess access);
    }

    public sealed class IdDomainAccess
    {
        private readonly IdDomainReservations mReservations;

        internal IdDomainAccess(IdDomainReservations reservations, IdDomainDeclaration declaration)
        {
            mReservations = reservations;
            Declaration = declaration;
        }

        internal IdDomainDeclaration Declaration { get; }
        public string Domain => Declaration.Name;
        public bool IsPrefix => Declaration.IsPrefix;

        public bool Allows(IIDService owner, string domain) =>
            !mReservations.IsRevoked && mReservations.BelongsTo(owner) && domain?.Trim() is string name &&
            Declaration.Reserves(name) && (!IsPrefix || name.Length > Domain.Length);
    }

    public sealed class IdDomainReservations
    {
        private readonly IIDService mOwner;
        private readonly Dictionary<string, IdDomainAccess> mExact = new(StringComparer.Ordinal);
        private readonly List<IdDomainAccess> mPrefixes = new();
        private readonly List<(IIdDomainConsumer Consumer, IdDomainAccess Access)> mBindings = new();
        private bool mActive;
        internal Action OnRevoked { private get; set; }

        internal IdDomainReservations(IIDService owner, IReadOnlyList<ICanInit> components)
        {
            mOwner = owner;
            foreach (var component in components)
            {
                if (component is not IIdDomainConsumer consumer) continue;
                var declarations = consumer.IdDomains
                    ?? throw new InvalidOperationException($"'{consumer.GetType().FullName}' returned no ID domain declaration list.");
                foreach (var declaration in declarations)
                {
                    if (declaration == null)
                        throw new InvalidOperationException($"'{consumer.GetType().FullName}' declared a null ID domain.");
                    foreach (var (existingConsumer, existing) in mBindings)
                        if (existing.Declaration.Reserves(declaration.Name) || declaration.Reserves(existing.Declaration.Name))
                            throw new InvalidOperationException($"ID domain '{declaration.Name}' of '{consumer.GetType().FullName}' overlaps '{existing.Declaration.Name}' of '{existingConsumer.GetType().FullName}'.");
                    var access = new IdDomainAccess(this, declaration);
                    mBindings.Add((consumer, access));
                    if (declaration.IsPrefix) mPrefixes.Add(access);
                    else mExact.Add(declaration.Name, access);
                }
            }
        }

        internal bool IsRevoked { get; private set; }

        public bool BelongsTo(IIDService owner) => ReferenceEquals(mOwner, owner);

        public bool IsReserved(string domain) => Find(domain?.Trim()) != null;

        public bool TryGetWritePolicy(IIDService owner, string domain, IdDomainAccess access, out IdDomainDeclaration policy)
        {
            policy = null;
            if (!mActive || IsRevoked || !BelongsTo(owner) || string.IsNullOrWhiteSpace(domain)) return false;
            var reservedAccess = Find(domain.Trim());
            if (reservedAccess == null) return access == null;
            if (!ReferenceEquals(reservedAccess, access) || !access.Allows(owner, domain)) return false;
            policy = reservedAccess.Declaration;
            return true;
        }

        internal void BindConsumers()
        {
            foreach (var (consumer, access) in mBindings)
                consumer.BindIdDomain(mOwner, access);
            mBindings.Clear();
            mActive = true;
        }

        internal void Revoke()
        {
            IsRevoked = true;
            mBindings.Clear();
            var cleanup = OnRevoked;
            OnRevoked = null;
            cleanup?.Invoke();
        }

        private IdDomainAccess Find(string domain)
        {
            if (domain == null) return null;
            if (mExact.TryGetValue(domain, out var exact)) return exact;
            foreach (var access in mPrefixes)
                if (access.Declaration.Reserves(domain)) return access;
            return null;
        }
    }

    #endregion
}
