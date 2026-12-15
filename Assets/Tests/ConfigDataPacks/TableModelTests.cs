using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Luban.SimpleJSON;
using NUnit.Framework;

namespace NexusFramework.Config.Tests
{
    public sealed class TableModelTests
    {
        private const string ItemTable = "tbitem";
        private const string EffectTable = "tbeffect";
        private const string ItemKey = "core:item.tonic";
        private const string EffectKey = "core:effect.probe";
        private static readonly DataPackColumn[] sItemColumns =
        {
            new("ID", DataPackColumnType.String),
            new("is_void", DataPackColumnType.Boolean),
            new("stack_limit", DataPackColumnType.Int32)
        };
        private static readonly DataPackColumn[] sEffectColumns =
        {
            new("ID", DataPackColumnType.String),
            new("is_void", DataPackColumnType.Boolean),
            new("item_key", DataPackColumnType.String),
            new("damage", DataPackColumnType.Int32)
        };
        private static readonly DataPackRowBinding sItems = DataPackRowBinding.Create(sItemColumns, ItemRow.Deserialize);
        private static readonly DataPackRowBinding sEffects = DataPackRowBinding.Create(sEffectColumns, EffectRow.Deserialize);
        private MemoryDataPackSource mMemory;
        private ConfigTestArchitecture mArchitecture;
        private TableModel Model => mArchitecture.GetModel<TableModel>();

        [SetUp]
        public void SetUp()
        {
            mMemory = new MemoryDataPackSource();
            mArchitecture = new ConfigTestArchitecture(mMemory);
            mArchitecture.Initialize();
        }

        [TearDown]
        public void TearDown() => mArchitecture.Dispose();

        [Test]
        public void StandaloneHostMergesTenBaseRowsWithStableSamePriorityOrder()
        {
            var baseRows = new[] { Item(ItemKey, 12), Item("core:item.ring", 1) }
                .Concat(Enumerable.Range(0, 8).Select(i => Item($"core:item.base_{i}", 1))).ToArray();
            Assert.That(Register("core", 0, ItemTable, sItems, Rows(baseRows)).Status, Is.EqualTo(DataPackTableStatus.Created));
            var view = Model.GetTable<ItemRow>(ItemTable);
            Assert.That(view.Count, Is.EqualTo(10));
            Assert.That(view.Get(ItemKey).StackLimit, Is.EqualTo(12));

            Assert.That(Register("com.acme", 10, ItemTable, null, Rows(Item(ItemKey, 24), Item("com.acme:item.elixir", 8))).Status,
                Is.EqualTo(DataPackTableStatus.Merged));
            Assert.That(view.Count, Is.EqualTo(11));
            Assert.That(view.Get(ItemKey).StackLimit, Is.EqualTo(24));
            Register("com.a", 10, ItemTable, null, Rows(Item(ItemKey, 30), Item("com.a:item.ring", 2)));
            Register("com.b", 10, ItemTable, null, Rows(Item(ItemKey, 36), Item("com.b:item.ring", 3)));

            Assert.That(Model.GetTable<ItemRow>(ItemTable), Is.SameAs(view));
            Assert.That(view.Get(ItemKey).StackLimit, Is.EqualTo(36));
            Assert.That(view.Get("core:item.ring").StackLimit, Is.EqualTo(1));
            Assert.That(view.Get("com.a:item.ring").StackLimit, Is.EqualTo(2));
            Assert.That(view.Get("com.b:item.ring").StackLimit, Is.EqualTo(3));
            Assert.That(view.Count, Is.EqualTo(13));
        }

        [Test]
        public void VoidingAndRestoringKeepsIdentityAndDoesNotMutateAnOldBuffer()
        {
            Register("core", 0, ItemTable, sItems, Rows(Item(ItemKey, 12)));
            var view = Model.GetTable<ItemRow>(ItemTable);
            var buffer = new List<ItemRow>();
            view.CopyRowsTo(buffer);
            var oldRow = buffer[0];
            Register("com.dlc", 10, ItemTable, null, Rows(Item(ItemKey, 12, true)));

            Assert.That(view.TotalCount, Is.EqualTo(1));
            Assert.That(view.Count, Is.Zero);
            Assert.That(view.Contains(ItemKey), Is.False);
            Assert.That(view.IsVoid(ItemKey), Is.True);
            Assert.That(view.IsVoid("core:item.missing"), Is.False);
            Assert.That(view.Get(ItemKey), Is.Null);
            Assert.That(view.TryGet(ItemKey, out var hidden), Is.False);
            Assert.That(hidden, Is.Null);
            Assert.That(buffer[0], Is.SameAs(oldRow));
            view.CopyRowsTo(buffer);
            Assert.That(buffer, Is.Empty);

            Register("com.mod", 11, ItemTable, null, Rows(Item(ItemKey, 48)));
            view.CopyRowsTo(buffer);
            Assert.That(buffer.Select(row => row.StackLimit), Is.EqualTo(new[] { 48 }));
            Assert.That(oldRow.StackLimit, Is.EqualTo(12));
            Assert.That(view.Count, Is.EqualTo(1));
            Assert.That(view.TotalCount, Is.EqualTo(1));
            Assert.That(view.IsVoid(ItemKey), Is.False);
        }

        [Test]
        public void PreflightRejectionsNeverLoadOrAdvanceAndAcceptedFailureKeepsPriority()
        {
            var input = new ProbeSource((_, _) => null);
            AssertRejected(Model.RegisterDataPack(Entry("com.empty", 50), input), DataPackDiagnosticCode.EmptyPack);
            AssertRejected(Model.RegisterDataPack(new DataPackEntry(default, 50, Table(ItemTable, sItems)), input), DataPackDiagnosticCode.InvalidPackId);
            Assert.That(input.Loads, Is.Zero);
            var accepted = Model.RegisterDataPack(Entry("com.broken", 20, Table(ItemTable, sItems)), input);
            Assert.That(accepted.Accepted, Is.True);
            Assert.That(accepted.Tables.Single().Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.MissingTableData));
            AssertRejected(Model.RegisterDataPack(Entry("com.broken", 20, Table(ItemTable, sItems)), input), DataPackDiagnosticCode.AlreadyRegistered);
            var late = Model.RegisterDataPack(Entry("com.lower", 15, Table(ItemTable, sItems)), input);
            AssertRejected(late, DataPackDiagnosticCode.OutOfOrder);
            Assert.That(late.Diagnostic.Priority, Is.EqualTo(15));
            Assert.That(input.Loads, Is.EqualTo(1));
            Assert.That(Register("com.lower", 20, ItemTable, sItems, Rows(Item("com.lower:item.first", 1))).Status,
                Is.EqualTo(DataPackTableStatus.Created));
        }

        [Test]
        public void LateInvalidRowLeavesExistingTableUntouchedAndSiblingCommits()
        {
            Register("core", 0, ItemTable, sItems, Rows(Item(ItemKey, 12)));
            var view = Model.GetTable<ItemRow>(ItemTable);
            var original = view.Get(ItemKey);
            var broken = Item("com.dlc:item.broken", 1);
            broken.Remove("is_void");
            Put("com.dlc", ItemTable, Rows(Item(ItemKey, 99), broken));
            Put("com.dlc", EffectTable, Rows(Effect("com.dlc:effect.probe", ItemKey, 3)));
            var result = Model.RegisterDataPack(Entry("com.dlc", 1, Table(ItemTable), Table(EffectTable, sEffects)));

            Assert.That(result.Accepted, Is.True);
            var failure = result.Tables[0].Diagnostic;
            Assert.That(failure.Code, Is.EqualTo(DataPackDiagnosticCode.MissingColumn));
            Assert.That(failure.TableName, Is.EqualTo(ItemTable));
            Assert.That(failure.PackId.Value, Is.EqualTo("com.dlc"));
            Assert.That(failure.RowIndex, Is.EqualTo(1));
            Assert.That(failure.RowKey, Is.EqualTo("com.dlc:item.broken"));
            Assert.That(failure.Column, Is.EqualTo("is_void"));
            Assert.That(view.Get(ItemKey), Is.SameAs(original));
            Assert.That(view.TotalCount, Is.EqualTo(1));
            Assert.That(result.Tables[1].Status, Is.EqualTo(DataPackTableStatus.Created));
            Assert.That(Model.GetTable<EffectRow>(EffectTable).Get("com.dlc:effect.probe").Damage, Is.EqualTo(3));
        }

        [Test]
        public void DuplicateTableIsRejectedBeforeThatTableLoads()
        {
            var input = new ProbeSource((_, _) => Rows());
            var result = Model.RegisterDataPack(Entry("core", 0, Table(ItemTable, sItems), Table(ItemTable, sItems),
                Table(EffectTable, sEffects)), input);
            Assert.That(result.Tables.Select(table => table.Status), Is.EqualTo(new[] { DataPackTableStatus.Failed, DataPackTableStatus.Created }));
            Assert.That(result.Tables[0].Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.DuplicateTable));
            Assert.That(input.Loads, Is.EqualTo(1));
            Assert.That(Model.GetTable<ItemRow>(ItemTable), Is.Null);
        }

        [Test]
        public void MissingJsonNullAndEmptyDataHaveDifferentOutcomesAndNoSourceFallback()
        {
            Put("core", ItemTable, Rows(Item(ItemKey, 12)));
            var explicitSource = new MemoryDataPackSource();
            explicitSource.SetTable(Id("core"), EffectTable, JSON.Parse("null"));
            explicitSource.SetTable(Id("core"), "tbempty", Rows());
            var result = Model.RegisterDataPack(Entry("core", 0, Table(ItemTable, sItems), Table(EffectTable, sEffects),
                Table("tbempty", sItems)), explicitSource);
            Assert.That(result.Tables[0].Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.MissingTableData));
            Assert.That(result.Tables[1].Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.InvalidTableData));
            Assert.That(result.Tables[2].Status, Is.EqualTo(DataPackTableStatus.Created));
            Assert.That(Model.GetTable<ItemRow>("tbempty").Count, Is.Zero);
            Assert.That(Model.GetTable<ItemRow>(ItemTable), Is.Null);
        }

        [Test]
        public void SameSchemaKeepsFirstStorageAndRejectsDriftEvenForEmptyPayload()
        {
            Register("core", 0, ItemTable, sItems, Rows(Item(ItemKey, 12)));
            var sameSchema = DataPackRowBinding.Create(sItemColumns, _ => "Unused decoder");
            Assert.That(Register("com.compatible", 1, ItemTable, sameSchema, Rows(Item(ItemKey, 24))).Status,
                Is.EqualTo(DataPackTableStatus.Merged));
            Assert.That(Model.GetTable<ItemRow>(ItemTable).Get(ItemKey).StackLimit, Is.EqualTo(24));
            Assert.That(Model.TryGetTable<string>(ItemTable, out _), Is.False);
            var changed = DataPackRowBinding.Create(sItemColumns.Select(column => column.Name == "stack_limit"
                ? new DataPackColumn(column.Name, DataPackColumnType.String) : column), ItemRow.Deserialize);
            var drift = Register("com.changed", 2, ItemTable, changed, Rows());
            Assert.That(drift.Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.IncompatibleSchema));
            Assert.That(drift.Diagnostic.Column, Is.EqualTo("stack_limit"));
            var newWithoutType = Register("com.untyped", 2, EffectTable, null, Rows());
            Assert.That(newWithoutType.Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.TableNotDefined));
        }

        [TestCase("unlisted.mod:item.tonic", DataPackDiagnosticCode.UnknownNamespace)]
        [TestCase("core:item.missing", DataPackDiagnosticCode.ForeignRowNotFound)]
        [TestCase("com.dlc:item:tonic", DataPackDiagnosticCode.InvalidRowKey)]
        [TestCase("com.dlc:Item.tonic", DataPackDiagnosticCode.InvalidRowKey)]
        public void InvalidOwnershipDoesNotChangeTheTable(string key, DataPackDiagnosticCode expected)
        {
            Register("core", 0, ItemTable, sItems, Rows(Item(ItemKey, 12)));
            var failure = Register("com.dlc", 1, ItemTable, null, Rows(Item(ItemKey, 24), Item(key, 10))).Diagnostic;
            Assert.That(failure.Code, Is.EqualTo(expected));
            Assert.That(failure.RowKey, Is.EqualTo(key));
            Assert.That(Model.GetTable<ItemRow>(ItemTable).Get(ItemKey).StackLimit, Is.EqualTo(12));
        }

        [TestCase("\"24\"")]
        [TestCase("24.5")]
        [TestCase("2147483648")]
        [TestCase("null")]
        public void IntegerColumnsDoNotCoerceInvalidValues(string raw)
        {
            var row = Item(ItemKey, 12);
            row["stack_limit"] = JSON.Parse(raw);
            var failure = Register("core", 0, ItemTable, sItems, Rows(row)).Diagnostic;
            Assert.That(failure.Code, Is.EqualTo(DataPackDiagnosticCode.InvalidColumnValue));
            Assert.That(failure.Column, Is.EqualTo("stack_limit"));
            Assert.That(Model.GetTable<ItemRow>(ItemTable), Is.Null);
        }

        [Test]
        public void ExtraColumnAndDuplicateRowRejectTheEntireTable()
        {
            var extra = Item(ItemKey, 12);
            extra["extra"] = "unexpected";
            var failure = Register("core", 0, ItemTable, sItems, Rows(extra)).Diagnostic;
            Assert.That(failure.Code, Is.EqualTo(DataPackDiagnosticCode.UnexpectedColumn));
            Assert.That(failure.Column, Is.EqualTo("extra"));
            var duplicate = Register("com.dlc", 1, ItemTable, sItems,
                Rows(Item("com.dlc:item.tonic", 12), Item("com.dlc:item.tonic", 24))).Diagnostic;
            Assert.That(duplicate.Code, Is.EqualTo(DataPackDiagnosticCode.DuplicateRowKey));
            Assert.That(duplicate.RowIndex, Is.EqualTo(1));
            Assert.That(Model.GetTable<ItemRow>(ItemTable), Is.Null);
        }

        [Test]
        public void ReferencesUseEffectiveRowsAndRecordOneWarningPerFailureContext()
        {
            Put("core", ItemTable, Rows(Item(ItemKey, 12)));
            Put("core", EffectTable, Rows(Effect(EffectKey, ItemKey, 3)));
            Model.RegisterDataPack(Entry("core", 0, Table(ItemTable, sItems), Table(EffectTable, sEffects)));
            var effect = Model.GetTable<EffectRow>(EffectTable).Get(EffectKey);
            Register("com.patch", 1, ItemTable, null, Rows(Item(ItemKey, 24)));
            Assert.That(Model.TryResolveReference<ItemRow>(EffectTable, EffectKey, "item_key", ItemTable, effect.ItemKey, out var item), Is.True);
            Assert.That(item.StackLimit, Is.EqualTo(24));
            Register("com.remove", 2, ItemTable, null, Rows(Item(ItemKey, 24, true)));
            for (var i = 0; i < 2; i++)
                Assert.That(Model.TryResolveReference<ItemRow>(EffectTable, EffectKey, "item_key", ItemTable, effect.ItemKey, out _), Is.False);
            Assert.That(Model.TryResolveReference<ItemRow>(EffectTable, EffectKey, "item_key", ItemTable, "core:item.missing", out _), Is.False);
            Assert.That(Model.TryResolveReference<ItemRow>(EffectTable, EffectKey, "item_key", "tbmissing", ItemKey, out _), Is.False);
            Assert.That(Model.TryResolveReference<EffectRow>(EffectTable, EffectKey, "item_key", ItemTable, ItemKey, out _), Is.False);
            var diagnostics = new List<DataPackDiagnostic>();
            Model.CopyDiagnosticsTo(diagnostics);
            Assert.That(diagnostics.Select(diagnostic => diagnostic.Code), Is.EqualTo(new[]
            {
                DataPackDiagnosticCode.RowVoided, DataPackDiagnosticCode.RowNotFound,
                DataPackDiagnosticCode.TableNotFound, DataPackDiagnosticCode.WrongRowType
            }));
            Assert.That(diagnostics[0].SourceTableName, Is.EqualTo(EffectTable));
            Assert.That(diagnostics[0].SourceRowKey, Is.EqualTo(EffectKey));
            Assert.That(diagnostics[0].Column, Is.EqualTo("item_key"));
            Assert.That(diagnostics[0].TableName, Is.EqualTo(ItemTable));
            Assert.That(diagnostics[0].RowKey, Is.EqualTo(ItemKey));
        }

        [Test]
        public void SourceAndDecoderFailuresStayWithinTheirTableAndReentryIsRejected()
        {
            var binder = DataPackRowBinding.Create<ItemRow>(sItemColumns, _ => throw new FormatException("Fixture decode failure."));
            var input = new ProbeSource((_, name) =>
            {
                AssertRejected(Model.RegisterDataPack(Entry("com.nested", 99, Table(ItemTable, sItems))),
                    DataPackDiagnosticCode.RegistrationInProgress);
                if (name == EffectTable) throw new IOException("Fixture load failure.");
                return Rows(Item(ItemKey, 12));
            });
            var result = Model.RegisterDataPack(Entry("core", 0, Table(ItemTable, binder), Table(EffectTable, sEffects)), input);
            Assert.That(result.Tables.Select(table => table.Diagnostic.Code),
                Is.EqualTo(new[] { DataPackDiagnosticCode.DecodeFailed, DataPackDiagnosticCode.LoadFailed }));
            Assert.That(Register("com.nested", 0, ItemTable, sItems, Rows()).Status, Is.EqualTo(DataPackTableStatus.Created));
        }

        [Test]
        public void PreflightDoesNotReadOtherFieldsWhenPackIdIsInvalid()
        {
            var source = new ProbeSource((_, _) => Rows());
            AssertRejected(Model.RegisterDataPack(new InvalidPackEntry(), source), DataPackDiagnosticCode.InvalidPackId);
            Assert.That(source.Loads, Is.Zero);
            Assert.That(Register("core", 0, ItemTable, sItems, Rows()).Status, Is.EqualTo(DataPackTableStatus.Created));
        }

        [TestCase(true, DataPackDiagnosticCode.InvalidTableData)]
        [TestCase(false, DataPackDiagnosticCode.InvalidRow)]
        public void UnreadableJsonNodeFailsItsOwnTableOnly(bool failCount, DataPackDiagnosticCode expected)
        {
            var source = new ProbeSource((_, name) => name == ItemTable ? new UnreadableArray(failCount) : Rows());
            var result = Model.RegisterDataPack(Entry("core", 0, Table(ItemTable, sItems), Table(EffectTable, sEffects)), source);
            Assert.That(result.Accepted, Is.True);
            Assert.That(result.Tables[0].Diagnostic.Code, Is.EqualTo(expected));
            Assert.That(result.Tables[1].Status, Is.EqualTo(DataPackTableStatus.Created));
            Assert.That(Model.GetTable<ItemRow>(ItemTable), Is.Null);
        }

        [TestCase(true, DataPackDiagnosticCode.LoadFailed)]
        [TestCase(false, DataPackDiagnosticCode.DecodeFailed)]
        public void RegistrationCallbacksCannotSynchronouslyShutDownTheirHost(bool shutDownInLoad, DataPackDiagnosticCode expected)
        {
            var binding = DataPackRowBinding.Create<ItemRow>(sItemColumns, row =>
            {
                mArchitecture.Shutdown();
                return ItemRow.Deserialize(row);
            });
            var source = new ProbeSource((_, _) =>
            {
                if (shutDownInLoad) mArchitecture.Shutdown();
                return Rows(Item(ItemKey, 12));
            });
            var result = Model.RegisterDataPack(Entry("core", 0, Table(ItemTable, binding)), source);
            Assert.That(result.Tables.Single().Diagnostic.Code, Is.EqualTo(expected));
            Assert.That(mArchitecture.State, Is.EqualTo(ArchitectureState.Initialized));
            Assert.That(Model.GetTable<ItemRow>(ItemTable), Is.Null);
        }

        [TestCase("declaration", false)]
        [TestCase("load", false)]
        [TestCase("load", true)]
        [TestCase("decode", false)]
        [TestCase("decode", true)]
        public void DeferredShutdownFinishesTheEntireRegistration(string phase, bool failCallback)
        {
            Register("core", 0, ItemTable, sItems, Rows(Item(ItemKey, 12)));
            var model = Model;
            var reader = model.GetTable<ItemRow>(ItemTable);
            var nested = Entry("com.nested", 2, Table(ItemTable));
            ShutdownRequest request = null;
            DataPackRegisterResult duringCallback = null;
            DataPackRegisterResult duringCompletion = null;
            var pendingInCallback = false;
            var pendingInNextTable = false;
            var rowDuringCallback = 0;
            var rowInNextTable = 0;
            var countDuringCompletion = -1;

            void RequestClose()
            {
                request = mArchitecture.RequestShutdown(() =>
                {
                    countDuringCompletion = reader.Count;
                    duringCompletion = model.RegisterDataPack(nested);
                });
                pendingInCallback = !request.IsCompleted && model.Initialized;
                rowDuringCallback = reader.Get(ItemKey)?.StackLimit ?? -1;
                duringCallback = model.RegisterDataPack(nested);
                if (failCallback) throw new FormatException("Fixture failure after requesting shutdown.");
            }

            var effectBinding = DataPackRowBinding.Create(sEffectColumns, row =>
            {
                pendingInNextTable = request is { IsCompleted: false } && model.Initialized;
                rowInNextTable = reader.Get(ItemKey)?.StackLimit ?? -1;
                return EffectRow.Deserialize(row);
            });
            // 已登记表沿用原绑定；把解码回调挂到新表，并用后继表观察跨表边界。
            const string probeTable = "tbprobe";
            var probeBinding = DataPackRowBinding.Create(sItemColumns, row =>
            {
                if (phase == "decode") RequestClose();
                return ItemRow.Deserialize(row);
            });
            var entry = new ProbeEntry(Entry("com.patch", 1, Table(probeTable, probeBinding), Table(ItemTable),
                Table(EffectTable, effectBinding)), phase == "declaration" ? (Action)RequestClose : null);
            var source = new ProbeSource((_, name) =>
            {
                if (name == probeTable)
                {
                    if (phase == "load") RequestClose();
                    return Rows(Item("com.patch:item.probe", 1));
                }
                return name == ItemTable ? Rows(Item(ItemKey, 24)) : Rows(Effect("com.patch:effect.probe", ItemKey, 3));
            });

            var result = model.RegisterDataPack(entry, source);

            Assert.That(request, Is.Not.Null);
            Assert.That(request.State, Is.EqualTo(ShutdownRequestState.Queued));
            Assert.That(request.Success, Is.True, request.Error?.ToString());
            Assert.That(pendingInCallback, Is.True);
            Assert.That(rowDuringCallback, Is.EqualTo(12));
            AssertRejected(duringCallback, DataPackDiagnosticCode.RegistrationInProgress);
            Assert.That(pendingInNextTable, Is.True);
            Assert.That(rowInNextTable, Is.EqualTo(24));
            Assert.That(source.Loads, Is.EqualTo(3));
            Assert.That(result.Accepted, Is.True);
            Assert.That(result.Tables.Select(table => table.Status), Is.EqualTo(new[]
            {
                failCallback ? DataPackTableStatus.Failed : DataPackTableStatus.Created,
                DataPackTableStatus.Merged, DataPackTableStatus.Created
            }));
            if (failCallback)
                Assert.That(result.Tables[0].Diagnostic.Code, Is.EqualTo(phase == "load"
                    ? DataPackDiagnosticCode.LoadFailed : DataPackDiagnosticCode.DecodeFailed));
            Assert.That(countDuringCompletion, Is.Zero);
            AssertRejected(duringCompletion, DataPackDiagnosticCode.NotInitialized);
            Assert.That(mArchitecture.State, Is.EqualTo(ArchitectureState.Shutdown));
            Assert.That(model.GetTable<ItemRow>(probeTable), Is.Null);
            AssertRejected(model.RegisterDataPack(nested, source), DataPackDiagnosticCode.NotInitialized);
            Assert.That(source.Loads, Is.EqualTo(3));
        }

        [Test]
        public void CustomLifecycleCoordinatorKeepsItsOwnClosingCheckAndExecutionScope()
        {
            using var host = new CustomLifecycleHost();
            host.Initialize();
            var model = host.GetModel<TableModel>();
            var entry = Entry("core", 0, Table(ItemTable, sItems));
            var depthInLoad = 0;
            var source = new ProbeSource((_, _) =>
            {
                depthInLoad = host.ExecutionDepth;
                return Rows(Item(ItemKey, 12));
            });

            host.Closing = true;
            AssertRejected(model.RegisterDataPack(entry, source), DataPackDiagnosticCode.NotInitialized);
            Assert.That(source.Loads, Is.Zero);

            host.Closing = false;
            var result = model.RegisterDataPack(entry, source);
            Assert.That(result.Tables.Single().Status, Is.EqualTo(DataPackTableStatus.Created));
            Assert.That(depthInLoad, Is.EqualTo(1));
            Assert.That(host.ExecutionDepth, Is.Zero);
        }

        [Test]
        public void ExternalHostWithoutCoordinatorCanRegisterAndRead()
        {
            using IArchitecture host = new ExternalHost();
            Assert.That(host, Is.Not.InstanceOf<Architecture>());
            Assert.That(host, Is.Not.InstanceOf<IArchitectureLifecycleCoordinator>());
            host.Initialize();
            var model = host.GetModel<TableModel>();
            var source = new ProbeSource((_, _) => Rows(Item(ItemKey, 12)));
            var result = model.RegisterDataPack(Entry("core", 0, Table(ItemTable, sItems)), source);
            Assert.That(result.Tables.Single().Status, Is.EqualTo(DataPackTableStatus.Created));
            var reader = model.GetTable<ItemRow>(ItemTable);
            Assert.That(reader.Get(ItemKey).StackLimit, Is.EqualTo(12));

            host.Shutdown();
            Assert.That(reader.Count, Is.Zero);
            AssertRejected(model.RegisterDataPack(Entry("core", 0, Table(ItemTable, sItems)), source),
                DataPackDiagnosticCode.NotInitialized);
            Assert.That(source.Loads, Is.EqualTo(1));
        }

        /// <summary>外部协调器在入口读取或取得保护作用域时重入，不得抢先占用 ID 或推进优先级。</summary>
        [TestCase("closing")]
        [TestCase("protect")]
        public void ExternalCoordinatorCannotRegisterFromAnEntryCallback(string phase)
        {
            using var host = new CoordinatedExternalHost();
            host.Initialize();
            var model = host.GetModel<TableModel>();
            var nestedSource = new ProbeSource((_, _) => Rows());
            var declarationReads = 0;
            var highPriority = new ProbeEntry(Entry("com.nested", 99, Table(ItemTable, sItems)), () => declarationReads++);
            DataPackRegisterResult nested = null;
            Action attempt = () => nested = model.RegisterDataPack(highPriority, nestedSource);
            if (phase == "closing") host.OnReadClosing = attempt;
            else host.OnEnterExecution = attempt;

            var source = new ProbeSource((_, _) => Rows(Item(ItemKey, 12)));
            var outer = model.RegisterDataPack(Entry("core", 0, Table(ItemTable, sItems)), source);
            AssertRejected(nested, DataPackDiagnosticCode.RegistrationInProgress);
            Assert.That(declarationReads, Is.Zero);
            Assert.That(nestedSource.Loads, Is.Zero);
            Assert.That(outer.Accepted, Is.True, outer.Diagnostic?.Message);
            Assert.That(outer.Tables.Single().Status, Is.EqualTo(DataPackTableStatus.Created));
            Assert.That(source.Loads, Is.EqualTo(1));
            Assert.That(model.RegisterDataPack(Entry("com.nested", 0, Table(ItemTable)), nestedSource).Tables.Single().Status,
                Is.EqualTo(DataPackTableStatus.Merged));
            Assert.That(host.HasProtectedExecution, Is.False);
        }

        /// <summary>协调器异常保持原异常，不变成表诊断；未受理的 ID 和优先级均可重新使用。</summary>
        [TestCase("closing")]
        [TestCase("protect")]
        public void ExternalCoordinatorEntryExceptionDoesNotLeaveRegistrationGuardSet(string phase)
        {
            using var host = new CoordinatedExternalHost();
            host.Initialize();
            var model = host.GetModel<TableModel>();
            var source = new ProbeSource((_, _) => Rows(Item(ItemKey, 12)));
            var failure = new InvalidOperationException("Fixture coordinator failure.");
            Action fail = () => throw failure;
            if (phase == "closing") host.OnReadClosing = fail;
            else host.OnEnterExecution = fail;
            var declarationReads = 0;
            var entry = new ProbeEntry(Entry("core", 99, Table(ItemTable, sItems)), () => declarationReads++);
            Assert.That(Assert.Throws<InvalidOperationException>(() => model.RegisterDataPack(entry, source)), Is.SameAs(failure));
            Assert.That(declarationReads, Is.Zero);
            Assert.That(source.Loads, Is.Zero);
            Assert.That(host.HasProtectedExecution, Is.False);
            Assert.That(model.RegisterDataPack(Entry("core", 0, Table(ItemTable, sItems)), source).Tables.Single().Status,
                Is.EqualTo(DataPackTableStatus.Created));
        }

        /// <summary>取得保护作用域时已排队关闭，则不读声明，释放作用域后才执行关闭。</summary>
        [Test]
        public void ExternalCoordinatorClosingOnScopeEntryDoesNotAcceptNewWork()
        {
            using var host = new CoordinatedExternalHost();
            host.Initialize();
            var model = host.GetModel<TableModel>();
            ShutdownRequest shutdown = null;
            var queued = false;
            host.AfterEnterExecution = () =>
            {
                shutdown = host.RequestShutdown();
                queued = shutdown.State == ShutdownRequestState.Queued && !shutdown.IsCompleted;
            };
            var declarationReads = 0;
            var entry = new ProbeEntry(Entry("core", 0, Table(ItemTable, sItems)), () => declarationReads++);
            var source = new ProbeSource((_, _) => Rows(Item(ItemKey, 12)));
            var result = model.RegisterDataPack(entry, source);
            Assert.That(queued, Is.True);
            Assert.That(shutdown.Success, Is.True);
            Assert.That(host.State, Is.EqualTo(ArchitectureState.Shutdown));
            Assert.That(host.HasProtectedExecution, Is.False);
            AssertRejected(result, DataPackDiagnosticCode.NotInitialized);
            Assert.That(declarationReads, Is.Zero);
            Assert.That(source.Loads, Is.Zero);
        }

        [Test]
        public void ExternalCoordinatorClosesOnlyAfterAllTablesSettle()
        {
            using var host = new CoordinatedExternalHost();
            host.Initialize();
            var model = host.GetModel<TableModel>();
            var entry = Entry("core", 0, Table(ItemTable, sItems), Table(EffectTable, sEffects));
            var trace = new List<string>();
            ShutdownRequest request = null;
            DataPackRegisterResult duringLoad = null;
            DataPackRegisterResult duringCleanup = null;
            var queuedInsideLoad = false;
            var pendingAtNextLoad = false;
            var itemAtNextLoad = 0;
            ITableReader<EffectRow> finalTable = null;
            var finalDamageBeforeCleanup = 0;
            var finalRowsAfterCleanup = -1;
            host.BeforeCleanup = () =>
            {
                trace.Add("Before cleanup");
                finalTable = model.GetTable<EffectRow>(EffectTable);
                finalDamageBeforeCleanup = finalTable?.Get(EffectKey)?.Damage ?? -1;
                duringCleanup = model.RegisterDataPack(entry);
            };
            var source = new ProbeSource((_, name) =>
            {
                if (name == ItemTable)
                {
                    trace.Add("First load");
                    request = host.RequestShutdown(() =>
                    {
                        trace.Add("Shutdown complete");
                        finalRowsAfterCleanup = finalTable?.Count ?? -1;
                    });
                    queuedInsideLoad = request.State == ShutdownRequestState.Queued && !request.IsCompleted &&
                        host.State == ArchitectureState.Initialized && model.Initialized;
                    duringLoad = model.RegisterDataPack(entry);
                    return Rows(Item(ItemKey, 12));
                }
                trace.Add("Second load");
                pendingAtNextLoad = request is { IsCompleted: false } && host.IsClosing && model.Initialized;
                itemAtNextLoad = model.GetTable<ItemRow>(ItemTable)?.Get(ItemKey)?.StackLimit ?? -1;
                return Rows(Effect(EffectKey, ItemKey, 3));
            });

            var result = model.RegisterDataPack(entry, source);
            trace.Add("Registration returned");

            Assert.That(queuedInsideLoad, Is.True);
            AssertRejected(duringLoad, DataPackDiagnosticCode.RegistrationInProgress);
            Assert.That(pendingAtNextLoad, Is.True);
            Assert.That(itemAtNextLoad, Is.EqualTo(12));
            Assert.That(finalDamageBeforeCleanup, Is.EqualTo(3));
            AssertRejected(duringCleanup, DataPackDiagnosticCode.NotInitialized);
            Assert.That(finalRowsAfterCleanup, Is.Zero);
            Assert.That(trace, Is.EqualTo(new[] { "First load", "Second load", "Before cleanup", "Shutdown complete", "Registration returned" }));
            Assert.That(result.Tables.Select(table => table.Status), Is.EqualTo(new[] { DataPackTableStatus.Created, DataPackTableStatus.Created }));
            Assert.That(request.Success, Is.True, request.Error?.ToString());
            Assert.That(host.HasProtectedExecution, Is.False);
            Assert.That(host.State, Is.EqualTo(ArchitectureState.Shutdown));
            Assert.That(model.Architecture, Is.Null);
            AssertRejected(model.RegisterDataPack(entry, source), DataPackDiagnosticCode.NotInitialized);
            Assert.That(source.Loads, Is.EqualTo(2));
        }

        [Test]
        public void AStringNodeWithNullValueCannotReplaceAnExistingRow()
        {
            Register("core", 0, EffectTable, sEffects, Rows(Effect(EffectKey, ItemKey, 3)));
            var row = Effect(EffectKey, ItemKey, 7);
            row["item_key"] = new JSONString(null);
            var failure = Register("com.dlc", 1, EffectTable, null, Rows(row)).Diagnostic;
            Assert.That(failure.Code, Is.EqualTo(DataPackDiagnosticCode.InvalidColumnValue));
            Assert.That(failure.Column, Is.EqualTo("item_key"));
            Assert.That(Model.GetTable<EffectRow>(EffectTable).Get(EffectKey).Damage, Is.EqualTo(3));
        }

        /// <summary>十万行关闭后旧 reader 为空，且不再持有原字典；复用 Model 也不复活旧视图。</summary>
        [Test]
        public void RetainedReaderReleasesLargeStorageAcrossModelReuse()
        {
            const int rowCount = 100_000;
            var model = Model;
            var rows = new JSONArray();
            for (var i = 0; i < rowCount; i++) rows.Add(Item("core:item." + i, i, i == 0));
            Assert.That(Register("core", 0, ItemTable, sItems, rows).Status, Is.EqualTo(DataPackTableStatus.Created));
            var reader = model.GetTable<ItemRow>(ItemTable);
            Assert.That(reader.Count, Is.EqualTo(rowCount - 1));
            Assert.That(reader.TotalCount, Is.EqualTo(rowCount));
            Assert.That(reader.IsVoid("core:item.0"), Is.True);

            // 捕获关闭前的引用，不依赖 GC、最终结算时间或固定私有字段名。
            var fields = reader.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var populated = fields.Select(field => field.GetValue(reader)).OfType<System.Collections.IDictionary>()
                .Single(dictionary => dictionary.Count == rowCount);
            mMemory.SetTable(Id("core"), ItemTable, null);
            mArchitecture.Shutdown();
            Assert.That(reader.Count, Is.Zero);
            Assert.That(reader.TotalCount, Is.Zero);
            Assert.That(reader.Contains("core:item.1"), Is.False);
            Assert.That(reader.IsVoid("core:item.0"), Is.False);
            Assert.That(reader.TryGet("core:item.1", out var missing), Is.False);
            Assert.That(missing, Is.Null);
            Assert.That(reader.Get("core:item.1"), Is.Null);
            var buffer = new List<ItemRow> { ItemRow.Deserialize(Item(ItemKey, 8)) };
            reader.CopyRowsTo(buffer);
            Assert.That(buffer, Is.Empty);

            using var newHost = new ConfigTestArchitecture(mMemory, model);
            newHost.Initialize();
            mMemory.SetTable(Id("core"), ItemTable, Rows(Item(ItemKey, 77)));
            Assert.That(model.RegisterDataPack(Entry("core", 0, Table(ItemTable, sItems))).Tables.Single().Status,
                Is.EqualTo(DataPackTableStatus.Created));
            var newReader = model.GetTable<ItemRow>(ItemTable);
            Assert.That(newReader.Get(ItemKey).StackLimit, Is.EqualTo(77));
            Assert.That(newReader, Is.Not.SameAs(reader));
            Assert.That(reader.TotalCount, Is.Zero);
            Assert.That(fields.Any(field => ReferenceEquals(field.GetValue(reader), populated)), Is.False,
                "The old reader kept a strong reference to the dictionary that held 100,000 entries.");
        }

        /// <summary>查询和引用均记录实际/请求类型；同一错误去重，两种不同错误类型不合并。</summary>
        [Test]
        public void WrongRowTypesRemainDistinctInQueryDiagnostics()
        {
            Register("core", 0, ItemTable, sItems, Rows(Item(ItemKey, 12)));
            var diagnostics = new List<DataPackDiagnostic>();
            Assert.That(Model.GetTable<ItemRow>(ItemTable).Count, Is.EqualTo(1));
            Assert.That(Model.TryResolveReference<ItemRow>(EffectTable, EffectKey, "item_key", ItemTable, ItemKey, out _), Is.True);
            Model.CopyDiagnosticsTo(diagnostics);
            Assert.That(diagnostics, Is.Empty);
            for (var i = 0; i < 2; i++)
            {
                Assert.That(Model.GetTable<EffectRow>(ItemTable), Is.Null);
                Assert.That(Model.GetTable<string>(ItemTable), Is.Null);
                Assert.That(Model.TryResolveReference<EffectRow>(EffectTable, EffectKey, "item_key", ItemTable, ItemKey, out _), Is.False);
                Assert.That(Model.TryResolveReference<string>(EffectTable, EffectKey, "item_key", ItemTable, ItemKey, out _), Is.False);
            }
            Model.CopyDiagnosticsTo(diagnostics);
            Assert.That(diagnostics.Count, Is.EqualTo(4));
            // 基线没有新字段；反射使同一份测试可用于旧版红灯，不让编译错误冒充复现。
            var requested = typeof(DataPackDiagnostic).GetProperty("RequestedRowType");
            var actual = typeof(DataPackDiagnostic).GetProperty("ActualRowType");
            Assert.That(requested, Is.Not.Null);
            Assert.That(actual, Is.Not.Null);
            foreach (var issue in diagnostics)
            {
                Assert.That(issue.Code, Is.EqualTo(DataPackDiagnosticCode.WrongRowType));
                Assert.That(issue.TableName, Is.EqualTo(ItemTable));
                Assert.That(actual.GetValue(issue), Is.EqualTo(typeof(ItemRow)));
            }
            var lookup = diagnostics.Where(issue => issue.SourceTableName == null).ToArray();
            var references = diagnostics.Where(issue => issue.SourceTableName != null).ToArray();
            Assert.That(lookup.Select(issue => requested.GetValue(issue)), Is.EquivalentTo(new[] { typeof(EffectRow), typeof(string) }));
            Assert.That(references.Select(issue => requested.GetValue(issue)), Is.EquivalentTo(new[] { typeof(EffectRow), typeof(string) }));
            foreach (var issue in references)
            {
                Assert.That(issue.SourceTableName, Is.EqualTo(EffectTable));
                Assert.That(issue.SourceRowKey, Is.EqualTo(EffectKey));
                Assert.That(issue.Column, Is.EqualTo("item_key"));
                Assert.That(issue.RowKey, Is.EqualTo(ItemKey));
            }
            Model.CopyDiagnosticsTo(diagnostics);
            Assert.That(diagnostics.Count, Is.EqualTo(4));
        }

        [Test]
        public void LookupDiagnosticsAreDeduplicatedAndAreNotWrittenBetweenLifetimes()
        {
            var model = Model;
            var diagnostics = new List<DataPackDiagnostic>();
            for (var i = 0; i < 4; i++) Assert.That(model.GetTable<ItemRow>(ItemTable), Is.Null);
            model.CopyDiagnosticsTo(diagnostics);
            Assert.That(diagnostics.Count, Is.EqualTo(1));

            mArchitecture.Shutdown();
            Assert.That(model.GetTable<ItemRow>(ItemTable), Is.Null);
            Assert.That(model.TryResolveReference<ItemRow>(EffectTable, EffectKey, "item_key", ItemTable, ItemKey, out _), Is.False);
            model.CopyDiagnosticsTo(diagnostics);
            Assert.That(diagnostics, Is.Empty);

            using var newHost = new ConfigTestArchitecture(mMemory, model);
            newHost.Initialize();
            Assert.That(model.TryResolveReference<ItemRow>(EffectTable, EffectKey, "item_key", ItemTable, ItemKey, out _), Is.False);
            model.CopyDiagnosticsTo(diagnostics);
            Assert.That(diagnostics.Single().SourceRowKey, Is.EqualTo(EffectKey));
        }

        private static void AssertRejected(DataPackRegisterResult result, DataPackDiagnosticCode expected)
        {
            Assert.That(result.Accepted, Is.False);
            Assert.That(result.Diagnostic.Code, Is.EqualTo(expected));
            Assert.That(result.Tables, Is.Empty);
        }

        private DataPackTableResult Register(string packId, int priority, string table, DataPackRowBinding binding, JSONNode rows)
        {
            Put(packId, table, rows);
            var result = Model.RegisterDataPack(Entry(packId, priority, Table(table, binding)));
            Assert.That(result.Accepted, Is.True);
            return result.Tables.Single();
        }

        private void Put(string packId, string table, JSONNode rows) => mMemory.SetTable(Id(packId), table, rows);
        private static DataPackId Id(string value) => new(value);
        private static DataPackEntry Entry(string packId, int priority, params DataPackTableDeclaration[] tables) => new(Id(packId), priority, tables);
        private static DataPackTableDeclaration Table(string name, DataPackRowBinding binding = null) => new(name, binding);

        private static JSONArray Rows(params JSONNode[] nodes)
        {
            var result = new JSONArray();
            foreach (var node in nodes) result.Add(node);
            return result;
        }

        private static JSONObject Item(string key, int limit, bool isVoid = false) =>
            new() { ["ID"] = key, ["is_void"] = isVoid, ["stack_limit"] = limit };

        private static JSONObject Effect(string key, string itemKey, int damage) =>
            new() { ["ID"] = key, ["is_void"] = false, ["item_key"] = itemKey, ["damage"] = damage };

        private sealed class ProbeEntry : IDataPackEntry
        {
            private readonly DataPackEntry mEntry;
            private readonly Action mReadPackId;

            internal ProbeEntry(DataPackEntry entry, Action readPackId) => (mEntry, mReadPackId) = (entry, readPackId);
            public DataPackId PackId
            {
                get
                {
                    mReadPackId?.Invoke();
                    return mEntry.PackId;
                }
            }
            public int Priority => mEntry.Priority;
            public IReadOnlyList<DataPackTableDeclaration> Tables => mEntry.Tables;
        }

        private sealed class InvalidPackEntry : IDataPackEntry
        {
            public DataPackId PackId => default;
            public int Priority => throw new InvalidOperationException("Priority must not be read for an invalid pack.");
            public IReadOnlyList<DataPackTableDeclaration> Tables => throw new InvalidOperationException("Tables must not be read for an invalid pack.");
        }

        private sealed class UnreadableArray : JSONArray
        {
            private readonly bool mFailCount;
            internal UnreadableArray(bool failCount) => mFailCount = failCount;
            public override int Count => mFailCount ? throw new FormatException("Fixture array length failure.") : 1;
            public override JSONNode this[int index]
            {
                get => throw new FormatException("Fixture array indexing failure.");
                set => throw new NotSupportedException();
            }
        }

        // 模拟 Luban 行的静态解码入口，不做额外列或业务规则校验。
        private sealed class ItemRow
        {
            public int StackLimit { get; }
            private ItemRow(int stackLimit) => StackLimit = stackLimit;
            internal static ItemRow Deserialize(JSONNode row) => new(row["stack_limit"].AsInt);
        }

        private sealed class EffectRow
        {
            public string ItemKey { get; }
            public int Damage { get; }
            private EffectRow(string itemKey, int damage) => (ItemKey, Damage) = (itemKey, damage);
            internal static EffectRow Deserialize(JSONNode row) => new(row["item_key"].Value, row["damage"].AsInt);
        }

        private sealed class ProbeSource : IDataPackDataSource
        {
            private readonly Func<DataPackId, string, JSONNode> mLoad;
            internal int Loads { get; private set; }
            internal ProbeSource(Func<DataPackId, string, JSONNode> load) => mLoad = load;
            public JSONNode Load(DataPackId packId, string dataName)
            {
                Loads++;
                return mLoad(packId, dataName);
            }
        }
        // 只实现夹具实际使用的宿主职责，不借用 Architecture 的关闭实现。
        private class ExternalHost : IArchitecture
        {
            private readonly TableModel mModel = new();

            public byte ArchitectureId => 0;
            public string ArchitectureType => "ExternalConfigTest";
            public ArchitectureState State { get; private set; }
            internal Action BeforeCleanup { get; set; }

            public void Initialize()
            {
                State = ArchitectureState.Initializing;
                mModel.Architecture = this;
                ((ICanInit)mModel).Init();
                mModel.Initialized = true;
                State = ArchitectureState.Initialized;
            }

            public void Shutdown()
            {
                if (State != ArchitectureState.Initialized) return;
                BeforeCleanup?.Invoke();
                State = ArchitectureState.Shutting;
                mModel.Deinit();
                mModel.Initialized = false;
                mModel.Architecture = null;
                State = ArchitectureState.Shutdown;
            }

            public void Dispose() => Shutdown();
            public T GetModel<T>() where T : class, IModel => mModel as T;
            public void Pause() => throw new NotSupportedException();
            public void Resume() => throw new NotSupportedException();
            public void RegisterService<T>(T service) where T : IService => throw new NotSupportedException();
            public void RegisterModel<T>(T model) where T : IModel => throw new NotSupportedException();
            public void RegisterUtility<T>(T utility) where T : IUtility => throw new NotSupportedException();
            public T GetService<T>() where T : class, IService => throw new NotSupportedException();
            public T GetUtility<T>() where T : class, IUtility => throw new NotSupportedException();
            public void SendCommand<T>(T command) where T : ICommand => throw new NotSupportedException();
            public TResult SendCommand<TResult>(ICommand<TResult> command) => throw new NotSupportedException();
            public TResult SendQuery<TResult>(IQuery<TResult> query) => throw new NotSupportedException();
            public void SendEvent<T>(T e) where T : struct => throw new NotSupportedException();
            public IUnRegister RegisterEvent<T>(Action<T> onEvent) where T : struct => throw new NotSupportedException();
            public void UnregisterEvent<T>(Action<T> onEvent) where T : struct => throw new NotSupportedException();
        }

        private sealed class CoordinatedExternalHost : ExternalHost, IArchitectureLifecycleCoordinator
        {
            private bool mClosing;
            private int mExecutionDepth;
            private Action mPendingShutdown;
            internal Action OnReadClosing { get; set; }
            internal Action OnEnterExecution { get; set; }
            internal Action AfterEnterExecution { get; set; }

            /// <summary>一次性回调允许真正进入嵌套注册而不让旧实现无限递归。</summary>
            public bool IsClosing
            {
                get
                {
                    var callback = OnReadClosing;
                    OnReadClosing = null;
                    callback?.Invoke();
                    return mClosing;
                }
            }
            public bool HasProtectedExecution => mExecutionDepth > 0;

            /// <summary>分别注入取得作用域前和取得后、返回前的宿主行为。</summary>
            public IDisposable ProtectExecution()
            {
                var before = OnEnterExecution;
                OnEnterExecution = null;
                before?.Invoke();
                mExecutionDepth++;
                var after = AfterEnterExecution;
                AfterEnterExecution = null;
                after?.Invoke();
                return new ExecutionScope(this);
            }

            public ShutdownRequest RequestShutdown(Action onSuccessfulShutdown = null)
            {
                if (mClosing || State != ArchitectureState.Initialized) return ShutdownRequest.Rejected;
                mClosing = true;
                if (!HasProtectedExecution) return ShutdownRequest.Completed(FinishShutdown(onSuccessfulShutdown));
                var request = ShutdownRequest.CreateQueued(out var complete);
                mPendingShutdown = () => complete(FinishShutdown(onSuccessfulShutdown));
                return request;
            }

            private Exception FinishShutdown(Action onSuccessfulShutdown)
            {
                try
                {
                    Shutdown();
                    onSuccessfulShutdown?.Invoke();
                    return null;
                }
                catch (Exception ex) { return ex; }
            }

            bool IArchitectureLifecycleCoordinator.IsLifecycleTransitioning => throw new NotSupportedException();
            IDisposable IArchitectureLifecycleCoordinator.ProtectNotification() => throw new NotSupportedException();
            void IArchitectureLifecycleCoordinator.SendProtectedEvent<T>(T e) => throw new NotSupportedException();
            bool IArchitectureLifecycleCoordinator.IsInitializing(ICanInit component) => throw new NotSupportedException();
            bool IArchitectureLifecycleCoordinator.IsDeinitializing(ICanInit component) => throw new NotSupportedException();
            void IArchitectureLifecycleCoordinator.RegisterShutdownPreparation(Action prepare) => throw new NotSupportedException();

            private sealed class ExecutionScope : IDisposable
            {
                private readonly CoordinatedExternalHost mHost;
                internal ExecutionScope(CoordinatedExternalHost host) => mHost = host;
                public void Dispose()
                {
                    if (--mHost.mExecutionDepth != 0) return;
                    var shutdown = mHost.mPendingShutdown;
                    mHost.mPendingShutdown = null;
                    shutdown?.Invoke();
                }
            }
        }

        private sealed class CustomLifecycleHost : ConfigTestArchitecture, IArchitectureLifecycleCoordinator
        {
            internal CustomLifecycleHost() : base(null) { }
            internal bool Closing { get; set; }
            internal int ExecutionDepth { get; private set; }

            bool IArchitectureLifecycleCoordinator.IsClosing => Closing;
            IDisposable IArchitectureLifecycleCoordinator.ProtectExecution()
            {
                ExecutionDepth++;
                return new ExecutionScope(this);
            }

            private sealed class ExecutionScope : IDisposable
            {
                private readonly CustomLifecycleHost mHost;
                internal ExecutionScope(CustomLifecycleHost host) => mHost = host;
                public void Dispose() => mHost.ExecutionDepth--;
            }
        }
    }

    // 两类来源共用按 Core 真实生命周期初始化的测试宿主。
    internal class ConfigTestArchitecture : Architecture
    {
        private readonly TableModel mModel;
        internal ConfigTestArchitecture(IDataPackDataSource source, TableModel model = null) => mModel = model ?? new TableModel(source);
        public override string ArchitectureType => "ConfigTest";
        protected override void RegisterComponents()
        {
            RegisterCoreDefaults();
            RegisterModel(mModel);
        }
    }
}
