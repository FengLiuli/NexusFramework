using System;
using System.IO;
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

        private void Write(DataPackId pack, string name, string json)
        {
            var folder = Directory.CreateDirectory(Path.Combine(mRoot, pack.Value));
            File.WriteAllText(Path.Combine(folder.FullName, name + ".json"), json);
        }
    }
}
