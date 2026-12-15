using System;
using System.Collections.Generic;
using Luban.SimpleJSON;

namespace NexusFramework.Config
{
    /// <summary>行绑定支持的 JSON 列类型；其他结构尚不在首切片范围内。</summary>
    public enum DataPackColumnType
    {
        String = 1,
        Boolean,
        Int32
    }

    /// <summary>一列的导出名称、数据类型与可空约定。</summary>
    public readonly struct DataPackColumn
    {
        /// <summary>精确的 JSON 列名，不是 CLR 字段名。</summary>
        public string Name { get; }
        /// <summary>解码前要验证的列类型。</summary>
        public DataPackColumnType Type { get; }
        /// <summary>是否声明可空；首切片拒绝可空列，不按必填列误读。</summary>
        public bool IsNullable { get; }

        /// <summary>创建列契约；空列名抛出 <see cref="ArgumentException"/>。</summary>
        public DataPackColumn(string name, DataPackColumnType type, bool isNullable = false)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Invalid column name.", nameof(name));
            Name = name;
            Type = type;
            IsNullable = isNullable;
        }
    }

    /// <summary>将导出列契约和精确的行解码方法绑定，不依赖反射。</summary>
    public abstract class DataPackRowBinding
    {
        private readonly Dictionary<string, DataPackColumn> mColumns = new(StringComparer.Ordinal);

        /// <summary>首个成功定义表时建立的存储行类型。</summary>
        public Type RowType { get; }

        private DataPackRowBinding(Type rowType, IEnumerable<DataPackColumn> columns)
        {
            if (columns == null) throw new ArgumentNullException(nameof(columns));
            RowType = rowType;
            foreach (var column in columns)
            {
                if (column.Name == null || !mColumns.TryAdd(column.Name, column))
                    throw new ArgumentException("Empty or duplicate column name.", nameof(columns));
            }
        }

        /// <summary>
        /// 复制列契约并绑定 Luban 生成的行解码方法。解码不得修改输入，且必须返回有效行；
        /// 空参数或重复列声明抛出参数异常。运行时注册仍检验结构是否受支持。
        /// </summary>
        public static DataPackRowBinding Create<TRow>(IEnumerable<DataPackColumn> columns, Func<JSONNode, TRow> decode) =>
            new TypedBinding<TRow>(columns, decode ?? throw new ArgumentNullException(nameof(decode)));

        internal abstract TableModel.TableStorage CreateStorage();

        internal bool TryValidateSchema(out string column)
        {
            if (!HasRequiredColumn(DataPackConventions.IdColumn, DataPackColumnType.String))
            {
                column = DataPackConventions.IdColumn;
                return false;
            }
            if (!HasRequiredColumn(DataPackConventions.VoidColumn, DataPackColumnType.Boolean))
            {
                column = DataPackConventions.VoidColumn;
                return false;
            }

            foreach (var entry in mColumns.Values)
            {
                if (!entry.IsNullable && (entry.Type == DataPackColumnType.String ||
                    entry.Type == DataPackColumnType.Boolean || entry.Type == DataPackColumnType.Int32)) continue;
                column = entry.Name;
                return false;
            }

            column = null;
            return true;
        }

        internal bool IsCompatibleWith(DataPackRowBinding incoming, out string column)
        {
            foreach (var expected in mColumns.Values)
            {
                if (!incoming.mColumns.TryGetValue(expected.Name, out var actual) ||
                    actual.Type != expected.Type || actual.IsNullable != expected.IsNullable)
                {
                    column = expected.Name;
                    return false;
                }
            }

            foreach (var actual in incoming.mColumns.Keys)
            {
                if (mColumns.ContainsKey(actual)) continue;
                column = actual;
                return false;
            }

            column = null;
            return true;
        }

        internal DataPackDiagnosticCode? ValidateRow(JSONNode row, out string column)
        {
            column = null;
            if (ReferenceEquals(row, null) || !row.IsObject) return DataPackDiagnosticCode.InvalidRow;
            foreach (var expected in mColumns.Values)
            {
                if (!row.HasKey(expected.Name))
                {
                    column = expected.Name;
                    return DataPackDiagnosticCode.MissingColumn;
                }
                if (!Matches(row[expected.Name], expected.Type))
                {
                    column = expected.Name;
                    return DataPackDiagnosticCode.InvalidColumnValue;
                }
            }

            // 生成的 Deserialize 方法允许额外列，不能单靠反序列化判断完整结构。
            foreach (var pair in row)
            {
                if (mColumns.ContainsKey(pair.Key)) continue;
                column = pair.Key;
                return DataPackDiagnosticCode.UnexpectedColumn;
            }

            return null;
        }

        private bool HasRequiredColumn(string column, DataPackColumnType type) =>
            mColumns.TryGetValue(column, out var entry) && entry.Type == type && !entry.IsNullable;

        /// <summary>按列契约判定节点；文本来源标记的非精确整数不再按浮点近似值重新判断。</summary>
        private static bool Matches(JSONNode value, DataPackColumnType type)
        {
            if (ReferenceEquals(value, null)) return false;
            switch (type)
            {
                case DataPackColumnType.String: return value.IsString && value.Value != null;
                case DataPackColumnType.Boolean: return value.IsBoolean;
                case DataPackColumnType.Int32:
                    if (!value.IsNumber || value is DataPackInput.NonInt32Number) return false;
                    // Memory 和外部来源若已将数字转成节点，只能校验它们提供的数值。
                    var number = value.AsDouble;
                    return number >= int.MinValue && number <= int.MaxValue && number == Math.Truncate(number);
                default: return false;
            }
        }

        private sealed class TypedBinding<TRow> : DataPackRowBinding
        {
            private readonly Func<JSONNode, TRow> mDecode;

            internal TypedBinding(IEnumerable<DataPackColumn> columns, Func<JSONNode, TRow> decode)
                : base(typeof(TRow), columns) => mDecode = decode;

            internal override TableModel.TableStorage CreateStorage() => new TableModel.TableStorage<TRow>(this, mDecode);
        }
    }
}
