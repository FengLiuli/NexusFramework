using System;
using System.Collections.Generic;
using System.Linq;
using NexusFramework.LocalizationForConfig;

namespace NexusFramework.Config.Demo
{
    /// <summary>项目按清单逻辑键提供的本地输入；宿主同步借用，调用方不得在启动期间修改。</summary>
    public sealed class LocalContentDemoBindings
    {
        public Dictionary<(string Pack, string Key), string> ResourcePaths { get; } = new();
        public Dictionary<(string Pack, string Key), LocalContentDemoDataPart> DataParts { get; } = new();
        public Dictionary<(string Pack, string Key), LocalContentDemoTextPart> TextParts { get; } = new();

        /// <summary>赢家工厂须交付未初始化、未挂接且由本批独占的 Utility；不得共享在途或在役实例。</summary>
        public Dictionary<(string Pack, string Key), Func<ILocalContentLabelService>> LabelServices { get; } = new();
        public Dictionary<(string Pack, string Key), Func<string, string>> LabelExtensions { get; } = new();
        public Dictionary<string, string> TextTargetTables { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, LocalContentDemoReference> References { get; } = new(StringComparer.Ordinal);
        public string LabelResourceKey { get; set; }
        // 启动钩子只观察阶段标签；抛出的异常由 Runtime 视为当前步骤失败。
        public Action<string> Trace { get; set; }
    }

    /// <summary>一个 Data Part 的表声明及现有 Config 数据源；行加载由 Config 执行。</summary>
    public sealed class LocalContentDemoDataPart
    {
        public IDataPackDataSource Source { get; }
        public IReadOnlyList<DataPackTableDeclaration> Tables { get; }

        /// <summary>复制只读声明列表；只在对应来源启用时检查绑定。</summary>
        public LocalContentDemoDataPart(IDataPackDataSource source, params DataPackTableDeclaration[] tables)
        {
            Source = source;
            Tables = Array.AsReadOnly(tables?.ToArray() ?? Array.Empty<DataPackTableDeclaration>());
        }
    }

    /// <summary>一个来源自己提供的一份宽表及显式列映射，不接收合并后的全局译表。</summary>
    public sealed class LocalContentDemoTextPart
    {
        public string TableName { get; }
        public IReadOnlyList<LocalContentDemoTextRow> Rows { get; }
        public IReadOnlyList<TextColumn<LocalContentDemoTextRow>> Columns { get; }

        /// <summary>复制输入行和列序列；校验、语言归一化及注册由宽表适配器执行。</summary>
        public LocalContentDemoTextPart(string tableName, IReadOnlyList<LocalContentDemoTextRow> rows,
            params TextColumn<LocalContentDemoTextRow>[] columns)
        {
            TableName = tableName;
            Rows = rows == null ? null : Array.AsReadOnly(rows.ToArray());
            Columns = columns == null ? null : Array.AsReadOnly(columns.ToArray());
        }
    }

    /// <summary>宽表中的完整文本键与列值；保留重复行给适配器报告。</summary>
    public sealed class LocalContentDemoTextRow
    {
        private readonly Dictionary<string, string> mValues = new(StringComparer.Ordinal);
        public string Key { get; }

        /// <summary>存储原始行键并复制列值；缺省列映射为无翻译。</summary>
        public LocalContentDemoTextRow(string key, IReadOnlyDictionary<string, string> values)
        {
            Key = key;
            if (values != null)
                foreach (var pair in values) mValues.Add(pair.Key, pair.Value);
        }

        /// <summary>读取指定原始列名的值；未提供列时返回空引用。</summary>
        public string Get(string column) => mValues.TryGetValue(column, out var value) ? value : null;
    }

    /// <summary>终态业务引用：物品行通过标签键引用第二张表，再查询同键文本。</summary>
    public sealed class LocalContentDemoReference
    {
        public string ItemTable { get; }
        public string ItemKey { get; }
        public string TextKeyTable { get; }

        /// <summary>保存解析入口；只在对应启用包的 Resolve 步解析。</summary>
        public LocalContentDemoReference(string itemTable, string itemKey, string textKeyTable) =>
            (ItemTable, ItemKey, TextKeyTable) = (itemTable, itemKey, textKeyTable);
    }

    /// <summary>Config 物品示例行，保存标签外键和数量上限。</summary>
    public sealed class LocalContentDemoItemRow
    {
        public string LabelKey { get; }
        public int Limit { get; }

        /// <summary>由 Config 行绑定解码得到只读物品字段。</summary>
        public LocalContentDemoItemRow(string labelKey, int limit) => (LabelKey, Limit) = (labelKey, limit);
    }

    /// <summary>标签声明的有效性由 Config 行键表示，不需要额外值列。</summary>
    public sealed class LocalContentDemoTextKeyRow { }

    /// <summary>由内容计划选出一位实现，并以此契约注册为 Core Utility。</summary>
    public interface ILocalContentLabelService : IUtility
    {
        /// <summary>将命中的原始文本转换为样例显示标签。</summary>
        string FormatLabel(string text);
    }
}
