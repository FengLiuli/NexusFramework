using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NexusFrameworkValidation;
using NUnit.Framework;

namespace NexusFramework.Config.Tests
{
    /// <summary>在源码联装工程内验证编辑器包校验器，不把校验工具引入 Config 或 UPM 依赖。</summary>
    public sealed class PackageValidatorTests
    {
        private const string LubanOwner = "com.code-philosophy.luban";
        private const string LubanAssembly = "Luban.Runtime";
        private const string MissingAssembly = "NexusFramework.UnknownAssemblyFixture";

        /// <summary>外部程序集装配映射必须尊重直接依赖；未知程序集检查不能被跳过。</summary>
        [Test]
        public void LubanAssemblyIsRecognizedOnlyWhenDependencyIsDeclared()
        {
            // 反射仅用于固定单一包的边界并调用同一实现；不复制规则或改仓库清单。
            var validator = typeof(PackageValidator);
            var infoType = validator.GetNestedType("PackageInfo", BindingFlags.NonPublic);
            var validate = validator.GetMethod("ValidateAsmdefs", BindingFlags.Static | BindingFlags.NonPublic);
            var package = Activator.CreateInstance(infoType, nonPublic: true);
            var packages = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(infoType));
            packages.Add(package);
            var fixture = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "nf-config-validator-" + Guid.NewGuid().ToString("N")));
            try
            {
                File.WriteAllText(Path.Combine(fixture.FullName, "Fixture.asmdef"),
                    "{\"name\":\"NexusFramework.Validation.Fixture\",\"references\":[\"Luban.Runtime\",\"NexusFramework.UnknownAssemblyFixture\"]}");
                infoType.GetField("Dir").SetValue(package, fixture.FullName);
                infoType.GetField("Name").SetValue(package, "com.nexusframework.test-validation");
                var valid = Validate(validate, infoType, package, packages, "{\"dependencies\":{\"com.code-philosophy.luban\":\"1.2.0\"}}");
                Assert.That(valid.Count, Is.EqualTo(1));
                Assert.That(valid.Single(), Does.Contain(MissingAssembly));
                var invalid = Validate(validate, infoType, package, packages, "{\"dependencies\":{}}");
                Assert.That(invalid.Count, Is.EqualTo(2));
                Assert.That(invalid.Single(message => message.Contains(LubanAssembly)), Does.Contain(LubanOwner));
                Assert.That(invalid.Count(message => message.Contains(MissingAssembly)), Is.EqualTo(1));
            }
            finally { fixture.Delete(recursive: true); }
        }

        [TestCase("NF_AVAILABLE", "com.nexusframework.config", true)]
        [TestCase("!NF_AVAILABLE", "com.nexusframework.config", false)]
        [TestCase("NF_AVAILABLE || UNITY_EDITOR", "com.nexusframework.config", false)]
        [TestCase("OTHER", "com.nexusframework.config", false)]
        [TestCase("NF_AVAILABLE", "com.nexusframework.other", false)]
        public void OptionalAssemblyRequiresAPositiveConstraintFromTheDependency(
            string condition, string owner, bool expected)
        {
            var check = typeof(PackageValidator).GetMethod("RequiresPackageSymbol",
                BindingFlags.NonPublic | BindingFlags.Static);
            var definition = "{\"defineConstraints\":[\"" + condition + "\"],\"versionDefines\":[" +
                "{\"name\":\"" + owner + "\",\"define\":\"NF_AVAILABLE\"}]}";
            Assert.AreEqual(expected, check.Invoke(null, new object[] { definition, "com.nexusframework.config" }));
        }

        /// <summary>执行菜单使用的完整校验；单独核对真实 Config 包的 Luban 映射，保留其他诊断。</summary>
        [Test]
        public void ConfigPackageHasNoUnresolvedLubanDependency()
        {
            var diagnostics = PackageValidator.ValidateAll();
            Console.WriteLine($"Package validation reported {diagnostics.Count} diagnostics.");
            foreach (var issue in diagnostics) Console.WriteLine(issue);
            Assert.That(diagnostics.Any(issue => issue.StartsWith("Assets/NexusFramework.Config/", StringComparison.Ordinal) &&
                issue.Contains(LubanAssembly)), Is.False);
        }

        /// <summary>只切换同一夹具的清单声明，调用 Validate Packages 实际使用的程序集检查。</summary>
        private static List<string> Validate(MethodInfo validate, Type infoType, object package, IList packages, string manifest)
        {
            infoType.GetField("Json").SetValue(package, manifest);
            var diagnostics = new List<string>();
            validate.Invoke(null, new[] { package, packages, diagnostics });
            return diagnostics;
        }
    }
}
