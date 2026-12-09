using System;
using System.Collections.Generic;
using DomainState = NexusFramework.Identity.IDModel.DomainState;

namespace NexusFramework.Identity
{
    /// <summary>每架构独立的 ID 服务。非线程安全；调用方应在单线程使用或自行同步。</summary>
    public sealed class IDService : AbstractService, IIDService, IComponentDependencies
    {
        #region 装配与域授权

        private bool mClosed;
        private IDModel mModel;
        private IdDomainReservations mReservations;

        public IReadOnlyCollection<Type> RequiredContracts { get; } = Array.AsReadOnly(new[] { typeof(IIDModel) });

        public void BindDomainReservations(IdDomainReservations reservations)
        {
            if (reservations == null || !reservations.BelongsTo(this) || reservations.IsRevoked)
                throw new ArgumentException("ID domain reservations do not belong to this service or have been revoked.", nameof(reservations));
            if (mClosed || mReservations != null && !mReservations.IsRevoked)
                throw new InvalidOperationException("ID domain reservations are already bound or the service is closed.");
            if (mModel != null)
                foreach (var domain in mModel.Domains.Keys)
                    if (reservations.IsReserved(domain))
                        throw new InvalidOperationException($"Existing ID domain '{domain}' overlaps a declared reservation.");
            mReservations = reservations;
            if (Architecture != null) reservations.OnRevoked = CloseState;
        }

        public bool TryOpenDomain(string domain, IdDomainAccess access)
        {
            domain = domain?.Trim();
            if (access == null || !TryGetWritePolicy(domain, access, out var policy)) return false;
            GetOrCreateDomain(domain, policy);
            return true;
        }

        #endregion

        #region 查询

        public bool TryGetId(string domain, string key, out int id)
        {
            id = 0;
            return TryGetDomain(domain?.Trim(), out var state) && TryNormalizeKey(key, state.KeyMode, out var normalized) &&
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

        #endregion

        #region 发号、绑定与回收

        public int Intern(string domain, string key, IdDomainAccess access = null)
        {
            domain = domain?.Trim();
            if (!TryGetWritePolicy(domain, access, out var policy) || policy?.ShareNewIds == true ||
                !TryNormalizeKey(key, policy?.KeyMode ?? IdDomainKeyMode.IdKey, out var normalized))
                return 0;
            var state = GetOrCreateDomain(domain, policy);
            return state.TryGetId(normalized, out var id) ? id : state.Allocate(normalized, 0);
        }

        public bool TryBind(string domain, string key, int id, IdDomainAccess access = null)
        {
            domain = domain?.Trim();
            return id > 0 && TryGetWritePolicy(domain, access, out var policy) && policy?.ShareNewIds != true &&
                   TryNormalizeKey(key, policy?.KeyMode ?? IdDomainKeyMode.IdKey, out var normalized) &&
                   GetOrCreateDomain(domain, policy).TryBind(normalized, id);
        }

        public int Allocate(string domain, int typeId = 0, IdDomainAccess access = null)
        {
            domain = domain?.Trim();
            return typeId >= 0 && TryGetWritePolicy(domain, access, out var policy)
                ? GetOrCreateDomain(domain, policy).Allocate(null, typeId) : 0;
        }

        public bool Release(string domain, int id, IdDomainAccess access = null)
        {
            domain = domain?.Trim();
            return TryGetWritePolicy(domain, access, out _) && TryGetDomain(domain, out var state) && state.Release(id);
        }

        public bool Release(string domain, string key, IdDomainAccess access = null)
        {
            domain = domain?.Trim();
            return TryGetWritePolicy(domain, access, out _) && TryGetDomain(domain, out var state) &&
                   TryNormalizeKey(key, state.KeyMode, out var normalized) && state.TryGetId(normalized, out var id) &&
                   state.Release(id);
        }

        #endregion

        #region 生命周期

        protected override void OnInit()
        {
            if (mClosed) throw new InvalidOperationException("A closed ID service cannot be initialized again.");
            if (Architecture == null) return;
            if (!ReferenceEquals(Architecture.GetService<IIDService>(), this))
                throw new InvalidOperationException("IDService must be the registered IIDService to own IIDModel.");

            var model = Architecture.GetModel<IIDModel>() as IDModel
                ?? throw new InvalidOperationException("IDService requires IDModel registered as IIDModel.");
            if (mModel != null && !ReferenceEquals(mModel, model))
            {
                foreach (var domain in mModel.Domains.Keys)
                    if (model.Domains.ContainsKey(domain))
                        throw new InvalidOperationException($"Duplicate ID domain '{domain}' in the registered model.");
                foreach (var scope in mModel.SharedSequences.Keys)
                    if (model.SharedSequences.ContainsKey(scope))
                        throw new InvalidOperationException($"Duplicate ID sequence '{scope}' in the registered model.");
                foreach (var domain in mModel.Domains)
                    model.Domains.Add(domain.Key, domain.Value);
                foreach (var sequence in mModel.SharedSequences)
                    model.SharedSequences.Add(sequence.Key, sequence.Value);
                mModel.Domains.Clear();
                mModel.SharedSequences.Clear();
            }
            mModel = model;
        }

        protected override void OnDeinit()
        {
            if (Architecture is Architecture owner && !owner.IsDeinitializing(this))
                throw new InvalidOperationException("The owning architecture controls the ID service lifecycle.");
            CloseState();
        }

        private void CloseState()
        {
            mModel?.Domains.Clear();
            mModel?.SharedSequences.Clear();
            mModel = null;
            mClosed = true;
        }

        #endregion

        #region 域状态与键规范

        private bool TryGetWritePolicy(string domain, IdDomainAccess access, out IdDomainDeclaration policy)
        {
            policy = null;
            if (mClosed || string.IsNullOrEmpty(domain)) return false;
            return mReservations == null
                ? Architecture == null && access == null
                : mReservations.TryGetWritePolicy(this, domain, access, out policy);
        }

        private bool TryGetDomain(string domain, out DomainState state)
        {
            state = null;
            return domain != null && mModel != null && mModel.Domains.TryGetValue(domain, out state);
        }

        private DomainState GetOrCreateDomain(string domain, IdDomainDeclaration policy)
        {
            mModel ??= new IDModel();
            if (mModel.Domains.TryGetValue(domain, out var state)) return state;
            var sequence = policy?.ShareNewIds == true ? mModel.GetSharedSequence(policy.Name) : null;
            state = new DomainState(policy?.ReuseReleasedIds ?? true, policy?.KeyMode ?? IdDomainKeyMode.IdKey, sequence);
            mModel.Domains.Add(domain, state);
            return state;
        }

        private static bool TryNormalizeKey(string key, IdDomainKeyMode keyMode, out string normalized)
        {
            if (keyMode == IdDomainKeyMode.PlainText)
            {
                normalized = key?.Trim();
                return !string.IsNullOrEmpty(normalized);
            }

            var valid = IdKey.TryParse(key, false, out var parsed);
            normalized = parsed.Value;
            return valid;
        }

        #endregion
    }
}
