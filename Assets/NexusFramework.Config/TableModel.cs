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
        private readonly HashSet<(DataPackDiagnosticCode, string, string, string, string, string, Type)> mReferenceWarnings = new();
        private int? mLastPriority;
        private bool mRegistering;

        /// <summary>创建 Model；借用可选的默认数据源，关闭 Model 不释放该来源。</summary>
        public TableModel(IDataPackDataSource defaultSource = null) => mDefaultSource = defaultSource;

        /// <inheritdoc/>
        protected override void OnInit() { }

        /// <summary>清理合并状态并断开旧读者的行存储；默认数据源仍由提供方管理。</summary>
        protected override void OnDeinit()
        {
            foreach (var table in mTables.Values) table.DetachRows();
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
        /// <param name="entry">待受理的包声明；进入保护前不会读取声明属性。</param>
        /// <param name="source">可选的数据来源；为空时使用构造时传入的默认源。</param>
        /// <returns>包级拒绝或受理后的逐表结果。宿主生命周期回调的异常原样传播。</returns>
        public DataPackRegisterResult RegisterDataPack(IDataPackEntry entry, IDataPackDataSource source = null)
        {
            if (mRegistering) return Reject(DataPackDiagnosticCode.RegistrationInProgress, "Data pack registration cannot be re-entered.");

            // 先标记入口，再执行任何可能由自定义宿主提供的检查或保护回调。
            mRegistering = true;
            IDisposable legacyScope = null;
            try
            {
                var owner = Architecture;
                if (!Initialized || owner?.State != ArchitectureState.Initialized)
                    return RejectNotReady();
                var defaultOwner = GetDefaultLifecycleOwner(owner);
                var legacy = defaultOwner == null ? owner as IArchitectureLifecycleCoordinator : null;
                if (defaultOwner?.IsClosing ?? legacy?.IsClosing ?? false)
                    return RejectNotReady();
                if (entry == null) return Reject(DataPackDiagnosticCode.InvalidEntry, "The data pack declaration is missing.");

                if (defaultOwner != null)
                    return defaultOwner.RunExtensionExecution(() => RegisterInDefaultScope(entry, source));

                if (legacy != null)
                {
                    legacyScope = legacy.ProtectExecution();
                    // 自定义宿主可能在进入作用域时改变状态；此时不读声明、不受理包。
                    if (legacy.IsClosing || !Initialized || owner.State != ArchitectureState.Initialized)
                        return RejectNotReady();
                }
                return RegisterDataPackCore(entry, source);
            }
            finally
            {
                // 默认宿主在其回调返回前已复位；这里还覆盖进入保护失败及自定义宿主的作用域退出。
                mRegistering = false;
                legacyScope?.Dispose();
            }
        }

        /// <summary>在默认宿主的保护范围内结算注册；回调退出前复位，允许关闭清理看到已结束的入口。</summary>
        private DataPackRegisterResult RegisterInDefaultScope(IDataPackEntry entry, IDataPackDataSource source)
        {
            try { return RegisterDataPackCore(entry, source); }
            finally { mRegistering = false; }
        }

        /// <summary>生成宿主未就绪或正在关闭时的包级拒绝，不改变注册状态。</summary>
        private static DataPackRegisterResult RejectNotReady() =>
            Reject(DataPackDiagnosticCode.NotInitialized, "The table model is not ready for registration.");

        /// <summary>仅当宿主沿用 Core 的协调方法时走默认保护路径；自定义实现保留接口派发。</summary>
        private static Architecture GetDefaultLifecycleOwner(IArchitecture owner)
        {
            if (owner is not NexusFramework.Architecture architecture) return null;
            var methods = architecture.GetType().GetInterfaceMap(typeof(IArchitectureLifecycleCoordinator)).TargetMethods;
            foreach (var method in methods)
                if (method.DeclaringType != typeof(Architecture)) return null;
            return architecture;
        }

        /// <summary>读取并受理固定包声明，再逐表结算。声明异常为包级拒绝；受理后不回退 ID 或优先级。</summary>
        private DataPackRegisterResult RegisterDataPackCore(IDataPackEntry entry, IDataPackDataSource source)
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

        /// <summary>
        /// 对已受理包加载并提交单表，复用首个成功绑定；加载回调在作用域内执行，且没有未校验行对外可见。
        /// </summary>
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
            var failure = FindTable(tableName, out TableStorage<TRow> storage, out var actualRowType);
            table = storage;
            if (!failure.HasValue) return true;
            if (Initialized && mLookupWarnings.Add((failure.Value, tableName, typeof(TRow))))
                AddQueryDiagnostic(failure.Value, tableName, typeof(TRow), actualRowType);
            return false;
        }

        /// <summary>
        /// 从合并表读取目标行；失败返回 false 和默认行。诊断包含来源表、行键、列及目标，
        /// 同一请求行类型、上下文和失败原因在此 Model 内只记录一次。
        /// </summary>
        public bool TryResolveReference<TRow>(string sourceTable, string sourceRowKey, string sourceColumn,
            string targetTable, string targetRowKey, out TRow row)
        {
            var failure = FindTable(targetTable, out TableStorage<TRow> storage, out var actualRowType);
            if (!failure.HasValue)
            {
                if (storage.TryGet(targetRowKey, out row)) return true;
                failure = storage.IsVoid(targetRowKey) ? DataPackDiagnosticCode.RowVoided : DataPackDiagnosticCode.RowNotFound;
            }

            row = default;
            if (Initialized && mReferenceWarnings.Add((failure.Value, sourceTable, sourceRowKey, sourceColumn,
                    targetTable, targetRowKey, typeof(TRow))))
                AddQueryDiagnostic(failure.Value, targetTable, typeof(TRow), actualRowType,
                    targetRowKey, sourceTable, sourceRowKey, sourceColumn);
            return false;
        }

        /// <summary>清空调用方缓冲并复制累积的查询诊断。空缓冲参数抛出 <see cref="ArgumentNullException"/>；注册诊断从注册结果取得。</summary>
        public void CopyDiagnosticsTo(List<DataPackDiagnostic> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            destination.AddRange(mQueryDiagnostics);
        }

        /// <summary>定位精确类型的存储；失败时给出原因，只有类型不匹配才输出实际类型。</summary>
        private DataPackDiagnosticCode? FindTable<TRow>(string tableName, out TableStorage<TRow> storage, out Type actualRowType)
        {
            storage = null;
            actualRowType = null;
            if (tableName == null || !mTables.TryGetValue(tableName, out var table))
                return DataPackDiagnosticCode.TableNotFound;
            if (table is TableStorage<TRow> typed)
            {
                storage = typed;
                return null;
            }
            actualRowType = table.Binding.RowType;
            return DataPackDiagnosticCode.WrongRowType;
        }

        /// <summary>在去重后追加查询诊断；保留引用位置，类型不匹配时补全实际和请求类型。</summary>
        private void AddQueryDiagnostic(DataPackDiagnosticCode code, string tableName, Type requestedRowType, Type actualRowType,
            string rowKey = null, string sourceTable = null, string sourceRowKey = null, string sourceColumn = null)
        {
            var message = code switch
            {
                DataPackDiagnosticCode.TableNotFound => "The requested table is not registered.",
                DataPackDiagnosticCode.WrongRowType => $"Requested row type '{requestedRowType}' does not match storage type '{actualRowType}'.",
                DataPackDiagnosticCode.RowVoided => "The referenced row is voided.",
                _ => "The referenced row does not exist."
            };
            mQueryDiagnostics.Add(new DataPackDiagnostic(code, message, tableName: tableName, rowKey: rowKey,
                column: sourceColumn, sourceTableName: sourceTable, sourceRowKey: sourceRowKey,
                requestedRowType: code == DataPackDiagnosticCode.WrongRowType ? requestedRowType : null,
                actualRowType: actualRowType));
        }

        #endregion

        #region 类型化行存储

        /// <summary>表写入的共同契约；绑定仅由首个成功定义决定。</summary>
        internal abstract class TableStorage
        {
            internal DataPackRowBinding Binding { get; }
            /// <summary>固定该表后续使用的绑定。</summary>
            protected TableStorage(DataPackRowBinding binding) => Binding = binding;
            /// <summary>验证并提交一张表；输入失败时返回本次失败结果，原合并数据不变。</summary>
            internal abstract DataPackTableResult Merge(TableModel model, DataPackId packId, int priority, string name, JSONNode rows, int rowCount);
            /// <summary>关闭已发布存储并使现有读视图保持空状态。</summary>
            internal abstract void DetachRows();
        }

        /// <summary>持有类型化合并字典，也是调用方借用的实时读视图；关闭后不再持有字典。</summary>
        internal sealed class TableStorage<TRow> : TableStorage, ITableReader<TRow>
        {
            private Dictionary<string, (TRow Value, bool IsVoid)> mRows = new(StringComparer.Ordinal);
            private readonly Func<JSONNode, TRow> mDecode;

            /// <inheritdoc/>
            public int Count { get; private set; }
            /// <inheritdoc/>
            public int TotalCount => mRows?.Count ?? 0;

            /// <summary>创建空存储，并固定该表的解码器；每次重新定义建立新的读视图。</summary>
            internal TableStorage(DataPackRowBinding binding, Func<JSONNode, TRow> decode) : base(binding) => mDecode = decode;

            /// <inheritdoc/>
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

            /// <inheritdoc/>
            internal override void DetachRows()
            {
                // 旧 reader 持有此存储对象，但不应继续持有大字典的容量或行引用。
                mRows = null;
                Count = 0;
            }

            public bool Contains(string rowKey) => TryGet(rowKey, out _);
            /// <inheritdoc/>
            public bool IsVoid(string rowKey) =>
                rowKey != null && mRows != null && mRows.TryGetValue(rowKey, out var found) && found.IsVoid;
            public TRow Get(string rowKey) => TryGet(rowKey, out var row) ? row : default;

            /// <inheritdoc/>
            public bool TryGet(string rowKey, out TRow row)
            {
                // 废除保留完整行和键，供更高顺位恢复；普通读表不暴露这些记录。
                if (rowKey != null && mRows != null && mRows.TryGetValue(rowKey, out var found) && !found.IsVoid)
                {
                    row = found.Value;
                    return true;
                }
                row = default;
                return false;
            }

            /// <inheritdoc/>
            public void CopyRowsTo(List<TRow> destination)
            {
                if (destination == null) throw new ArgumentNullException(nameof(destination));
                destination.Clear();
                if (mRows == null) return;
                foreach (var row in mRows.Values)
                    if (!row.IsVoid) destination.Add(row.Value);
            }
        }

        #endregion
    }
}
