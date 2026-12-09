using System.Collections.Generic;
using System;

namespace NexusFramework.DataCarrier
{
    /// <summary>
    ///     Carrier Tag 服务契约。
    ///     槽位空间由实现自行定义：托管实现为 intern 槽位，GAS 实现为配置表的 Tag ID。
    ///     所有方法以 string 键与 int 槽位交互。
    /// </summary>
    public interface ITagService : IService
    {
        // ───────────────────────── 生命周期 ─────────────────────────

        /// <summary>
        ///     Carrier 被销毁时由 <see cref="ICarrierService"/> 调用。
        ///     实现方必须清理该 Carrier 的正向与反向索引残留，且对未知 Carrier 静默。
        /// </summary>
        void OnCarrierDestroyed(int carrierId);

        /// <summary>该 Carrier 是否存在；以 Carrier 服务的当前读结果为准，不依赖创建事件。</summary>
        bool IsCarrierKnown(int carrierId);

        // ───────────────────────── ID 空间 ─────────────────────────

        /// <summary>
        ///     将 Tag 键归一化后取到槽位，不存在则创建。返回值大于 0 为有效槽位，
        ///     0 表示无效（调用方必须判断）。ECS 实现下键必须已存在于配置表。
        /// </summary>
        int InternTag(string key);

        /// <summary>
        ///     槽位还原为归一化后的 Tag 键。槽位不属于本服务时返回 null。
        /// </summary>
        string GetTagKey(int tagId);

        /// <summary>
        ///     查询已存在的槽位，不产生副作用。与 <see cref="InternTag"/> 的区别是不会创建。
        /// </summary>
        bool TryGetTagId(string key, out int tagId);

        /// <summary>
        ///     判断 actual 是否等于 query 或为 query 的后代（父 Tag 命中子 Tag）。
        ///     层级匹配的唯一判据。
        /// </summary>
        bool MatchesOrIsAncestor(int actualTagId, int queryTagId);

        // ───────────────────────── 写入 ─────────────────────────

        bool AddTag(int carrierId, string key);

        bool RemoveTag(int carrierId, string key);

        /// <summary>批量添加，返回成功添加的条数。</summary>
        int AddTags(int carrierId, IEnumerable<string> keys);

        /// <summary>批量移除，返回成功移除的条数。</summary>
        int RemoveTags(int carrierId, IEnumerable<string> keys);

        /// <summary>
        ///     反序列化专用：批量写入且不触发 TagAdded 事件。
        ///     加载存档时不应引发一连串 Tag 变更广播。
        /// </summary>
        int RestoreTags(int carrierId, IEnumerable<string> keys);

        // ───────────────────────── 查询 ─────────────────────────

        bool HasExactTag(int carrierId, string key);

        /// <summary>层级匹配：父 Tag 命中子 Tag。</summary>
        bool HasTag(int carrierId, string key);

        bool HasAllTags(int carrierId, IEnumerable<string> keys);

        bool HasAnyTag(int carrierId, IEnumerable<string> keys);

        bool HasNoneTags(int carrierId, IEnumerable<string> keys);

        /// <summary>该 Carrier 当前全部 Tag 键。顺序未定义，序列化时调用方自行排序。</summary>
        IEnumerable<string> GetTags(int carrierId);

        int GetTagCount(int carrierId);

        // ───────────────────────── 反查 ─────────────────────────

        IEnumerable<int> FindCarriersWithTag(string key);

        IEnumerable<int> FindCarriersWithTags(TagQuery query);
    }

    #region 查询条件

    /// <summary>
    ///     Tag 组合查询条件。
    /// </summary>
    public sealed class TagQuery
    {
        public TagQuery(
            IEnumerable<string> all = null,
            IEnumerable<string> any = null,
            IEnumerable<string> none = null)
        {
            All = ToArray(all);
            Any = ToArray(any);
            None = ToArray(none);
        }

        public IReadOnlyList<string> All { get; }
        public IReadOnlyList<string> Any { get; }
        public IReadOnlyList<string> None { get; }

        public bool IsEmpty => All.Count == 0 && Any.Count == 0 && None.Count == 0;

        private static string[] ToArray(IEnumerable<string> keys)
        {
            if (keys == null)
                return Array.Empty<string>();

            var result = new List<string>();
            foreach (var key in keys)
                result.Add(TagKey.Normalize(key));
            return result.ToArray();
        }
    }

    #endregion

    #region 键规范化

    /// <summary>
    ///     TagKey 规范化与格式校验。
    /// </summary>
    public static class TagKey
    {
        public static string Normalize(string key)
        {
            if (TryNormalize(key, out var normalized, out var error)) return normalized;
            throw new ArgumentException(error, nameof(key));
        }

        public static bool TryNormalize(string key, out string normalized, out string error)
        {
            normalized = null;
            error = null;
            if (string.IsNullOrWhiteSpace(key))
            {
                error = "Tag key cannot be null, empty, or whitespace.";
                return false;
            }

            var segments = key.Split('.');
            for (var i = 0; i < segments.Length; i++)
            {
                segments[i] = segments[i].Trim();
                if (segments[i].Length != 0) continue;
                error = "Tag key cannot contain empty path segments.";
                return false;
            }

            normalized = string.Join(".", segments);
            return true;
        }

        public static IReadOnlyList<string> GetSegments(string key)
        {
            return Normalize(key).Split('.');
        }
    }

    #endregion

    #region 槽位类型

    /// <summary>
    ///     仅在所属 CarrierManager 生命周期内有效的 Tag 槽位。
    /// </summary>
    [Serializable]
    public readonly struct RuntimeTagSlot : IEquatable<RuntimeTagSlot>
    {
        internal RuntimeTagSlot(int value)
        {
            Value = value;
        }

        internal int Value { get; }

        public bool IsValid => Value > 0;

        public bool Equals(RuntimeTagSlot other)
        {
            return Value == other.Value;
        }

        public override bool Equals(object obj)
        {
            return obj is RuntimeTagSlot other && Equals(other);
        }

        public override int GetHashCode()
        {
            return Value;
        }

        public static bool operator ==(RuntimeTagSlot left, RuntimeTagSlot right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(RuntimeTagSlot left, RuntimeTagSlot right)
        {
            return !left.Equals(right);
        }
    }

    #endregion
}

namespace NexusFramework
{
    #region 标签事件

    /// <summary>
    ///     Carrier 新增 Tag 后发布的事件。
    /// </summary>
    public struct CarrierTagAddedEvent
    {
        public int Carrier;
        public string Key;
    }

    /// <summary>
    ///     Carrier 移除 Tag 后发布的事件。
    /// </summary>
    public struct CarrierTagRemovedEvent
    {
        public int Carrier;
        public string Key;
    }

    #endregion
}
