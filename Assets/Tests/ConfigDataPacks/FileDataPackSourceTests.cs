using System;
using System.IO;
using System.Text;
using Luban.SimpleJSON;
using configprobe;
using NUnit.Framework;
using UnityEngine;

namespace NexusFramework.Config.Tests
{
    public sealed class FileDataPackSourceTests
    {
        private const string TableName = "tbconfigdemoprobe";
        private static readonly DataPackId sBase = new("core");
        private static readonly DataPackId sOverlay = new("com.nexus.resources");
        private static readonly DataPackRowBinding sBinding = DataPackRowBinding.Create(new[]
        {
            new DataPackColumn("ID", DataPackColumnType.String),
            new DataPackColumn("is_void", DataPackColumnType.Boolean),
            new DataPackColumn("stack_limit", DataPackColumnType.Int32)
        }, ItemRow.DeserializeItemRow);
        private string mRoot;

        [SetUp]
        public void SetUp() => mRoot = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "nf-config-file-" + Guid.NewGuid().ToString("N"))).FullName;

        [TearDown]
        public void TearDown() => Directory.Delete(mRoot, recursive: true);

        [Test]
        public void FileAndResourcesReadTheSameFormalDemoExports()
        {
            foreach (var pack in new[] { sBase, sOverlay })
            {
                var path = $"DataPacks/{pack.Value}/{TableName}";
                var export = Resources.Load<TextAsset>(path);
                Assert.That(export, Is.Not.Null, $"Missing formal demo export: Resources/{path}.json");
                Write(pack, TableName, export.text);
            }
            var files = new FileDataPackSource(mRoot);
            var resources = new ResourcesDataPackSource();
            foreach (var pack in new[] { sBase, sOverlay })
                Assert.That(files.Load(pack, TableName).ToString(), Is.EqualTo(resources.Load(pack, TableName).ToString()));

            using var host = new ConfigTestArchitecture(files);
            host.Initialize();
            var model = host.GetModel<TableModel>();
            Assert.That(model.RegisterDataPack(new DataPackEntry(sBase, 0, new DataPackTableDeclaration(TableName, sBinding))).Tables[0].Status,
                Is.EqualTo(DataPackTableStatus.Created));
            Assert.That(model.RegisterDataPack(new DataPackEntry(sOverlay, 10, new DataPackTableDeclaration(TableName))).Tables[0].Status,
                Is.EqualTo(DataPackTableStatus.Merged));
            var result = model.GetTable<ItemRow>(TableName);
            Assert.That(result.Count, Is.EqualTo(3));
            Assert.That(result.Get("core:item.tonic").StackLimit, Is.EqualTo(24));
        }

        [Test]
        public void FileDistinguishesMissingEmptyNullAndTruncatedInputs()
        {
            var source = new FileDataPackSource(mRoot);
            Assert.That(ReferenceEquals(source.Load(sBase, "tbmissing"), null), Is.True);
            Write(sBase, "tbempty", "[]");
            Write(sBase, "tbnull", "null");
            Write(sBase, "tbtruncated", "[{\"ID\":\"core:item.tonic\"}");
            using var host = new ConfigTestArchitecture(source);
            host.Initialize();
            var model = host.GetModel<TableModel>();
            var result = model.RegisterDataPack(new DataPackEntry(sBase, 0,
                new DataPackTableDeclaration("tbmissing", sBinding), new DataPackTableDeclaration("tbempty", sBinding),
                new DataPackTableDeclaration("tbnull", sBinding), new DataPackTableDeclaration("tbtruncated", sBinding)));
            Assert.That(result.Tables[0].Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.MissingTableData));
            Assert.That(result.Tables[1].Status, Is.EqualTo(DataPackTableStatus.Created));
            Assert.That(model.GetTable<ItemRow>("tbempty").Count, Is.Zero);
            Assert.That(result.Tables[2].Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.InvalidTableData));
            Assert.That(result.Tables[3].Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.LoadFailed));
            Assert.That(result.Tables[3].Diagnostic.Message, Does.Contain("tbtruncated.json"));
        }

        [Test]
        public void ADirectoryAtAFilePathIsNotReportedAsMissing()
        {
            Directory.CreateDirectory(Path.Combine(mRoot, sBase.Value, TableName + ".json"));
            using var host = new ConfigTestArchitecture(new FileDataPackSource(mRoot));
            host.Initialize();
            var result = host.GetModel<TableModel>().RegisterDataPack(new DataPackEntry(sBase, 0, new DataPackTableDeclaration(TableName, sBinding)));
            Assert.That(result.Tables[0].Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.LoadFailed));
        }

        [TestCase("[][{\"ID\":\"core:item.tonic\",\"is_void\":false,\"stack_limit\":999}]")]
        [TestCase("[{\"ID\":\"core:item.tonic\",\"is_void\":false,\"stack_limit\":999},]")]
        [TestCase("[{\"ID\":\"core:item.tonic\",\"is_void\":false,\"stack_limit\":0999}]")]
        public void MalformedDocumentDoesNotOverridePublishedRows(string text)
        {
            Write(sBase, TableName, "[{\"ID\":\"core:item.tonic\",\"is_void\":false,\"stack_limit\":12}]");
            Write(sOverlay, TableName, text);
            using var host = new ConfigTestArchitecture(new FileDataPackSource(mRoot));
            host.Initialize();
            var model = host.GetModel<TableModel>();
            Assert.That(model.RegisterDataPack(new DataPackEntry(sBase, 0, new DataPackTableDeclaration(TableName, sBinding))).Tables[0].Status,
                Is.EqualTo(DataPackTableStatus.Created));
            var result = model.RegisterDataPack(new DataPackEntry(sOverlay, 10, new DataPackTableDeclaration(TableName)));
            Assert.That(result.Tables[0].Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.LoadFailed));
            Assert.That(model.GetTable<ItemRow>(TableName).Get("core:item.tonic").StackLimit, Is.EqualTo(12));
        }

        [TestCase("../items")]
        [TestCase("items.json")]
        public void FileRejectsDataNamesThatCouldBypassRootComposition(string name) =>
            Assert.Throws<ArgumentException>(() => new FileDataPackSource(mRoot).Load(sBase, name));

        /// <summary>重复成员按解码后列名判定；其他语法拒绝不能损伤先前发布或后续表。</summary>
        [TestCase("[{\"ID\":\"core:item.tonic\",\"is_void\":false,\"stack_limit\":99,\"stack_limit\":999}]")]
        [TestCase("[{\"ID\":\"core:item.tonic\",\"is_void\":false,\"stack_limit\":99,\"stack_\\u006cimit\":999}]")]
        [TestCase("[{\"ID\":\"core:item.tonic\",\"is_void\":false,\"stack_limit\":999,\"extra\":{\"x\":1,\"\\u0078\":2}}]")]
        [TestCase("[] []")]
        [TestCase(" \uFEFF[]")]
        [TestCase("[\"\\q\"]")]
        [TestCase("[\"\u0001\"]")]
        public void RejectedTextLeavesExistingTableAndContinuesToNextTable(string text)
        {
            Write(sOverlay, TableName, text);
            AssertRejectedOverlay(DataPackDiagnosticCode.LoadFailed);
        }

        /// <summary>即使非法字节位于不会被业务解码的列，也必须在文件边界拒绝。</summary>
        [TestCase("utf8")]
        [TestCase("utf8-bom")]
        [TestCase("utf16-le")]
        [TestCase("utf16-be")]
        [TestCase("utf32-le")]
        [TestCase("utf32-be")]
        public void InvalidByteSequencesAreNotSilentlyReplaced(string format)
        {
            var encoding = GetEncoding(format);
            var invalid = format switch
            {
                "utf16-le" => new byte[] { 0x00, 0xD8 },
                "utf16-be" => new byte[] { 0xD8, 0x00 },
                "utf32-le" => new byte[] { 0x00, 0x00, 0x11, 0x00 },
                "utf32-be" => new byte[] { 0x00, 0x11, 0x00, 0x00 },
                _ => new byte[] { 0xC3, 0x28 }
            };
            using var bytes = new MemoryStream();
            AppendBytes(bytes, encoding.GetPreamble());
            AppendBytes(bytes, encoding.GetBytes("[{\"ID\":\"core:item.tonic\",\"is_void\":false,\"stack_limit\":999,\"extra\":\""));
            AppendBytes(bytes, invalid);
            AppendBytes(bytes, encoding.GetBytes("\"}]"));
            File.WriteAllBytes(GetPath(sOverlay, TableName), bytes.ToArray());
            AssertRejectedOverlay(DataPackDiagnosticCode.LoadFailed);
        }

        /// <summary>从文件解码到节点均保留字符串中的 BOM、Unicode、转义标点和空字符串。</summary>
        [TestCase("utf8")]
        [TestCase("utf8-bom")]
        [TestCase("utf16-le")]
        [TestCase("utf16-be")]
        [TestCase("utf32-le")]
        [TestCase("utf32-be")]
        public void ValidEncodedFilesPreserveLiteralAndEscapedCharacters(string format)
        {
            var encoding = GetEncoding(format);
            File.WriteAllText(GetPath(sBase, TableName),
                "[{\"literal\":\"a\uFEFF\u6C49\U0001F680\\\"\\\\\\/\\n\",\"escaped\":\"a\\uFEFF\\u6C49\\uD83D\\uDE80\\\"\\\\\\/\\n\",\"empty\":\"\"}]", encoding);
            var row = new FileDataPackSource(mRoot).Load(sBase, TableName)[0];
            const string expected = "a\uFEFF\u6C49\U0001F680\"\\/\n";
            Assert.That(row["escaped"].Value, Is.EqualTo(expected));
            Assert.That(row["literal"].Value, Is.EqualTo(expected));
            Assert.That(row["empty"].Value, Is.Empty);
        }

        /// <summary>数学上确为 Int32 的数字在真实生成解码器的 AsInt 入口保持精确。</summary>
        [TestCase("24", 24)]
        [TestCase("24.0", 24)]
        [TestCase("2.4e1", 24)]
        [TestCase("240000000000000000000000e-22", 24)]
        [TestCase("-0", 0)]
        [TestCase("0e999999999999999999999999999", 0)]
        [TestCase("2147483647.000", int.MaxValue)]
        [TestCase("-21474836480e-1", int.MinValue)]
        public void ExactInt32LiteralsReachTheGeneratedDecoder(string number, int expected)
        {
            Write(sBase, TableName, "[{\"ID\":\"core:item.tonic\",\"is_void\":false,\"stack_limit\":" + number + "}]");
            using var host = new ConfigTestArchitecture(new FileDataPackSource(mRoot));
            host.Initialize();
            var model = host.GetModel<TableModel>();
            var result = model.RegisterDataPack(new DataPackEntry(sBase, 0, new DataPackTableDeclaration(TableName, sBinding))).Tables[0];
            Assert.That(result.Status, Is.EqualTo(DataPackTableStatus.Created), result.Diagnostic?.Message);
            Assert.That(model.GetTable<ItemRow>(TableName).Get("core:item.tonic").StackLimit, Is.EqualTo(expected));
        }

        /// <summary>近整数、非零下溢和越界保持数字身份，由列校验报告，而非作为文件语法错误。</summary>
        [TestCase("24.0000000000000000001")]
        [TestCase("23.9999999999999999999")]
        [TestCase("2147483647.0000000001")]
        [TestCase("-2147483648.0000000001")]
        [TestCase("2147483648")]
        [TestCase("-2147483649")]
        [TestCase("1e-400")]
        [TestCase("1e999999999999999999999999999")]
        [TestCase("1e-99999999999999999999999999")]
        public void InexactOrOutOfRangeIntegerLiteralsReportColumnContext(string number)
        {
            Write(sOverlay, TableName, "[{\"ID\":\"core:item.tonic\",\"is_void\":false,\"stack_limit\":" + number + "}]");
            var issue = AssertRejectedOverlay(DataPackDiagnosticCode.InvalidColumnValue);
            Assert.That(issue.Column, Is.EqualTo("stack_limit"));
            Assert.That(issue.RowKey, Is.EqualTo("core:item.tonic"));
            Assert.That(issue.RowIndex, Is.Zero);
        }

        /// <summary>极大但词法合法的数字不能退化成可通过 String 校验的节点。</summary>
        [Test]
        public void ExtremeNumericLiteralDoesNotPassStringValidation()
        {
            Write(sBase, TableName, "[{\"ID\":\"core:item.tonic\",\"is_void\":false,\"label\":1e999999999999999999999999999}]");
            var source = new FileDataPackSource(mRoot);
            Assert.That(source.Load(sBase, TableName)[0]["label"].IsNumber, Is.True);
            using var host = new ConfigTestArchitecture(source);
            host.Initialize();
            var binding = DataPackRowBinding.Create(new[]
            {
                new DataPackColumn("ID", DataPackColumnType.String),
                new DataPackColumn("is_void", DataPackColumnType.Boolean),
                new DataPackColumn("label", DataPackColumnType.String)
            }, (JSONNode row) => row["label"].Value);
            var result = host.GetModel<TableModel>().RegisterDataPack(new DataPackEntry(sBase, 0, new DataPackTableDeclaration(TableName, binding)));
            Assert.That(result.Tables[0].Diagnostic.Code, Is.EqualTo(DataPackDiagnosticCode.InvalidColumnValue));
            Assert.That(result.Tables[0].Diagnostic.Column, Is.EqualTo("label"));
        }

        /// <summary>单一合法对象仍不是表；源解析与逐表根节点检验分开。</summary>
        [Test]
        public void ObjectRootIsInvalidTableDataRatherThanLoadFailure()
        {
            Write(sOverlay, TableName, "{}");
            AssertRejectedOverlay(DataPackDiagnosticCode.InvalidTableData);
        }

        /// <summary>共同检查逐表失败、不改已发布读视图、同包下一表仍成功。</summary>
        private DataPackDiagnostic AssertRejectedOverlay(DataPackDiagnosticCode code)
        {
            Write(sBase, TableName, "[{\"ID\":\"core:item.tonic\",\"is_void\":false,\"stack_limit\":12}]");
            Write(sOverlay, "tbcompanion", "[{\"ID\":\"com.nexus.resources:item.companion\",\"is_void\":false,\"stack_limit\":42}]");
            using var host = new ConfigTestArchitecture(new FileDataPackSource(mRoot));
            host.Initialize();
            var model = host.GetModel<TableModel>();
            Assert.That(model.RegisterDataPack(new DataPackEntry(sBase, 0, new DataPackTableDeclaration(TableName, sBinding))).Tables[0].Status,
                Is.EqualTo(DataPackTableStatus.Created));
            var existing = model.GetTable<ItemRow>(TableName);
            var result = model.RegisterDataPack(new DataPackEntry(sOverlay, 10, new DataPackTableDeclaration(TableName),
                new DataPackTableDeclaration("tbcompanion", sBinding)));
            // 先核对逐表结算，即使坏输入意外覆盖成功也会有明确失败位置。
            Assert.That(result.Accepted, Is.True);
            Assert.That(result.Tables[1].Status, Is.EqualTo(DataPackTableStatus.Created));
            Assert.That(model.GetTable<ItemRow>("tbcompanion").Get("com.nexus.resources:item.companion").StackLimit, Is.EqualTo(42));
            Assert.That(result.Tables[0].Status, Is.EqualTo(DataPackTableStatus.Failed), result.Tables[0].Diagnostic?.Message);
            Assert.That(result.Tables[0].Diagnostic?.Code, Is.EqualTo(code));
            if (code == DataPackDiagnosticCode.LoadFailed)
                Assert.That(result.Tables[0].Diagnostic?.Message, Does.Contain(TableName + ".json"));
            Assert.That(existing.Get("core:item.tonic").StackLimit, Is.EqualTo(12));
            return result.Tables[0].Diagnostic;
        }

        /// <summary>为相同文档选择有无 BOM 及不同端序，避免夹具依赖系统代码页。</summary>
        private static Encoding GetEncoding(string format) => format switch
        {
            "utf8" => new UTF8Encoding(false, true),
            "utf8-bom" => new UTF8Encoding(true, true),
            "utf16-le" => new UnicodeEncoding(false, true, true),
            "utf16-be" => new UnicodeEncoding(true, true, true),
            "utf32-le" => new UTF32Encoding(false, true, true),
            "utf32-be" => new UTF32Encoding(true, true, true),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };

        /// <summary>拼接已编码文件头、非法序列和完整后缀。</summary>
        private static void AppendBytes(Stream stream, byte[] bytes) => stream.Write(bytes, 0, bytes.Length);

        /// <summary>只在每例独有的临时根目录下创建输入。</summary>
        private string GetPath(DataPackId pack, string name) =>
            Path.Combine(Directory.CreateDirectory(Path.Combine(mRoot, pack.Value)).FullName, name + ".json");

        /// <summary>写入无 BOM 的常规 UTF-8 夹具。</summary>
        private void Write(DataPackId pack, string name, string json) => File.WriteAllText(GetPath(pack, name), json);
    }
}
