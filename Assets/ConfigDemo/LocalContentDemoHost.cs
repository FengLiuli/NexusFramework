using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Luban.SimpleJSON;
using NexusFramework.ContentPacks;
using NexusFramework.ContentPacks.Sdk;
using NexusFramework.Localization;
using NexusFramework.LocalizationForConfig;

namespace NexusFramework.Config.Demo
{
    /// <summary>本地内容参考入口；在同一宿主线程整批启动或停止，仅发布成功会话。</summary>
    public sealed class LocalContentDemoHost
    {
        public const string LabelServiceKey = "demo.label";
        public const string LabelExtensionKey = "demo.label.extensions";

        private static readonly IReadOnlyDictionary<string, ServicePolicy> Policies = new Dictionary<string, ServicePolicy>
        {
            [LabelServiceKey] = ServicePolicy.Replaceable,
            [LabelExtensionKey] = ServicePolicy.Extensible
        };

        private readonly string mResourceRoot, mDefaultLanguage;
        private string mLanguage;
        private LocalPackRuntime mRuntime;
        private bool mNotifyingLanguage;

        public PackState State => mRuntime?.State ?? PackState.Stopped;
        public IReadOnlyList<string> ActivePackIds => mRuntime?.ActivePackIds ?? Array.Empty<string>();
        public LocalContentDemoSession Current { get; private set; }

        /// <summary>固定受信资源根和默认语言；不访问文件或创建业务架构。</summary>
        public LocalContentDemoHost(string resourceRoot, string defaultLanguage = "en")
        {
            if (string.IsNullOrWhiteSpace(resourceRoot)) throw new ArgumentException("Missing resource root.", nameof(resourceRoot));
            mResourceRoot = Path.GetFullPath(resourceRoot);
            mLanguage = mDefaultLanguage = LocalizationRules.NormalizeLanguage(defaultLanguage);
        }

        /// <summary>启动一个私有批次；仅在 Runtime 成功返回后更新公开会话引用。</summary>
        public PackReport Start(IEnumerable<BundleManifest> catalog, IEnumerable<string> enabled, LocalContentDemoBindings bindings)
        {
            // 重入及故障后的复用交给同一个 Runtime 拒绝，不替换当前批次。
            if (State != PackState.Stopped) return mRuntime.Start(catalog, enabled);
            var batch = new Batch(mResourceRoot, mDefaultLanguage, mLanguage, bindings);
            mRuntime = new LocalPackRuntime(batch, Policies);
            // 两路预检共享同一个惰性快照，不依赖 Runtime 对两条输入序列的遍历先后。
            var selection = new Lazy<HashSet<string>>(() => new HashSet<string>(enabled, StringComparer.Ordinal));
            PackReport report;
            try { report = mRuntime.Start(batch.ValidateBindings(catalog, selection), Batch.CaptureEnabled(selection)); }
            finally { batch.ReleaseStartupInputs(); }
            if (report.Success) Current = batch.Session;
            return report;
        }

        /// <summary>在清理前撤销公开引用；语言通知期间拒绝同一宿主的停机。</summary>
        /// <exception cref="InvalidOperationException">此宿主正在派发语言变更。</exception>
        public PackReport Stop()
        {
            if (mNotifyingLanguage)
                throw new InvalidOperationException("Stop is not allowed during language change notification.");
            if (State == PackState.Running) Current = null;
            mRuntime ??= new LocalPackRuntime(new Batch(mResourceRoot, mDefaultLanguage, mLanguage, null), Policies);
            return mRuntime.Stop();
        }

        /// <summary>更新语言偏好与当前目录；同步通知结束后才允许再次切换或停机。</summary>
        /// <exception cref="InvalidOperationException">此宿主正在派发语言变更，或所处阶段不允许切换。</exception>
        public void SetLanguage(string language)
        {
            if (mNotifyingLanguage)
                throw new InvalidOperationException("Language change is not allowed during language change notification.");
            if (State is not (PackState.Stopped or PackState.Running))
                throw new InvalidOperationException($"Language change rejected while {State}.");
            mLanguage = LocalizationRules.NormalizeLanguage(language);
            // 目录在通知前已切换语言；异常向外传播，不回滚实际语言或新偏好。
            mNotifyingLanguage = true;
            try { Current?.SetLanguage(mLanguage); }
            finally { mNotifyingLanguage = false; }
        }

        /// <summary>Runtime 的私有组装对象，保存启用清单和每个开始步骤所拥有的状态。</summary>
        private sealed class Batch : ILocalPackHost
        {
            private readonly string mRoot, mDefaultLanguage, mLanguage;
            private Action<string> mTrace;
            private LocalContentDemoBindings mBindings;
            private readonly Dictionary<string, DataPlan> mData = new(StringComparer.Ordinal);
            private readonly List<Func<string, string>> mExtensions = new();
            private Func<ILocalContentLabelService> mLabelFactory;
            private LocalResourceHost mResources;
            private LocalContentDemoArchitecture mArchitecture;
            private WideTableAdapter mWideTables;
            private readonly Dictionary<string, WideTableResult> mTextReports = new(StringComparer.Ordinal);
            private readonly Dictionary<string, TextHit> mResolved = new(StringComparer.Ordinal);
            private readonly Dictionary<string, string> mDisplayLabels = new(StringComparer.Ordinal);
            internal LocalContentDemoSession Session { get; private set; }

            /// <summary>捕获单次启动上下文；不创建 Core 或访问文件。</summary>
            public Batch(string root, string defaultLanguage, string language, LocalContentDemoBindings bindings)
            {
                (mRoot, mDefaultLanguage, mLanguage, mBindings) = (root, defaultLanguage, language, bindings);
                mTrace = bindings?.Trace;
            }

            #region 宿主预检

            /// <summary>由 Runtime 预检按需读取同一启用快照，原始序列只遍历一次。</summary>
            internal static IEnumerable<string> CaptureEnabled(Lazy<HashSet<string>> selection)
            {
                foreach (var id in selection.Value) yield return id;
            }

            /// <summary>在调度前检查启用的本地绑定，再把原清单交给计划检查版本和依赖。</summary>
            internal IEnumerable<BundleManifest> ValidateBindings(IEnumerable<BundleManifest> catalog, Lazy<HashSet<string>> selection)
            {
                if (catalog == null) throw new ArgumentNullException(nameof(catalog));
                if (mBindings == null) throw new ArgumentNullException("bindings");
                var enabled = selection.Value;
                var appliedPaths = new Dictionary<(string Pack, string Key), string>();
                var packs = catalog.ToArray();
                var visited = new HashSet<string>(StringComparer.Ordinal);
                var hasReference = false;
                var hasLabel = false;
                foreach (var bundle in packs)
                foreach (var pack in bundle.Packs)
                {
                    // 重复来源由计划诊断，宿主不应对重复条目二次建立数据计划。
                    if (!enabled.Contains(pack.Id) || !visited.Add(pack.Id)) continue;
                    hasLabel |= CheckServiceBindings(pack);
                    if (mBindings.References.TryGetValue(pack.Id, out var reference))
                    {
                        if (reference == null || string.IsNullOrWhiteSpace(reference.ItemTable) ||
                            string.IsNullOrWhiteSpace(reference.ItemKey) || string.IsNullOrWhiteSpace(reference.TextKeyTable))
                            throw new InvalidOperationException($"Invalid business reference for '{pack.Id}'.");
                        hasReference = true;
                    }
                    foreach (var part in pack.Parts)
                    {
                        var key = (pack.Id, part.Key);
                        switch (part.Kind)
                        {
                            case PartKind.Resource:
                                if (!mBindings.ResourcePaths.TryGetValue(key, out var path) || string.IsNullOrWhiteSpace(path))
                                    throw new InvalidOperationException($"Missing resource mapping for '{pack.Id}' / '{part.Key}'.");
                                appliedPaths.Add(key, path);
                                break;
                            case PartKind.Text:
                                if (!mBindings.TextParts.TryGetValue(key, out var text) || text?.Rows == null || text.Columns == null)
                                    throw new InvalidOperationException($"Missing text binding for '{pack.Id}' / '{part.Key}'.");
                                if (mBindings.TextTargetTables.TryGetValue(part.TargetPackId, out var table) && string.IsNullOrWhiteSpace(table))
                                    throw new InvalidOperationException($"Invalid text target table for '{pack.Id}' / '{part.Key}' / '{part.TargetPackId}'.");
                                break;
                        }
                    }
                    var data = DataPlan.Collect(pack, mBindings.DataParts);
                    if (data != null) mData.Add(pack.Id, data);
                }
                if (hasReference && !hasLabel)
                    throw new InvalidOperationException($"Business references require service '{LabelServiceKey}'.");
                if (visited.Count != 0 && mBindings.LabelResourceKey != null &&
                    !appliedPaths.Keys.Any(key => key.Key == mBindings.LabelResourceKey))
                    throw new InvalidOperationException($"Missing active label resource '{mBindings.LabelResourceKey}'.");
                mResources = new LocalResourceHost(this, mRoot, appliedPaths);
                foreach (var bundle in packs) yield return bundle;
            }

            /// <summary>验证已声明的参考服务有本地实现；不调用工厂，不自行重做赢家裁决。</summary>
            private bool CheckServiceBindings(PackManifest pack)
            {
                var hasLabel = false;
                foreach (var service in pack.Services)
                {
                    var key = (pack.Id, service);
                    if (service == LabelServiceKey)
                    {
                        if (!mBindings.LabelServices.TryGetValue(key, out var factory) || factory == null)
                            throw new InvalidOperationException($"Missing label service binding for '{pack.Id}' / '{service}'.");
                        hasLabel = true;
                    }
                    else if (service == LabelExtensionKey &&
                             (!mBindings.LabelExtensions.TryGetValue(key, out var transform) || transform == null))
                        throw new InvalidOperationException($"Missing label extension binding for '{pack.Id}' / '{service}'.");
                }
                return hasLabel;
            }

            /// <summary>启动结束后释放借用输入和只用于登记的路由；逆序步骤不再依赖这些输入。</summary>
            internal void ReleaseStartupInputs()
            {
                mBindings = null;
                mData.Clear();
                // 停机观测仅由 Core 观察组件持有，不让 Runtime 保留启动回调闭包。
                mTrace = null;
            }

            #endregion

            #region 私有批次与操作

            /// <summary>只选择操作，不修改业务状态；文件步骤沿用现有只读资源宿主。</summary>
            public IPackOperation Prepare(PackStep step) => step.Phase == PackPhase.Mount && step.Part?.Kind == PartKind.Resource
                ? mResources.Prepare(step) : new Step(this, step);

            /// <summary>收下计划选出的工厂或有序扩展；Core 仍未创建。</summary>
            private void SelectService(PackStep step)
            {
                var key = (step.Pack.Id, step.ServiceKey);
                if (step.ServiceKey == LabelServiceKey) mLabelFactory = mBindings.LabelServices[key];
                else mExtensions.Add(mBindings.LabelExtensions[key]);
            }

            /// <summary>按反向步骤释放本批服务描述；不会重复释放 Core 管理的实例。</summary>
            private void ReleaseService(PackStep step)
            {
                if (step.ServiceKey == LabelServiceKey) mLabelFactory = null;
                else mExtensions.RemoveAt(mExtensions.Count - 1);
            }

            /// <summary>在资源挂接后建立 Core；仅在 Core 初始化完成且仍可用时创建私有会话。</summary>
            private void InitializeArchitecture()
            {
                var text = new LocalizationCatalog(mDefaultLanguage);
                text.SetLanguage(mLanguage);
                // 先持有架构再借用文件/调用 Init，半途失败也由同一个步骤清理。
                mArchitecture = new LocalContentDemoArchitecture(text, mLabelFactory, mExtensions.ToArray(), mTrace);
                string label = null;
                if (mBindings.LabelResourceKey != null)
                {
                    if (!mResources.TryBorrow(mBindings.LabelResourceKey, out var stream))
                        throw new InvalidOperationException($"Label resource '{mBindings.LabelResourceKey}' is not mounted.");
                    // 这个局部读取是引用方，不取得文件所有权；不把流放进公开会话。
                    using var reader = new StreamReader(stream, Encoding.UTF8, true, 1024, leaveOpen: true);
                    label = reader.ReadLine();
                }
                mArchitecture.Initialize();
                mArchitecture.EnsureStartupReady();
                mWideTables = new WideTableAdapter(text);
                Session = new LocalContentDemoSession(mArchitecture, label, mTextReports, mResolved, mDisplayLabels);
            }

            /// <summary>撤销私有引用、关停 Core 后释放服务占用；保留内层清理原因。</summary>
            private void ReleaseArchitecture()
            {
                var architecture = mArchitecture;
                mArchitecture = null;
                mWideTables = null;
                Session = null;
                try { architecture?.DisposeBatch(); }
                catch (InvalidOperationException error) when (error.InnerException != null)
                {
                    throw new InvalidOperationException($"{error.Message} {error.InnerException.Message}", error);
                }
            }

            /// <summary>每包只登记一次；确认 Core 仍可用后才调用阶段观察者。</summary>
            private void MountData(PackStep step)
            {
                var data = mData[step.Pack.Id];
                if (step.Part.Key != data.FirstPart) return;
                var result = mArchitecture.Tables.RegisterDataPack(data.Entry, data.Source);
                if (!result.Accepted)
                    throw new InvalidOperationException($"Data pack '{step.Pack.Id}' rejected [{result.Diagnostic.Code}]: {result.Diagnostic.Message}");
                var failures = result.Tables.Where(table => table.Status == DataPackTableStatus.Failed)
                    .Select(table => $"'{step.Pack.Id}' / '{data.Owners[table.TableName]}' / '{table.TableName}' [{table.Diagnostic.Code}]: {table.Diagnostic.Message}")
                    .ToArray();
                if (failures.Length != 0) throw new InvalidOperationException("Table failed: " + string.Join("; ", failures));
                mArchitecture.EnsureStartupReady();
                mTrace?.Invoke($"data:{step.Pack.Id}");
            }

            /// <summary>从合并数据绑定目标有效行；Core 仍在役时才保留本表诊断。</summary>
            private void MountText(PackStep step, string tableId)
            {
                var target = step.Part.TargetPackId;
                var input = mBindings.TextParts[(step.Pack.Id, step.Part.Key)];
                if (mBindings.TextTargetTables.TryGetValue(target, out var targetTable))
                    mWideTables.BindTarget(target, mArchitecture.Tables.GetTable<LocalContentDemoTextKeyRow>(targetTable));
                // 输入必须已按目标分片；适配器拒绝不属于此目标的完整键，不忽略余行。
                var result = mWideTables.Register(step.Pack.Id, tableId, input.TableName, new[] { target },
                    step.Pack.Priority, new TextRows(input.Rows), row => row?.Key, input.Columns.ToArray());
                if (!result.Success) throw new InvalidOperationException(result.Error);
                mArchitecture.EnsureStartupReady();
                mTextReports.Add(tableId, result);
                mTrace?.Invoke($"text:{tableId}");
            }

            /// <summary>只撤销本 Part 的表和报告，不损及同来源兄弟表。</summary>
            private void ReleaseText(string source, string tableId)
            {
                mTextReports.Remove(tableId);
                mArchitecture.Text.RemoveTable(source, tableId);
            }

            /// <summary>读最终物品行、标签行与有效译文；完成业务回调后才保留解析结果。</summary>
            private void Resolve(PackManifest pack)
            {
                if (mBindings.References.TryGetValue(pack.Id, out var reference))
                {
                    var tables = mArchitecture.Tables;
                    var item = tables.GetTable<LocalContentDemoItemRow>(reference.ItemTable)?.Get(reference.ItemKey);
                    if (item == null)
                        throw new InvalidOperationException($"Missing item row '{reference.ItemTable}' / '{reference.ItemKey}'.");
                    if (!tables.TryResolveReference<LocalContentDemoTextKeyRow>(reference.ItemTable, reference.ItemKey,
                            "label", reference.TextKeyTable, item.LabelKey, out _))
                        throw new InvalidOperationException($"Missing label row '{reference.TextKeyTable}' / '{item.LabelKey}'.");
                    if (!mArchitecture.Text.TryResolve(item.LabelKey, out var hit))
                        throw new InvalidOperationException($"Missing item text '{item.LabelKey}'.");
                    var label = mArchitecture.FormatLabel(hit.Text);
                    mResolved.Add(pack.Id, hit);
                    mDisplayLabels.Add(pack.Id, label);
                }
                mTrace?.Invoke($"resolve:{pack.Id}");
            }

            /// <summary>每个已入栈步骤拥有自己的补偿；首个业务步骤额外拥有 Core。</summary>
            private sealed class Step : IPackOperation
            {
                private readonly Batch mBatch;
                private readonly PackStep mStep;
                private bool mOwnsArchitecture, mSelected, mResolved, mSubscribed;
                private string mTextId;

                /// <summary>只保存步骤与批次，不做登记或初始化。</summary>
                public Step(Batch batch, PackStep step) => (mBatch, mStep) = (batch, step);

                /// <summary>执行并记录本步的补偿归属；Core 失效必须在 Apply 返回前报告。</summary>
                public void Apply()
                {
                    if (mStep.Phase == PackPhase.RegisterService)
                    {
                        mBatch.SelectService(mStep);
                        mSelected = true;
                        return;
                    }
                    if (mBatch.mArchitecture == null)
                    {
                        mOwnsArchitecture = true;
                        mBatch.InitializeArchitecture();
                    }
                    switch (mStep.Phase)
                    {
                        case PackPhase.Mount when mStep.Part.Kind == PartKind.Data:
                            mBatch.MountData(mStep);
                            break;
                        case PackPhase.Mount when mStep.Part.Kind == PartKind.Text:
                            mTextId = $"{mStep.Pack.Id}:{mStep.Part.Key}";
                            mBatch.MountText(mStep, mTextId);
                            break;
                        case PackPhase.Resolve:
                            mResolved = true;
                            mBatch.Resolve(mStep.Pack);
                            break;
                        case PackPhase.Start:
                            var observer = mBatch.mArchitecture.Observer;
                            if (!observer.Subscribed)
                            {
                                mSubscribed = true;
                                observer.Subscribe();
                                mBatch.mArchitecture.EnsureStartupReady();
                            }
                            mBatch.mTrace?.Invoke($"start:{mStep.Pack.Id}");
                            break;
                    }
                    // 包括最后一个 Start 的观察回调；Runtime 此时仍可逆序撤销。
                    mBatch.mArchitecture.EnsureStartupReady();
                }

                /// <summary>撤销本步骤与其持有的 Core，保留同一步两处清理都失败的原因。</summary>
                public void Dispose()
                {
                    Exception stepError = null;
                    try
                    {
                        if (mSubscribed) mBatch.mArchitecture.Observer.Unsubscribe();
                        if (mResolved)
                        {
                            mBatch.mResolved.Remove(mStep.Pack.Id);
                            mBatch.mDisplayLabels.Remove(mStep.Pack.Id);
                        }
                        if (mTextId != null) mBatch.ReleaseText(mStep.Pack.Id, mTextId);
                        if (mSelected) mBatch.ReleaseService(mStep);
                    }
                    catch (Exception error) when (mOwnsArchitecture)
                    {
                        stepError = error;
                        throw;
                    }
                    finally
                    {
                        if (mOwnsArchitecture)
                        {
                            try { mBatch.ReleaseArchitecture(); }
                            catch (Exception error) when (stepError != null)
                            {
                                throw new AggregateException("Content step and architecture cleanup failed.", stepError, error);
                            }
                        }
                    }
                }
            }

            #endregion
        }

        #region Data Part 与译表输入适配

        /// <summary>一个包的 Data Part 汇总，原样保留来源 ID、优先级与表归属。</summary>
        private sealed class DataPlan
        {
            internal readonly string FirstPart;
            internal readonly DataPackEntry Entry;
            internal readonly IDataPackDataSource Source;
            internal readonly Dictionary<string, string> Owners;

            /// <summary>固定表声明和数据源；仅在不同 Part 使用不同源时建立按表路由。</summary>
            private DataPlan(PackManifest pack, string firstPart, List<DataPackTableDeclaration> tables,
                Dictionary<string, string> owners, Dictionary<string, IDataPackDataSource> inputs)
            {
                FirstPart = firstPart;
                Entry = new DataPackEntry(new DataPackId(pack.Id), pack.Priority, tables.ToArray());
                Owners = owners;
                var firstSource = inputs[tables[0].TableName];
                Source = inputs.Values.All(source => ReferenceEquals(source, firstSource)) ? firstSource : new PartDataSource(inputs);
            }

            /// <summary>收集每个 Part 的表，重复或缺绑定在加载前拒绝；无 Data Part 则返回空。</summary>
            internal static DataPlan Collect(PackManifest pack,
                IReadOnlyDictionary<(string Pack, string Key), LocalContentDemoDataPart> bindings)
            {
                string firstPart = null;
                var tables = new List<DataPackTableDeclaration>();
                var owners = new Dictionary<string, string>(StringComparer.Ordinal);
                var inputs = new Dictionary<string, IDataPackDataSource>(StringComparer.Ordinal);
                foreach (var part in pack.Parts)
                {
                    if (part.Kind != PartKind.Data) continue;
                    firstPart ??= part.Key;
                    if (!bindings.TryGetValue((pack.Id, part.Key), out var binding) || binding?.Source == null || binding.Tables.Count == 0)
                        throw new InvalidOperationException($"Missing data binding for '{pack.Id}' / '{part.Key}'.");
                    foreach (var table in binding.Tables)
                    {
                        var name = table?.TableName;
                        if (string.IsNullOrWhiteSpace(name))
                            throw new InvalidOperationException($"Missing table name for '{pack.Id}' / '{part.Key}'.");
                        if (owners.TryGetValue(name, out var owner))
                            throw new InvalidOperationException($"Duplicate table '{name}' in '{pack.Id}' / '{owner}' and '{part.Key}'.");
                        owners.Add(name, part.Key);
                        inputs.Add(name, binding.Source);
                        tables.Add(table);
                    }
                }
                return firstPart == null ? null : new DataPlan(pack, firstPart, tables, owners, inputs);
            }
        }

        /// <summary>供同包多 Part 一次登记用的私有按表路由，不读文件也不拥有源。</summary>
        private sealed class PartDataSource : IDataPackDataSource
        {
            private readonly IReadOnlyDictionary<string, IDataPackDataSource> mInputs;

            /// <summary>记录已验证的唯一表归属。</summary>
            public PartDataSource(IReadOnlyDictionary<string, IDataPackDataSource> inputs) => mInputs = inputs;

            /// <summary>按表转发原始包 ID；缺表返回 Config 约定的空引用，不尝试其他来源。</summary>
            public JSONNode Load(DataPackId packId, string dataName) =>
                mInputs.TryGetValue(dataName, out var source) ? source.Load(packId, dataName) : null;
        }

        /// <summary>只为宽表适配器保留原始行次序和重复项，不承担 Config 合并或废除语义。</summary>
        private sealed class TextRows : ITableReader<LocalContentDemoTextRow>
        {
            private readonly IReadOnlyList<LocalContentDemoTextRow> mRows;
            public int Count => mRows.Count;
            public int TotalCount => Count;

            /// <summary>借用当前译表输入，视图仅在本次注册中使用。</summary>
            public TextRows(IReadOnlyList<LocalContentDemoTextRow> rows) => mRows = rows;

            /// <summary>查询输入中是否存在此键。</summary>
            public bool Contains(string rowKey) => TryGet(rowKey, out _);

            /// <summary>译表输入没有废除记录。</summary>
            public bool IsVoid(string rowKey) => false;

            /// <summary>查找输入中的首个匹配；唯一性在注册时检验。</summary>
            public LocalContentDemoTextRow Get(string rowKey) => mRows.FirstOrDefault(row => row != null && row.Key == rowKey);

            /// <summary>命中时输出原输入行，否则返回空。</summary>
            public bool TryGet(string rowKey, out LocalContentDemoTextRow row) => (row = Get(rowKey)) != null;

            /// <summary>复制行序列而不复制行对象，保留适配器诊断重复键所需信息。</summary>
            public void CopyRowsTo(List<LocalContentDemoTextRow> destination)
            {
                if (destination == null) throw new ArgumentNullException(nameof(destination));
                destination.Clear();
                destination.AddRange(mRows);
            }
        }

        #endregion
    }

    /// <summary>成功批次的业务查询。表、文本和服务仅在宿主当前会话内借用。</summary>
    public sealed class LocalContentDemoSession
    {
        private readonly LocalContentDemoArchitecture mArchitecture;
        public ArchitectureState State => mArchitecture.State;
        public ILocalizationReader Text { get; }
        public ILocalContentLabelService LabelService => mArchitecture.GetUtility<ILocalContentLabelService>();
        public string ResourceLabel { get; }
        public IReadOnlyDictionary<string, WideTableResult> TextReports { get; }
        public IReadOnlyDictionary<string, TextHit> ResolvedText { get; }
        public IReadOnlyDictionary<string, string> DisplayLabels { get; }
        public int LanguageChangeCount => mArchitecture.Observer.ChangeCount;

        /// <summary>包装架构查询与只读诊断视图；解析结果为启动语言的快照。</summary>
        internal LocalContentDemoSession(LocalContentDemoArchitecture architecture, string resourceLabel,
            Dictionary<string, WideTableResult> textReports, Dictionary<string, TextHit> resolvedText,
            Dictionary<string, string> displayLabels)
        {
            mArchitecture = architecture;
            Text = new TextReader(architecture.Text);
            ResourceLabel = resourceLabel;
            TextReports = new ReadOnlyDictionary<string, WideTableResult>(textReports);
            ResolvedText = new ReadOnlyDictionary<string, TextHit>(resolvedText);
            DisplayLabels = new ReadOnlyDictionary<string, string>(displayLabels);
        }

        /// <summary>从当前批次按表名和精确行类型借用 Config 只读表。</summary>
        public ITableReader<TRow> GetTable<TRow>(string tableName) => mArchitecture.Tables.GetTable<TRow>(tableName);

        /// <summary>由宿主更新已发布查询目录，不重算启动时引用快照。</summary>
        internal void SetLanguage(string language) => mArchitecture.Text.SetLanguage(language);

        /// <summary>只公开当前目录的查询及语言通知，不暴露目录或注册器实例。</summary>
        private sealed class TextReader : ILocalizationReader
        {
            private readonly ILocalizationReader mReader;
            public string Language => mReader.Language;
            public string DefaultLanguage => mReader.DefaultLanguage;

            /// <summary>借用本批目录的读接口，不复制文本或语言状态。</summary>
            internal TextReader(ILocalizationReader reader) => mReader = reader;

            /// <summary>直接转发订阅及退订，保持原目录的同步通知语义。</summary>
            public event Action<LanguageChangedEvent> LanguageChanged
            {
                add => mReader.LanguageChanged += value;
                remove => mReader.LanguageChanged -= value;
            }

            /// <summary>读取译文；缺失时沿用原目录的记录和回退。</summary>
            public string Get(string key) => mReader.Get(key);

            /// <summary>尝试读取译文，不记录缺失。</summary>
            public bool TryGet(string key, out string text) => mReader.TryGet(key, out text);

            /// <summary>判断当前语言链中是否有可用译文。</summary>
            public bool Has(string key) => mReader.Has(key);

            /// <summary>沿用原目录对命中译文的格式化及缺失回退。</summary>
            public string Format(string key, params object[] args) => mReader.Format(key, args);

            /// <summary>尝试取得译文及其语言、来源和表身份。</summary>
            public bool TryResolve(string key, out TextHit hit) => mReader.TryResolve(key, out hit);
        }
    }

    /// <summary>批次私有 Core 架构：注册实际组件，数据与业务引用不在 Init 内解析。</summary>
    internal sealed class LocalContentDemoArchitecture : Architecture
    {
        // 只仲裁此样例宿主的服务；引用身份避免受自定义相等性影响，弱键不留住已不可达的故障实例。
        private static readonly ConditionalWeakTable<ILocalContentLabelService, object> LabelServiceClaims = new();
        private static readonly object ClaimMarker = new();
        private Func<ILocalContentLabelService> mLabelFactory;
        private ILocalContentLabelService mClaimedLabelService;
        private LabelExtensions mExtensions;
        internal readonly TableModel Tables = new();
        internal readonly LocalizationCatalog Text;
        internal readonly LanguageObserver Observer;
        public override string ArchitectureType => "LocalContentDemo";

        /// <summary>准备批次组件，尚不调用服务工厂或注册 Core 契约。</summary>
        internal LocalContentDemoArchitecture(LocalizationCatalog text, Func<ILocalContentLabelService> labelFactory,
            Func<string, string>[] extensions, Action<string> trace)
        {
            Text = text;
            mLabelFactory = labelFactory;
            mExtensions = new LabelExtensions(extensions);
            Observer = new LanguageObserver(text, trace);
        }

        /// <summary>在 Core 冻结前独占并注册赢家，同时注册默认组件和唯一扩展聚合。</summary>
        protected override void RegisterComponents()
        {
            RegisterCoreDefaults();
            RegisterModel(Tables);
            var factory = mLabelFactory;
            mLabelFactory = null;
            if (factory != null)
            {
                var service = factory() ?? throw new InvalidOperationException("The selected label service factory returned null.");
                ClaimLabelService(service);
                RegisterUtility<ILocalContentLabelService>(service);
            }
            RegisterService(mExtensions);
            RegisterService(Observer);
        }

        /// <summary>按引用独占工厂实例；在读取实例属性前占用，以拒绝初始化期间的跨宿主重入。</summary>
        private void ClaimLabelService(ILocalContentLabelService service)
        {
            lock (LabelServiceClaims)
            {
                if (LabelServiceClaims.TryGetValue(service, out _))
                    throw new InvalidOperationException("The selected label service is already owned by a content batch.");
                LabelServiceClaims.Add(service, ClaimMarker);
                mClaimedLabelService = service;
            }
            if (service.Initialized || service is IBelongToArchitecture owned && owned.Architecture != null)
                throw new InvalidOperationException("The selected label service is already in use.");
        }

        /// <summary>按 Core 规则完成清理；清理失败时不允许其他批次重新取得同一服务。</summary>
        internal void DisposeBatch()
        {
            Dispose();
            var service = mClaimedLabelService;
            if (service == null) return;
            LabelServiceClaims.Remove(service);
            mClaimedLabelService = null;
        }

        /// <summary>阻止失效或等待关停的 Core 穿过启动步骤的提交边界。</summary>
        internal void EnsureStartupReady()
        {
            if (State != ArchitectureState.Initialized || ((IArchitectureLifecycleCoordinator)this).IsClosing)
                throw new InvalidOperationException($"The content architecture must remain Initialized and open during startup (state: {State}).");
        }

        /// <summary>用已注册赢家处理文本；赢家使架构失效时不再执行扩展。</summary>
        internal string FormatLabel(string text)
        {
            var label = GetUtility<ILocalContentLabelService>().FormatLabel(text);
            EnsureStartupReady();
            return GetService<LabelExtensions>().Apply(label);
        }

        /// <summary>一个 Core 契约持有内容计划顺序下的所有标签扩展。</summary>
        private sealed class LabelExtensions : AbstractService
        {
            private Func<string, string>[] mTransforms;

            /// <summary>接收批次自己的有序扩展数组。</summary>
            internal LabelExtensions(Func<string, string>[] transforms) => mTransforms = transforms;

            /// <summary>扩展列表已经构建；Core 初始化不求值业务文本。</summary>
            protected override void OnInit() { }

            /// <summary>释放扩展委托的批次引用。</summary>
            protected override void OnDeinit() => mTransforms = Array.Empty<Func<string, string>>();

            /// <summary>按计划依序转换，并在每次外部回调返回后确认 Core 仍可启动。</summary>
            internal string Apply(string text)
            {
                // 回调可关停 Core 并使组件脱离；校验使用回调前的所有者。
                var owner = (LocalContentDemoArchitecture)Architecture;
                foreach (var transform in mTransforms)
                {
                    text = transform(text);
                    owner.EnsureStartupReady();
                }
                return text;
            }
        }

        /// <summary>有真实 Core 生命周期与文本语言订阅的样例业务组件。</summary>
        internal sealed class LanguageObserver : AbstractService
        {
            private readonly LocalizationCatalog mText;
            private Action<string> mTrace;
            internal bool Subscribed { get; private set; }
            internal int ChangeCount { get; private set; }

            /// <summary>保存本批目录及观测回调，不进行订阅。</summary>
            internal LanguageObserver(LocalizationCatalog text, Action<string> trace) => (mText, mTrace) = (text, trace);

            /// <summary>观察 Core 初始化；不读取尚未挂接的数据或文本。</summary>
            protected override void OnInit() => mTrace?.Invoke("core.init");

            /// <summary>兜底退订，记录 Core 清理并释放观测委托。</summary>
            protected override void OnDeinit()
            {
                try { Unsubscribe(); }
                finally
                {
                    var trace = mTrace;
                    mTrace = null;
                    trace?.Invoke("core.deinit");
                }
            }

            /// <summary>在第一个 Start 步订阅目录；先记状态，让半途失败可撤销。</summary>
            internal void Subscribe()
            {
                mText.LanguageChanged += OnLanguageChanged;
                Subscribed = true;
                mTrace?.Invoke("subscribe");
            }

            /// <summary>只退订本实例已建立的回调；观察回调抛错也不留下订阅。</summary>
            internal void Unsubscribe()
            {
                if (!Subscribed) return;
                Subscribed = false;
                mText.LanguageChanged -= OnLanguageChanged;
                mTrace?.Invoke("unsubscribe");
            }

            /// <summary>记录本批运行期间实际收到的语言变更次数。</summary>
            private void OnLanguageChanged(LanguageChangedEvent change) => ChangeCount++;
        }
    }
}
