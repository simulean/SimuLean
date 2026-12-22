using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Headless;
using SimuLean.Resources;
using SimuLean.Results;
using SimuLean.Testing;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The footfall map: it paints a walk grid's floor from the run's footfall rows (the engine's numbers), for
    /// everybody or one walker, with the heat maps' common legend.</summary>
    public class FootfallMapTests
    {
        private readonly List<GameObject> made = new List<GameObject>();

        private T Make<T>(string name) where T : Component
        {
            var go = new GameObject(name);
            made.Add(go);
            return go.AddComponent<T>();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var go in made) if (go != null) Object.DestroyImmediate(go);
            made.Clear();
            OverlayVisuals.DestroyOrphans(UnityFootfallMap.VisualName);
        }

        [Test]
        public void AMapPaintedOutsidePlayLeavesNoDrawingInTheEditorOnceDestroyed()
        {
            OverlayVisuals.DestroyOrphans(UnityFootfallMap.VisualName);
            int before = OverlayVisuals.Count(UnityFootfallMap.VisualName);
            var grid = Make<UnityWalkGrid>("Floor");
            var map = Make<UnityFootfallMap>("Footfall");
            map.grid = grid;
            map.ShowNow(Run(grid, out _));
            Assert.IsTrue(map.Drawn);
            Assert.AreEqual(before + 1, OverlayVisuals.Count(UnityFootfallMap.VisualName), "its quad, hidden and never saved");

            Object.DestroyImmediate(map.gameObject);
            OverlayVisuals.DestroyOrphans(UnityFootfallMap.VisualName);   // what the editor does after a reload or on opening a scene
            Assert.AreEqual(before, OverlayVisuals.Count(UnityFootfallMap.VisualName), "no quad left drawn in every scene");

            var kept = Make<UnityFootfallMap>("Kept");
            kept.grid = grid;
            kept.ShowNow(Run(grid, out _));
            OverlayVisuals.DestroyOrphans(UnityFootfallMap.VisualName);
            Assert.IsTrue(kept.Drawn, "a map that is still there keeps its quad");
            kept.Release();
            Assert.AreEqual(before, OverlayVisuals.Count(UnityFootfallMap.VisualName), "released on demand");
        }

        // the reference model whose operators walk on a grid, with the grid under the id the scene's grid has in a model
        private static HeadlessModelFactory Run(UnityWalkGrid grid, out string id)
        {
            id = SceneExtractor.SpaceId(grid);
            var config = ReferenceModels.ResourceWalkGrid();
            config.WalkGrids[0].Id = id;
            foreach (var t in config.ResourceTeams) t.WalkGrid = id;
            var model = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
            model.BuildModel(config);
            model.StartModel();
            model.Clock.AdvanceClock(3000);
            return model;
        }

        [Test]
        public void TheMapPaintsTheCellsPeopleWalkedFromTheRunsFootfall()
        {
            var grid = Make<UnityWalkGrid>("Floor");
            var map = Make<UnityFootfallMap>("Footfall");
            map.grid = grid;
            var model = Run(grid, out string id);
            var rows = RunResults.FootfallOf(model).Where(r => r.Grid == id).ToList();
            Assert.Greater(rows.Count, 0, "the operators walked");

            Assert.IsFalse(map.Drawn, "nothing before it is shown");
            map.ShowNow(model);
            Assert.IsTrue(map.Drawn, "built, painted and shown in the same call");
            var footfall = model.Space.Grids[id].Footfall;
            Assert.AreEqual(footfall.Width, map.Texture.width, "a pixel per footfall cell, x");
            Assert.AreEqual(footfall.Depth, map.Texture.height, "and z");
            Assert.AreEqual(rows.Sum(r => r.Passes), map.Values.Sum(), 1e-3, "the cells' values are the rows' passes: nothing counted here");
            var pixels = map.Texture.GetPixels32();
            foreach (var r in rows) Assert.Greater(pixels[r.Z * footfall.Width + r.X].a, 0, $"a walked cell is painted ({r.X}, {r.Z})");
            int walked = rows.Select(r => (r.X, r.Z)).Distinct().Count();
            Assert.AreEqual(walked, pixels.Count(p => p.a > 0), "and only the walked cells");
            CollectionAssert.AreEqual(new[] { "ops" }, map.Walkers.ToArray(), "who walked on it");

            float busiest = rows.Max(r => r.Passes);
            Assert.LessOrEqual(map.ScaleMax, busiest, "red at the busiest cells (a percentile, never above the largest)");
            Assert.Greater(map.ScaleMax, 0f);

            map.walker = "nobody";
            map.ShowNow(model);
            Assert.AreEqual(0f, map.Values.Sum(), "another walker's map: none of these walks");
            Assert.AreEqual(0, map.Texture.GetPixels32().Count(p => p.a > 0));

            map.walker = "ops";
            map.statistic = UnityFootfallMap.FootfallStatistic.Occupancy;
            map.ShowNow(model);
            Assert.AreEqual(rows.Sum(r => r.OccupancyAvg), map.Values.Sum(), 1e-4, "by the mean occupancy: the rows' too");
        }

        [Test]
        public void TheMapHasTheHeatMapsLegendAndIsSwitchedAtOnce()
        {
            var grid = Make<UnityWalkGrid>("Floor");
            var map = Make<UnityFootfallMap>("Footfall");
            map.grid = grid;
            var model = Run(grid, out _);
            HeatMapLegend.Register(map);   // what enabling it in a run does
            try
            {
                map.Visible = true;   // what a shot's views= does (no run of the scene here: painted by the call below)
                map.ShowNow(model);
                Assert.IsTrue(map.LegendShown, "shown with its legend");
                Assert.IsNotNull(map.Legend, "a picture (a capture and a take composite it)");
                Assert.AreEqual("Footfall: passes", map.LegendTitle);
                Assert.AreEqual(UnityFootfallMap.TopOf(map.statistic, map.ScaleMax), map.LegendTop);
                Assert.AreEqual("Footfall: mean occupancy (ops)", UnityFootfallMap.TitleOf(UnityFootfallMap.FootfallStatistic.Occupancy, " ops "));
                CollectionAssert.Contains(HeatMapLegend.Maps.ToList(), map, "among the heat maps a picture composites");
                map.Visible = false;
                Assert.IsFalse(map.Drawn, "hidden at once");
                Assert.IsFalse(map.LegendShown);
            }
            finally { HeatMapLegend.Unregister(map); }
        }

        [Test]
        public void WithoutARunOrWalksThereIsNothingToSwitch()
        {
            var grid = Make<UnityWalkGrid>("Floor");
            var map = Make<UnityFootfallMap>("Footfall");
            map.grid = grid;
            Assert.IsFalse(map.InRun, "no run: the HUD shows no switch");
            map.Visible = true;
            Assert.IsFalse(map.Drawn, "and nothing is drawn");
            Assert.IsNull(map.GridOf(null, out _));
            Assert.AreEqual(1f, UnityFootfallMap.ScaleFor(0f, new float[] { 0f, 0f }), "never a scale of 0");
            Assert.AreEqual(7f, UnityFootfallMap.ScaleFor(7f, new float[] { 30f }), "the value given wins");
        }

        private static WalkGridCellStatistics Row(string id, string kind, string walker, int x, int passes)
            => new WalkGridCellStatistics { Grid = id, Kind = kind, Walker = walker, X = x, Z = 0, Passes = passes };

        [Test]
        public void ATeamAndAnElementOfOneNameAreTwoWalkers()
        {
            var grid = Make<UnityWalkGrid>("Floor");
            var map = Make<UnityFootfallMap>("Footfall");
            map.grid = grid;
            var model = Run(grid, out string id);
            map.ShowNow(model);
            var engine = model.Space.Grids[id];
            var rows = new List<WalkGridCellStatistics>
            {
                Row(id, WalkGridFootfall.Team, "Triage", 0, 3), Row(id, WalkGridFootfall.Items, "Triage", 1, 5),
                Row(id, WalkGridFootfall.Team, "Porters", 2, 7),
            };

            map.walker = "";
            map.Refresh(rows, id, engine);
            CollectionAssert.AreEqual(new[] { "team:Triage", "items:Triage", "Porters" }, map.Walkers.ToArray(),
                                      "the shared name listed with its kind, the other plain");
            Assert.AreEqual(15f, map.Values.Sum(), 1e-4, "everybody");

            map.walker = "team:Triage";
            map.Refresh(rows, id, engine);
            Assert.AreEqual(3f, map.Values.Sum(), 1e-4, "the team alone");
            map.walker = "items:Triage";
            map.Refresh(rows, id, engine);
            Assert.AreEqual(5f, map.Values.Sum(), 1e-4, "the element's items alone");
            map.walker = "Triage";
            map.Refresh(rows, id, engine);
            Assert.AreEqual(8f, map.Values.Sum(), 1e-4, "the bare name: both");
            map.walker = "team:Porters";
            map.Refresh(rows, id, engine);
            Assert.AreEqual(7f, map.Values.Sum(), 1e-4, "a kind is accepted without a clash too");
        }

        [Test]
        public void ACapturesViewsSwitchTheMapForThePictureOnly()
        {
            var map = Make<UnityFootfallMap>("Footfall");
            var switches = SimuLeanCommands.CaptureViews("Footfall Map");
            Assert.AreEqual(1, switches.Count);
            var applied = ShotViews.Apply(switches);
            Assert.IsTrue(map.Visible, "shown for the picture");
            ShotViews.Restore(applied);
            Assert.IsFalse(map.Visible, "and put back");
            Assert.AreEqual(0, SimuLeanCommands.CaptureViews("").Count, "none asked");
            Assert.Throws<System.ArgumentException>(() => SimuLeanCommands.CaptureViews("No Such View"), "a view the scene lacks is refused");
        }

        [Test]
        public void TheGridsFootfallCellSizeReachesTheModel()
        {
            var grid = Make<UnityWalkGrid>("Floor");
            grid.size = new Vector2(4f, 4f); grid.cellSize = 0.5f; grid.footfallCellSize = 2f;
            grid.rows = Enumerable.Repeat(new string('.', 8), 8).ToList();
            grid.bakedWith = grid.ListsKey();
            var config = grid.ToConfig("g");
            Assert.AreEqual(2.0, config.FootfallCellSize, 1e-9);
            var engine = SimuLean.Serialization.ResourceBuild.BuildGrid(config);
            Assert.AreEqual(4, engine.Footfall.Factor, "four grid cells a side");
            Assert.AreEqual(2, engine.Footfall.Width);
        }
    }
}
