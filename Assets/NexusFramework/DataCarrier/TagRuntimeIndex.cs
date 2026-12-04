using System;
using System.Collections.Generic;
using NexusFramework.Identity;

namespace NexusFramework.DataCarrier
{
    /// <summary>
    ///     TagKey 与运行时槽位的映射由 <see cref="IIdService" /> 提供。
    ///     本类型只维护 Tag 特有的点分层级祖先链，由调用方同步访问。
    /// </summary>
    internal sealed class TagRuntimeIndex
    {
        private readonly IIdService mIds;
        private readonly IdDomainAccess mAccess;
        private readonly Dictionary<int, int[]> mAncestorsBySlot = new Dictionary<int, int[]>();

        public TagRuntimeIndex(IIdService ids, IdDomainAccess access)
        {
            mIds = ids ?? throw new ArgumentNullException(nameof(ids));
            mAccess = access ?? throw new ArgumentNullException(nameof(access));
        }

        /// <summary>
        ///     键转槽位；已存在则复用。注册失败时返回默认槽位（Value = 0）。
        /// </summary>
        public RuntimeTagSlot Intern(string key)
        {
            return TryIntern(key, out var slot) ? slot : default;
        }

        /// <summary>键转槽位；失败返回 false，不产生半成品挂载。</summary>
        public bool TryIntern(string key, out RuntimeTagSlot slot)
        {
            slot = default;

            var normalizedKey = TagKey.Normalize(key);
            var id = mIds.Intern(mAccess.Domain, normalizedKey, mAccess);
            if (id <= 0)
                return false;

            EnsureAncestors(id, normalizedKey);
            slot = new RuntimeTagSlot(id);
            return true;
        }

        public bool TryGetSlot(string key, out RuntimeTagSlot slot)
        {
            slot = default;
            if (!TryNormalizeKey(key, out var normalizedKey) ||
                !mIds.TryGetId(mAccess.Domain, normalizedKey, out var id))
                return false;

            slot = new RuntimeTagSlot(id);
            return true;
        }

        /// <summary>空键与含空段的键视为无效。</summary>
        public static bool TryNormalizeKey(string key, out string normalized)
        {
            normalized = null;
            if (string.IsNullOrWhiteSpace(key))
                return false;

            try
            {
                normalized = TagKey.Normalize(key);
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        /// <summary>
        ///     按槽位值反查槽位，用于跨程序集传入的 int 槽位（如 ITagService 的公开 API）。
        /// </summary>
        public bool TryGetSlot(int slotValue, out RuntimeTagSlot slot)
        {
            slot = new RuntimeTagSlot(slotValue);
            return mIds.IsAlive(mAccess.Domain, slotValue);
        }

        public string GetKey(RuntimeTagSlot slot)
        {
            if (!mIds.TryGetKey(mAccess.Domain, slot.Value, out var key))
                throw new ArgumentException("Runtime tag slot does not belong to this tag domain.", nameof(slot));

            return key;
        }

        public bool MatchesOrIsAncestor(RuntimeTagSlot actual, RuntimeTagSlot query)
        {
            if (actual == query)
                return true;

            if (!mAncestorsBySlot.TryGetValue(actual.Value, out var ancestors))
                return false;

            foreach (var ancestor in ancestors)
                if (ancestor == query.Value)
                    return true;

            return false;
        }

        /// <summary>只清本类型维护的祖先链，不修改 ID 域。</summary>
        public void ClearAncestors()
        {
            mAncestorsBySlot.Clear();
        }

        private void EnsureAncestors(int id, string key)
        {
            if (mAncestorsBySlot.ContainsKey(id))
                return;

            var segments = key.Split('.');
            var ancestors = new List<int>(segments.Length - 1);
            for (var i = 1; i < segments.Length; i++)
            {
                var ancestorId = mIds.Intern(mAccess.Domain, string.Join(".", segments, 0, i), mAccess);
                // 跳过注册失败的前缀；成功的隐式祖先也要能匹配它自己的前缀。
                if (ancestorId <= 0)
                    continue;

                if (!mAncestorsBySlot.ContainsKey(ancestorId))
                    mAncestorsBySlot.Add(ancestorId, ancestors.ToArray());
                ancestors.Add(ancestorId);
            }

            mAncestorsBySlot[id] = ancestors.ToArray();
        }
    }
}
