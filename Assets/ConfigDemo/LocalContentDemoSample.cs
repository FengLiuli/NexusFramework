using System;
using System.Collections.Generic;
using Luban.SimpleJSON;
using NexusFramework.ContentPacks.Sdk;
using NexusFramework.LocalizationForConfig;

namespace NexusFramework.Config.Demo
{
    /// <summary>可显式启动的三包样例：同包多数据表、独立译表、来源覆盖及 Core 服务替换。</summary>
    public static class LocalContentDemoSample
    {
        public const string CorePackId = "core";
        public const string DlcPackId = "demo.dlc";
        public const string PatchPackId = "demo.patch";
        public const string ItemTable = "tbcontentitem";
        public const string TextKeyTable = "tbcontentlabel";
        public const string CoreItemKey = "core:item.potion";
        public const string DlcItemKey = "demo.dlc:item.elixir";
        public const string CoreTextKey = "core:label.potion";
        public const string DlcTextKey = "demo.dlc:label.elixir";
        public const string ExtraTextKey = "core:label.bandage";

        private const string ResourceKey = "core.potion";
        private const string ItemsPart = "demo.items";
        private const string LabelsPart = "demo.labels";
        private const string NamesPart = "demo.names";
        private const string ExtraPart = "demo.extra";
        private static readonly Version Version = new(1, 0, 0);
        private static readonly VersionRange Range = new(Version, new Version(2, 0, 0));
        private static readonly DataPackRowBinding ItemBinding = DataPackRowBinding.Create(new[]
        {
            new DataPackColumn("ID", DataPackColumnType.String),
            new DataPackColumn("is_void", DataPackColumnType.Boolean),
            new DataPackColumn("label", DataPackColumnType.String),
            new DataPackColumn("limit", DataPackColumnType.Int32)
        }, DecodeItem);
        private static readonly DataPackRowBinding TextKeyBinding = DataPackRowBinding.Create(new[]
        {
            new DataPackColumn("ID", DataPackColumnType.String),
            new DataPackColumn("is_void", DataPackColumnType.Boolean)
        }, DecodeTextKey);

        public static IReadOnlyList<string> DefaultEnabled { get; } = Array.AsReadOnly(new[] { CorePackId, DlcPackId, PatchPackId });

        /// <summary>返回三包清单；调用者决定是否启用 DLC 与补丁。</summary>
        public static IReadOnlyList<BundleManifest> CreateCatalog() => Array.AsReadOnly(new[]
        {
            new BundleManifest("demo.local", Version, new[]
            {
                new PackManifest(CorePackId, Version, 0, Range, parts: new[]
                {
                    new ContentPart(PartKind.Resource, ResourceKey), new ContentPart(PartKind.Data, ItemsPart),
                    new ContentPart(PartKind.Data, LabelsPart), new ContentPart(PartKind.Text, NamesPart, CorePackId)
                }, services: new[] { LocalContentDemoHost.LabelServiceKey }),
                new PackManifest(DlcPackId, Version, 10, Range, new[] { new Dependency(CorePackId, Range) }, new[]
                {
                    new ContentPart(PartKind.Data, ItemsPart), new ContentPart(PartKind.Data, LabelsPart),
                    new ContentPart(PartKind.Text, NamesPart, DlcPackId)
                }, new[] { LocalContentDemoHost.LabelExtensionKey }),
                new PackManifest(PatchPackId, Version, 20, Range, new[] { new Dependency(CorePackId, Range) }, new[]
                {
                    new ContentPart(PartKind.Data, ItemsPart), new ContentPart(PartKind.Text, NamesPart, CorePackId),
                    new ContentPart(PartKind.Text, ExtraPart, CorePackId)
                }, new[] { LocalContentDemoHost.LabelServiceKey, LocalContentDemoHost.LabelExtensionKey })
            })
        });

        /// <summary>装配样例本地输入并直接复用 FileDataPackSource；根目录也是宿主的资源根。</summary>
        public static LocalContentDemoBindings CreateBindings(string dataRoot, Action<string> trace = null)
        {
            var source = new FileDataPackSource(dataRoot);
            var bindings = new LocalContentDemoBindings { LabelResourceKey = ResourceKey, Trace = trace };
            bindings.ResourcePaths.Add((CorePackId, ResourceKey), "Potion.txt");
            bindings.DataParts.Add((CorePackId, ItemsPart), new LocalContentDemoDataPart(source,
                new DataPackTableDeclaration(ItemTable, ItemBinding)));
            bindings.DataParts.Add((CorePackId, LabelsPart), new LocalContentDemoDataPart(source,
                new DataPackTableDeclaration(TextKeyTable, TextKeyBinding)));
            bindings.DataParts.Add((DlcPackId, ItemsPart), new LocalContentDemoDataPart(source, new DataPackTableDeclaration(ItemTable)));
            bindings.DataParts.Add((DlcPackId, LabelsPart), new LocalContentDemoDataPart(source, new DataPackTableDeclaration(TextKeyTable)));
            bindings.DataParts.Add((PatchPackId, ItemsPart), new LocalContentDemoDataPart(source, new DataPackTableDeclaration(ItemTable)));
            bindings.TextParts.Add((CorePackId, NamesPart), Translations("core_names",
                Translation(CoreTextKey, "Potion", "Potion"), Translation(ExtraTextKey, "Bandage", "Bandage")));
            bindings.TextParts.Add((DlcPackId, NamesPart), Translations("dlc_names", Translation(DlcTextKey, "Elixir", "Élixir")));
            bindings.TextParts.Add((PatchPackId, NamesPart), Translations("patch_names", Translation(CoreTextKey, "Large Potion", "")));
            bindings.TextParts.Add((PatchPackId, ExtraPart), Translations("patch_extra", Translation(ExtraTextKey, "Cloth Bandage", "Bandage de tissu")));
            bindings.TextTargetTables.Add(CorePackId, TextKeyTable);
            bindings.TextTargetTables.Add(DlcPackId, TextKeyTable);
            bindings.References.Add(CorePackId, new LocalContentDemoReference(ItemTable, CoreItemKey, TextKeyTable));
            bindings.References.Add(DlcPackId, new LocalContentDemoReference(ItemTable, DlcItemKey, TextKeyTable));
            bindings.LabelServices.Add((CorePackId, LocalContentDemoHost.LabelServiceKey), () => new PrefixLabelService(""));
            bindings.LabelServices.Add((PatchPackId, LocalContentDemoHost.LabelServiceKey), () => new PrefixLabelService("[Patch] "));
            bindings.LabelExtensions.Add((DlcPackId, LocalContentDemoHost.LabelExtensionKey), label => label + " [DLC]");
            bindings.LabelExtensions.Add((PatchPackId, LocalContentDemoHost.LabelExtensionKey), label => label + " [Local]");
            return bindings;
        }

        /// <summary>从经 Config 校验的 JSON 行解码标签外键与数量上限。</summary>
        private static LocalContentDemoItemRow DecodeItem(JSONNode row) => new(row["label"].Value, row["limit"].AsInt);

        /// <summary>标签声明只存有效行标记，完整键由 Config 保存。</summary>
        private static LocalContentDemoTextKeyRow DecodeTextKey(JSONNode row) => new();

        /// <summary>构造某来源、某目标的独立宽表及两列语言映射。</summary>
        private static LocalContentDemoTextPart Translations(string name, params LocalContentDemoTextRow[] rows) =>
            new(name, rows, new TextColumn<LocalContentDemoTextRow>("en", "en", row => row.Get("en")),
                new TextColumn<LocalContentDemoTextRow>("fr", "fr", row => row.Get("fr")));

        /// <summary>保存一行源译文，空翻译保留给目录的语言回退规则。</summary>
        private static LocalContentDemoTextRow Translation(string key, string english, string french) =>
            new(key, new Dictionary<string, string> { ["en"] = english, ["fr"] = french });

        /// <summary>以真实 Core Utility 生命周期提供基础或补丁标签前缀。</summary>
        private sealed class PrefixLabelService : ILocalContentLabelService
        {
            private readonly string mPrefix;
            public bool Initialized { get; set; }

            /// <summary>为一次批次保存选中实现的前缀。</summary>
            internal PrefixLabelService(string prefix) => mPrefix = prefix;

            /// <summary>实例无外部资源，初始化状态由 Core 容器设置。</summary>
            public void Init() { }

            /// <summary>实例无外部资源，停机状态由 Core 容器清除。</summary>
            public void Deinit() { }

            /// <summary>添加该 Core 实例的前缀；不可在初始化前或停机后调用。</summary>
            public string FormatLabel(string text) => Initialized ? mPrefix + text :
                throw new InvalidOperationException("The label service is not initialized.");
        }
    }
}
