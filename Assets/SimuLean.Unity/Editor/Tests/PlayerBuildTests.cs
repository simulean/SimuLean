using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using SimuLean.Serialization;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// What a player build relies on and the editor does not exercise: its own writable root, the settings defaults when
    /// it has no settings file, and data tables that run on the rows stored in the scene (no project database, no files).
    /// </summary>
    public class PlayerBuildTests
    {
        [Test]
        public void ThePlayerRootIsAFolderOfTheProductUnderDocuments()
        {
            string root = ResultsOutput.PlayerRoot;
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            Assert.IsTrue(Path.IsPathRooted(root));
            if (string.IsNullOrEmpty(documents)) { StringAssert.StartsWith(Path.GetFullPath(Application.persistentDataPath), root); return; }
            StringAssert.StartsWith(Path.Combine(Path.GetFullPath(documents), "SimuLean"), root);
            Assert.AreEqual("SimuLean", Path.GetFileName(Path.GetDirectoryName(root)));
            Assert.AreEqual(-1, Path.GetFileName(root).IndexOfAny(Path.GetInvalidFileNameChars()));
        }

        [Test]
        public void AFolderWithoutSettingsGetsTheDefaults()
        {
            string folder = Path.Combine(Application.temporaryCachePath, "no_settings_" + Guid.NewGuid().ToString("N"));
            var s = SimuLeanProjectSettings.Load(folder);
            Assert.AreEqual("SimuLeanResults", s.resultsFolder);
            Assert.AreEqual(SimuLeanProjectSettings.DefaultDatabase, s.databasePath);
            Assert.AreEqual(0.95, s.confidence, 1e-12);
            Assert.AreEqual(Path.Combine(folder, "SimuLeanResults"), ResultsOutput.Folder(folder));
            Assert.AreEqual(Path.Combine(folder, "SimuLeanResults"), ResultsOutput.Folder(folder, "Some_Model"),
                "a model with no scene under the models folder writes into the results folder itself");
        }

        [Test]
        public void StoredRowsOnlyTakesTheLoadedCopyOfAnSqlTableWithoutReadingTheDatabase()
        {
            var go = new GameObject("Orders") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var t = go.AddComponent<UnityDataTable>();
                t.source = DataSourceKind.Sql;
                t.sql = "SELECT id FROM orders";
                t.Rows = new Dictionary<string, List<string>> { ["id"] = new List<string> { "A", "B" } };   // the copy kept at Load
                string missing = Path.Combine(Application.temporaryCachePath, "absent_" + Guid.NewGuid().ToString("N"), "none.db");
                var snap = t.Snapshot(missing, out string warning, storedRowsOnly: true);
                Assert.IsNull(warning);
                CollectionAssert.AreEqual(new[] { "A", "B" }, snap.Columns["id"]);
                Assert.IsFalse(File.Exists(missing), "no database is opened");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void StoredRowsOnlyTakesTheLoadedCopyOfAFileReadAtRun()
        {
            var go = new GameObject("Plan") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var t = go.AddComponent<UnityDataTable>();
                t.source = DataSourceKind.File;
                t.fileName = "no_such_file_" + Guid.NewGuid().ToString("N") + ".csv";
                t.readFileAtRun = true;
                t.Rows = new Dictionary<string, List<string>> { ["block"] = new List<string> { "B1" } };
                var snap = t.Snapshot(null, out _, storedRowsOnly: true);
                CollectionAssert.AreEqual(new[] { "B1" }, snap.Columns["block"]);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void StoredRowsOnlyRefusesATableThatWasNeverLoadedNamingIt()
        {
            var go = new GameObject("Rota") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var t = go.AddComponent<UnityDataTable>();
                t.source = DataSourceKind.Sql;
                t.sql = "SELECT * FROM rota";
                var e = Assert.Throws<InvalidOperationException>(() => t.Snapshot(null, out _, storedRowsOnly: true));
                StringAssert.Contains("'Rota'", e.Message);
                StringAssert.Contains("Load it in the editor", e.Message);

                t.source = DataSourceKind.Inline;   // an empty inline table is just empty
                Assert.AreEqual(0, t.Snapshot(null, out _, storedRowsOnly: true).Columns.Count);
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
