using System;
using System.Collections.Generic;
using System.Globalization;

namespace NexusFramework.Config
{
    #region 声明与标识

    /// <summary>架构内的数据来源标识；默认值不代表有效来源。</summary>
    public readonly struct DataPackId : IEquatable<DataPackId>
    {
        /// <summary>区分大小写的原始标识；默认值为 <see langword="null"/>。</summary>
        public string Value { get; }

        /// <summary>构造有效来源标识；格式不合规时抛出 <see cref="ArgumentException"/>。</summary>
        public DataPackId(string value)
        {
            if (!DataPackConventions.IsValidPackId(value))
                throw new ArgumentException("Invalid data pack ID.", nameof(value));
            Value = value;
        }

        /// <summary>尝试读取来源标识。不修剪或转换大小写，失败返回默认值。</summary>
        public static bool TryParse(string value, out DataPackId id)
        {
            if (DataPackConventions.IsValidPackId(value))
            {
                id = new DataPackId(value);
                return true;
            }

            id = default;
            return false;
        }

        /// <inheritdoc/>
        public bool Equals(DataPackId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is DataPackId other && Equals(other);
        /// <inheritdoc/>
        public override int GetHashCode() => Value == null ? 0 : StringComparer.Ordinal.GetHashCode(Value);
        /// <inheritdoc/>
        public override string ToString() => Value ?? string.Empty;
    }

    internal static class DataPackConventions
    {
        internal const string IdColumn = "ID";
        internal const string VoidColumn = "is_void";

        internal static bool IsValidPackId(string value)
        {
            if (value == "core") return true;
            if (string.IsNullOrEmpty(value) || value.Length > 64) return false;

            var hasSeparator = false;
            var segmentLength = 0;
            foreach (var character in value)
            {
                if (character == '.')
                {
                    if (segmentLength == 0) return false;
                    hasSeparator = true;
                    segmentLength = 0;
                }
                else
                {
                    if (!IsNameCharacter(character)) return false;
                    segmentLength++;
                }
            }

            return hasSeparator && segmentLength > 0;
        }

        internal static bool IsValidTableName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            foreach (var character in name)
                if (!IsNameCharacter(character)) return false;
            return true;
        }

        internal static bool TryGetRowOwner(string key, DataPackId currentPack, out DataPackId owner)
        {
            owner = default;
            if (string.IsNullOrEmpty(key)) return false;
            var separator = key.IndexOf(':');
            if (separator <= 0 || separator == key.Length - 1) return false;

            for (var index = separator + 1; index < key.Length; index++)
            {
                var character = key[index];
                var category = CharUnicodeInfo.GetUnicodeCategory(key, index);
                if (character == ':' || char.IsWhiteSpace(character) || char.IsControl(character) ||
                    category == UnicodeCategory.UppercaseLetter || category == UnicodeCategory.TitlecaseLetter)
                    return false;
            }

            // 本包大量新增行共用一个命名空间，不为每行切出相同前缀。
            if (separator == currentPack.Value.Length &&
                string.CompareOrdinal(currentPack.Value, 0, key, 0, separator) == 0)
            {
                owner = currentPack;
                return true;
            }

            return DataPackId.TryParse(key.Substring(0, separator), out owner);
        }

        private static bool IsNameCharacter(char value) =>
            value >= 'a' && value <= 'z' || value >= '0' && value <= '9' || value == '_' || value == '-';
    }

    /// <summary>可由生成引导或调用方提供的包声明；不加载数据或持有合并状态。</summary>
    public interface IDataPackEntry
    {
        /// <summary>此包的唯一来源标识。</summary>
        DataPackId PackId { get; }
        /// <summary>按此值升序注册；同值按实际注册顺序裁决。</summary>
        int Priority { get; }
        /// <summary>此包声明的表；注册期间不得改变。</summary>
        IReadOnlyList<DataPackTableDeclaration> Tables { get; }
    }

    /// <summary>供生成引导与纯数据调用方使用的固定包声明。</summary>
    public sealed class DataPackEntry : IDataPackEntry
    {
        /// <inheritdoc/>
        public DataPackId PackId { get; }
        /// <inheritdoc/>
        public int Priority { get; }
        /// <inheritdoc/>
        public IReadOnlyList<DataPackTableDeclaration> Tables { get; }

        /// <summary>复制提供的表声明；包级与表级合法性在注册时检查。</summary>
        public DataPackEntry(DataPackId packId, int priority, params DataPackTableDeclaration[] tables)
        {
            if (tables == null) throw new ArgumentNullException(nameof(tables));
            PackId = packId;
            Priority = priority;
            Tables = Array.AsReadOnly((DataPackTableDeclaration[])tables.Clone());
        }
    }

    /// <summary>声明表名和可选行绑定。纯数据声明只能并入已有表。</summary>
    public sealed class DataPackTableDeclaration
    {
        /// <summary>表名，也是数据源查找所用的数据名。</summary>
        public string TableName { get; }
        /// <summary>定义表使用的结构与行解码器；纯数据来源不提供绑定。</summary>
        public DataPackRowBinding Binding { get; }

        /// <summary>创建一个表声明，表名及绑定格式在注册时验证。</summary>
        public DataPackTableDeclaration(string tableName, DataPackRowBinding binding = null)
        {
            TableName = tableName;
            Binding = binding;
        }
    }

    #endregion

    #region 结果与诊断

    /// <summary>可用于程序判断的包级、表级与查询诊断标识。</summary>
    public enum DataPackDiagnosticCode
    {
        NotInitialized,
        RegistrationInProgress,
        InvalidEntry,
        InvalidPackId,
        EmptyPack,
        NoDataSource,
        AlreadyRegistered,
        OutOfOrder,
        InvalidTableName,
        DuplicateTable,
        TableNotDefined,
        IncompatibleSchema,
        LoadFailed,
        MissingTableData,
        InvalidTableData,
        InvalidRow,
        MissingColumn,
        UnexpectedColumn,
        InvalidColumnValue,
        InvalidRowKey,
        DuplicateRowKey,
        UnknownNamespace,
        ForeignRowNotFound,
        DecodeFailed,
        TableNotFound,
        WrongRowType,
        RowNotFound,
        RowVoided
    }

    /// <summary>定位一次拒绝或查询未命中；不适用的上下文字段为空。</summary>
    public sealed class DataPackDiagnostic
    {
        /// <summary>可用于程序判断的原因。</summary>
        public DataPackDiagnosticCode Code { get; }
        /// <summary>面向开发者的诊断说明。</summary>
        public string Message { get; }
        /// <summary>包级或表级问题对应的来源。</summary>
        public DataPackId PackId { get; }
        /// <summary>包级或表级问题对应的优先级。</summary>
        public int? Priority { get; }
        /// <summary>涉及的表，引用诊断中为目标表。</summary>
        public string TableName { get; }
        /// <summary>涉及的完整行键，引用诊断中为目标键。</summary>
        public string RowKey { get; }
        /// <summary>输入数组中从零开始的行号。</summary>
        public int? RowIndex { get; }
        /// <summary>触发诊断的输入列或来源引用列。</summary>
        public string Column { get; }
        /// <summary>引用所在的来源表。</summary>
        public string SourceTableName { get; }
        /// <summary>引用所在的来源行键。</summary>
        public string SourceRowKey { get; }
        /// <summary>类型不匹配时调用方请求的行类型；其他诊断为空。</summary>
        public Type RequestedRowType { get; }
        /// <summary>类型不匹配时表的实际存储行类型；其他诊断为空。</summary>
        public Type ActualRowType { get; }

        /// <summary>构造已有诊断及其可选上下文；仅类型不匹配时提供请求与存储类型。</summary>
        internal DataPackDiagnostic(DataPackDiagnosticCode code, string message, DataPackId packId = default,
            int? priority = null, string tableName = null, string rowKey = null, int? rowIndex = null,
            string column = null, string sourceTableName = null, string sourceRowKey = null,
            Type requestedRowType = null, Type actualRowType = null)
        {
            Code = code;
            Message = message;
            PackId = packId;
            Priority = priority;
            TableName = tableName;
            RowKey = rowKey;
            RowIndex = rowIndex;
            Column = column;
            SourceTableName = sourceTableName;
            SourceRowKey = sourceRowKey;
            RequestedRowType = requestedRowType;
            ActualRowType = actualRowType;
        }
    }

    /// <summary>逐表注册动作或失败。</summary>
    public enum DataPackTableStatus
    {
        Created,
        Merged,
        Failed
    }

    /// <summary>某表的一次提交结果；失败不会发布待写入行。</summary>
    public sealed class DataPackTableResult
    {
        /// <summary>表声明使用的名称。</summary>
        public string TableName { get; }
        /// <summary>逐表提交状态。</summary>
        public DataPackTableStatus Status { get; }
        /// <summary>失败原因；提交成功时为空。</summary>
        public DataPackDiagnostic Diagnostic { get; }

        internal DataPackTableResult(string tableName, DataPackTableStatus status, DataPackDiagnostic diagnostic = null)
        {
            TableName = tableName;
            Status = status;
            Diagnostic = diagnostic;
        }
    }

    /// <summary>一次逐包登记的结果；受理的包仍可能有失败表。</summary>
    public sealed class DataPackRegisterResult
    {
        /// <summary>是否登记了来源及其优先级，不代表所有表成功。</summary>
        public bool Accepted => Diagnostic == null;
        /// <summary>包级拒绝原因；受理后为空。</summary>
        public DataPackDiagnostic Diagnostic { get; }
        /// <summary>包级受理后的结果列表；拒绝时为空。</summary>
        public IReadOnlyList<DataPackTableResult> Tables { get; }

        internal DataPackRegisterResult(DataPackDiagnostic diagnostic)
        {
            Diagnostic = diagnostic;
            Tables = Array.Empty<DataPackTableResult>();
        }

        internal DataPackRegisterResult(List<DataPackTableResult> tables) => Tables = tables.AsReadOnly();
    }

    #endregion
}
