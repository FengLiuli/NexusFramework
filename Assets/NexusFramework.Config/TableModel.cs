using System;
using System.Collections.Generic;
using Luban.SimpleJSON;

namespace NexusFramework.Config
{
    /// <summary>架构内的只读表视图。返回的行及其成员为借用值，调用方不得修改。</summary>
    public interface ITableReader<TRow>
    {
        /// <summary>当前有效行数，不含废除行。</summary>
        int Count { get; }
        /// <summary>当前总行数，包含保留的废除行。</summary>
        int TotalCount { get; }
        /// <summary>是否存在此完整键对应的有效行。</summary>
        bool Contains(string rowKey);
        /// <summary>是否有此完整键的废除记录；不存在时返回 false。</summary>
        bool IsVoid(string rowKey);
        /// <summary>读取有效行；缺失或废除时返回默认值。</summary>
        TRow Get(string rowKey);
        /// <summary>尝试读取有效行；缺失或废除时返回 false 和默认值。</summary>
        bool TryGet(string rowKey, out TRow row);
        /// <summary>清空调用方缓冲，再无序填入当前有效行。不复制行对象；空缓冲参数抛出 <see cref="ArgumentNullException"/>。</summary>
        void CopyRowsTo(List<TRow> destination);
    }

    /// <summary>持有架构内已登记来源和合并表。启动期在同一宿主线程注册并读取，不能重入注册。</summary>
    public sealed class TableModel : AbstractModel
    {
        private readonly IDataPackDataSource mDefaultSource;
        private readonly HashSet<DataPackId> mRegistered = new();
        private readonly Dictionary<string, TableStorage> mTables = new(StringComparer.Ordinal);
        private readonly List<DataPackDiagnostic> mQueryDiagnostics = new();
        private readonly HashSet<(DataPackDiagnosticCode, string, Type)> mLookupWarnings = new();
        private readonly HashSet<(DataPackDiagnosticCode, string, string, string, string, string)> mReferenceWarnings = new();
        private int? mLastPriority;
        private bool mRegistering;

        /// <summary>创建 Model；未提供显式来源时使用可选的默认来源。</summary>
        public TableModel(IDataPackDataSource defaultSource = null) => mDefaultSource = defaultSource;

        /// <inheritdoc/>
        protected override void OnInit() { }

        /// <inheritdoc/>
        protected override void OnDeinit()
        {
            foreach (var table in mTables.Values) table.Clear();
            mTables.Clear();
            mRegistered.Clear();
            mQueryDiagnostics.Clear();
            mLookupWarnings.Clear();
            mReferenceWarnings.Clear();
            mLastPriority = null;
        }

        #region 包登记与表提交

        /// <summary>
        /// 在 Model 初始化后按优先级升序注册包。包级拒绝不改状态；受理后按表报告结果，
        /// 即使全表失败也不释放来源标识。显式来源缺表时不回退到默认源。
        /// </summary>
        public DataPackRegisterResult RegisterDataPack(IDataPackEntry entry, IDataPackDataSource source = null)
        {
            if (mRegistering) return Reject(DataPackDiagnosticCode.RegistrationInProgress, "Data pack registration cannot be re-entered.");
            var owner = Architecture;
            if (!Initialized || owner?.State != ArchitectureState.Initialized)
                return Reject(DataPackDiagnosticCode.NotInitialized, "The table model is not ready for registration.");
            var defaultOwner = GetDefaultLifecycleOwner(owner);
            var legacy = defaultOwner == null ? owner as IArchitectureLifecycleCoordinator : null;
            if (defaultOwner?.IsClosing ?? legacy?.IsClosing ?? false)
                return Reject(DataPackDiagnosticCode.NotInitialized, "The table model is not ready for registration.");
            if (entry == null) return Reject(DataPackDiagnosticCode.InvalidEntry, "The data pack declaration is missing.");

            // 默认宿主持有整包执行边界；自定义宿主保持原有协调派发。
            if (defaultOwner != null)
                return defaultOwner.RunExtensionExecution(() => RegisterDataPackCore(entry, source));
            using (legacy?.ProtectExecution()) return RegisterDataPackCore(entry, source);
        }

        private static Architecture GetDefaultLifecycleOwner(IArchitecture owner)
        {
            if (owner is not NexusFramework.Architecture architecture) return null;
            var methods = architecture.GetType().GetInterfaceMap(typeof(IArchitectureLifecycleCoordinator)).TargetMethods;
            foreach (var method in methods)
                if (method.DeclaringType != typeof(Architecture)) return null;
            return architecture;
        }

        private DataPackRegisterResult RegisterDataPackCore(IDataPackEntry entry, IDataPackDataSource source)
        {
            mRegistering = true;
            try
            {
                DataPackId packId;
                int priority;
                List<DataPackTableDeclaration> tables;
                try
                {
                    packId = entry.PackId;
                    if (packId.Value == null)
                        return Reject(DataPackDiagnosticCode.InvalidPackId, "Invalid data pack ID.");
                    var declarations = entry.Tables;
                    if (declarations == null || declarations.Count == 0)
                        return Reject(DataPackDiagnosticCode.EmptyPack, "The data pack declares no tables.", packId);
                    source ??= mDefaultSource;
                    if (source == null)
                        return Reject(DataPackDiagnosticCode.NoDataSource, "No data source was supplied.", packId);
                    priority = entry.Priority;
                    if (mRegistered.Contains(packId))
                        return Reject(DataPackDiagnosticCode.AlreadyRegistered, "The data pack is already registered.", packId, priority);
                    if (mLastPriority.HasValue && priority < mLastPriority.Value)
                        return Reject(DataPackDiagnosticCode.OutOfOrder, $"Priority must be at least {mLastPriority.Value}.", packId, priority);

                    // 在加载前固定声明，避免后续回调改变这次注册的表集合。
                    tables = new List<DataPackTableDeclaration>(declarations);
                    if (tables.Count == 0)
                        return Reject(DataPackDiagnosticCode.EmptyPack, "The data pack declares no tables.", packId, priority);
                }
                catch (Exception ex)
                {
                    return Reject(DataPackDiagnosticCode.InvalidEntry, $"Reading the data pack declaration failed: {ex.Message}");
                }

                // 提前识别同名表；不能先提交第一个声明再拒绝后面的同名声明。
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var duplicates = new HashSet<string>(StringComparer.Ordinal);
                foreach (var table in tables)
                {
                    var name = table?.TableName;
                    if (name != null && !seen.Add(name)) duplicates.Add(name);
                }

                // 包已受理；随后每张表可能独立失败，但来源与顺序都不回退。
                mRegistered.Add(packId);
                mLastPriority = priority;
                var results = new List<DataPackTableResult>(tables.Count);
                seen.Clear();
                foreach (var table in tables)
                {
                    var name = table?.TableName;
                    if (name != null && !seen.Add(name)) continue;
                    results.Add(duplicates.Contains(name)
                        ? FailTable(DataPackDiagnosticCode.DuplicateTable, "The table is declared more than once.", packId, priority, name)
                        : RegisterTable(table, packId, priority, source));
                }
                return new DataPackRegisterResult(results);
            }
            finally
            {
                mRegistering = false;
            }
        }

        private DataPackTableResult RegisterTable(DataPackTableDeclaration declaration, DataPackId packId, int priority, IDataPackDataSource source)
        {
            var name = declaration?.TableName;
            if (!DataPackConventions.IsValidTableName(name))
                return FailTable(DataPackDiagnosticCode.InvalidTableName, "Invalid table name.", packId, priority, name);

            var binding = declaration.Binding;
            if (binding != null && !binding.TryValidateSchema(out var invalidColumn))
                return FailTable(DataPackDiagnosticCode.IncompatibleSchema, "The column contract is invalid or not supported.",
                    packId, priority, name, column: invalidColumn);

            var exists = mTables.TryGetValue(name, out var table);
            if (!exists && binding == null)
                return FailTable(DataPackDiagnosticCode.TableNotDefined, "A data-only declaration cannot define a new table.", packId, priority, name);
            if (exists && binding != null && !table.Binding.IsCompatibleWith(binding, out var changedColumn))
                return FailTable(DataPackDiagnosticCode.IncompatibleSchema, "The column contract does not match the registered table.",
                    packId, priority, name, column: changedColumn);

            JSONNode rows;
            try { rows = source.Load(packId, name); }
            catch (Exception ex)
            {
                return FailTable(DataPackDiagnosticCode.LoadFailed, $"Loading table data failed: {ex.Message}", packId, priority, name);
            }

            // SimpleJSON 重载了 ==：必须用 CLR 引用判空，不能把 JSON null 当成缺表。
            if (ReferenceEquals(rows, null))
                return FailTable(DataPackDiagnosticCode.MissingTableData, "The data source has no data for this table.", packId, priority, name);

            int rowCount;
            try
            {
                if (!rows.IsArray || (rowCount = rows.Count) < 0)
                    return FailTable(DataPackDiagnosticCode.InvalidTableData, "Table data must be a JSON array.", packId, priority, name);
            }
            catch (Exception ex)
            {
                return FailTable(DataPackDiagnosticCode.InvalidTableData, $"Reading the table array failed: {ex.Message}", packId, priority, name);
            }

            table ??= binding.CreateStorage();
            var failed = table.Merge(this, packId, priority, name, rows, rowCount);
            if (failed != null) return failed;

            if (!exists) mTables.Add(name, table);
            return new DataPackTableResult(name, exists ? DataPackTableStatus.Merged : DataPackTableStatus.Created);
        }

        private static DataPackRegisterResult Reject(DataPackDiagnosticCode code, string message, DataPackId packId = default, int? priority = null) =>
            new(new DataPackDiagnostic(code, message, packId, priority));

        private static DataPackTableResult FailTable(DataPackDiagnosticCode code, string message, DataPackId packId, int priority,
            string name, string key = null, int? rowIndex = null, string column = null) =>
            new(name, DataPackTableStatus.Failed, new DataPackDiagnostic(code, message, packId, priority, name, key, rowIndex, column));

        #endregion

        #region 只读查询与定位诊断

        /// <summary>按表名和确切存储类型取只读视图；缺表或类型错误时返回空值并记录诊断。</summary>
        public ITableReader<TRow> GetTable<TRow>(string tableName) => TryGetTable<TRow>(tableName, out var table) ? table : null;

        /// <summary>获取缓存的只读视图；失败返回 false 并记录可由 <see cref="CopyDiagnosticsTo"/> 读取的诊断。</summary>
        public bool TryGetTable<TRow>(string tableName, out ITableReader<TRow> table)
        {
            var failure = FindTable(tableName, out TableStorage<TRow> storage);
            table = storage;
            if (!failure.HasValue) return true;
            if (Initialized && mLookupWarnings.Add((failure.Value, tableName, typeof(TRow))))
                AddQueryDiagnostic(failure.Value, tableName);
            return false;
        }

        /// <summary>
        /// 从合并表读取目标行；失败返回 false 和默认行。引用诊断包含来源表、行键、列及目标，
        /// 同一上下文的同一失败在此 Model 内只记录一次。
        /// </summary>
        public bool TryResolveReference<TRow>(string sourceTable, string sourceRowKey, string sourceColumn,
            string targetTable, string targetRowKey, out TRow row)
        {
            var failure = FindTable(targetTable, out TableStorage<TRow> storage);
            if (!failure.HasValue)
            {
                if (storage.TryGet(targetRowKey, out row)) return true;
                failure = storage.IsVoid(targetRowKey) ? DataPackDiagnosticCode.RowVoided : DataPackDiagnosticCode.RowNotFound;
            }

            row = default;
            if (Initialized && mReferenceWarnings.Add((failure.Value, sourceTable, sourceRowKey, sourceColumn, targetTable, targetRowKey)))
                AddQueryDiagnostic(failure.Value, targetTable, targetRowKey, sourceTable, sourceRowKey, sourceColumn);
            return false;
        }

        /// <summary>清空调用方缓冲并复制累积的查询诊断。空缓冲参数抛出 <see cref="ArgumentNullException"/>；注册诊断从注册结果取得。</summary>
        public void CopyDiagnosticsTo(List<DataPackDiagnostic> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            destination.AddRange(mQueryDiagnostics);
        }

        private DataPackDiagnosticCode? FindTable<TRow>(string tableName, out TableStorage<TRow> storage)
        {
            storage = null;
            if (tableName == null || !mTables.TryGetValue(tableName, out var table))
                return DataPackDiagnosticCode.TableNotFound;
            storage = table as TableStorage<TRow>;
            return storage == null ? DataPackDiagnosticCode.WrongRowType : (DataPackDiagnosticCode?)null;
        }

        private void AddQueryDiagnostic(DataPackDiagnosticCode code, string tableName, string rowKey = null,
            string sourceTable = null, string sourceRowKey = null, string sourceColumn = null)
        {
            var message = code switch
            {
                DataPackDiagnosticCode.TableNotFound => "The requested table is not registered.",
                DataPackDiagnosticCode.WrongRowType => "The requested row type does not match the table storage type.",
                DataPackDiagnosticCode.RowVoided => "The referenced row is voided.",
                _ => "The referenced row does not exist."
            };
            mQueryDiagnostics.Add(new DataPackDiagnostic(code, message, tableName: tableName, rowKey: rowKey,
                column: sourceColumn, sourceTableName: sourceTable, sourceRowKey: sourceRowKey));
        }

        #endregion

        #region 类型化行存储

        internal abstract class TableStorage
        {
            internal DataPackRowBinding Binding { get; }
            protected TableStorage(DataPackRowBinding binding) => Binding = binding;
            internal abstract DataPackTableResult Merge(TableModel model, DataPackId packId, int priority, string name, JSONNode rows, int rowCount);
            internal abstract void Clear();
        }

        internal sealed class TableStorage<TRow> : TableStorage, ITableReader<TRow>
        {
            private readonly Dictionary<string, (TRow Value, bool IsVoid)> mRows = new(StringComparer.Ordinal);
            private readonly Func<JSONNode, TRow> mDecode;

            public int Count { get; private set; }
            public int TotalCount => mRows.Count;

            internal TableStorage(DataPackRowBinding binding, Func<JSONNode, TRow> decode) : base(binding) => mDecode = decode;

            internal override DataPackTableResult Merge(TableModel model, DataPackId packId, int priority, string name, JSONNode rows, int rowCount)
            {
                var pending = new Dictionary<string, (TRow Value, bool IsVoid)>(rowCount, StringComparer.Ordinal);
                for (var index = 0; index < rowCount; index++)
                {
                    JSONNode data;
                    string key = null;
                    bool isVoid;
                    try
                    {
                        data = rows[index];
                        if (data?.IsObject == true && data.HasKey(DataPackConventions.IdColumn))
                        {
                            var candidate = data[DataPackConventions.IdColumn];
                            if (candidate?.IsString == true) key = candidate.Value;
                        }
                        var invalid = Binding.ValidateRow(data, out var invalidColumn);
                        if (invalid.HasValue)
                            return FailTable(invalid.Value, "The input row does not match the table contract.", packId, priority, name, key, index, invalidColumn);
                        isVoid = data[DataPackConventions.VoidColumn].AsBool;
                    }
                    catch (Exception ex)
                    {
                        return FailTable(DataPackDiagnosticCode.InvalidRow, $"Reading the input row failed: {ex.Message}", packId, priority, name, key, index);
                    }
                    if (!DataPackConventions.TryGetRowOwner(key, packId, out var owner))
                        return FailTable(DataPackDiagnosticCode.InvalidRowKey, "Invalid row key.", packId, priority, name, key, index, DataPackConventions.IdColumn);
                    if (pending.ContainsKey(key))
                        return FailTable(DataPackDiagnosticCode.DuplicateRowKey, "The row key occurs more than once in this input.", packId, priority, name, key, index, DataPackConventions.IdColumn);
                    if (!owner.Equals(packId))
                    {
                        if (!model.mRegistered.Contains(owner))
                            return FailTable(DataPackDiagnosticCode.UnknownNamespace, "The row namespace is not registered.", packId, priority, name, key, index, DataPackConventions.IdColumn);
                        if (!mRows.ContainsKey(key))
                            return FailTable(DataPackDiagnosticCode.ForeignRowNotFound, "An existing foreign row is required for an override.", packId, priority, name, key, index, DataPackConventions.IdColumn);
                    }

                    TRow row;
                    try { row = mDecode(data); }
                    catch (Exception ex)
                    {
                        return FailTable(DataPackDiagnosticCode.DecodeFailed, $"Row decoding failed: {ex.Message}", packId, priority, name, key, index);
                    }
                    if (row is null)
                        return FailTable(DataPackDiagnosticCode.DecodeFailed, "The row decoder returned null.", packId, priority, name, key, index);
                    pending.Add(key, (row, isVoid));
                }

                // 验证阶段只写局部缓冲；提交阶段没有回调，不触碰其他表或已经借出的行对象。
                foreach (var entry in pending)
                {
                    if (mRows.TryGetValue(entry.Key, out var previous) && !previous.IsVoid) Count--;
                    mRows[entry.Key] = entry.Value;
                    if (!entry.Value.IsVoid) Count++;
                }
                return null;
            }

            internal override void Clear()
            {
                mRows.Clear();
                Count = 0;
            }

            public bool Contains(string rowKey) => TryGet(rowKey, out _);
            public bool IsVoid(string rowKey) => rowKey != null && mRows.TryGetValue(rowKey, out var found) && found.IsVoid;
            public TRow Get(string rowKey) => TryGet(rowKey, out var row) ? row : default;

            public bool TryGet(string rowKey, out TRow row)
            {
                // 废除保留完整行和键，供更高顺位恢复；普通读表不暴露这些记录。
                if (rowKey != null && mRows.TryGetValue(rowKey, out var found) && !found.IsVoid)
                {
                    row = found.Value;
                    return true;
                }
                row = default;
                return false;
            }

            public void CopyRowsTo(List<TRow> destination)
            {
                if (destination == null) throw new ArgumentNullException(nameof(destination));
                destination.Clear();
                foreach (var row in mRows.Values)
                    if (!row.IsVoid) destination.Add(row.Value);
            }
        }

        #endregion
    }
}
