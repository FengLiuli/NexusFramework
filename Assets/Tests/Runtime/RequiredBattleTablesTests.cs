using System;
using System.IO;
using Luban.SimpleJSON;
using NexusFramework.GAS.Config;
using NexusFramework.GAS.Models;
using NUnit.Framework;
using UnityEngine;

namespace NexusFramework.GAS.Tests.Runtime
{
    public sealed class RequiredBattleTablesTests
    {
        [Test]
        public void OptionalStartupRemainsAvailableWithoutTables()
        {
            var loader = new LubanConfigLoader();
            Assert.IsEmpty(loader.ValidateConfigs());
            var model = new ConfigModel();
            loader.RegisterAllConfigTo(model);
            Assert.IsFalse(model.GetAscConfig(0).HasValue);
        }

        [TestCase("missing", "tables not loaded")]
        [TestCase("empty", "missing row")]
        [TestCase("bad", "missing ability 987654")]
        public void RequiredStartupFailsBeforeRegistration(string mode, string reason)
        {
            var loader = new LubanConfigLoader();
            if (mode == "empty") loader.LoadTables(_ => new JSONArray());
            if (mode == "bad")
            {
                loader.LoadTables(file =>
                {
                    var path = Path.Combine(Application.dataPath, "Demo/DataGenerated/Luban/Json/GAS", file + ".json");
                    var rows = JSON.Parse(File.ReadAllText(path));
                    if (file == "exgas_tbasc") rows[0]["Ability"][0] = 987654;
                    return rows;
                });
            }
            var model = new ConfigModel();
            var error = Assert.Throws<InvalidOperationException>(() => loader.RegisterRequiredActor(model, 0));
            StringAssert.Contains(reason, error.Message);
            Assert.IsFalse(model.GetAscConfig(0).HasValue);
        }
    }
}
