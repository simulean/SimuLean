using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The places' orientation convention (a person at a place looks along its −Z — an unturned place faces its model's
    /// front —, a person on a lying place lies along its Z, head to +Z) and the library models that follow it; and that the
    /// views draw a move that takes no model time at once unless a custom animation is switched on.
    /// </summary>
    public class PlaceConventionTests
    {
        private readonly List<GameObject> made = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var go in made) if (go != null) Object.DestroyImmediate(go);
            made.Clear();
        }

        private Transform Place(string name, Transform parent, float yaw = 0f)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return t;
        }

        [Test]
        public void AnUnturnedPlaceFacesItsModelsFrontAndATurnedOneItsOwnMinusZ()
        {
            var model = new GameObject("Model");
            made.Add(model);
            model.transform.rotation = Quaternion.Euler(0f, 35f, 0f);
            var seat = Place(ServicePlaces.NameOf(PlaceRole.Occupant, PlacePose.Sit, 0), model.transform);
            Assert.Greater(Vector3.Dot(ServiceRule.Facing(seat), -model.transform.forward), 0.999f, "the model's front (−Z)");
            var turned = Place(ServicePlaces.NameOf(PlaceRole.Staff, PlacePose.Work, 0), model.transform, 90f);
            Assert.Greater(Vector3.Dot(ServiceRule.Facing(turned), -turned.forward), 0.999f, "a turned place: its own −Z");
        }

        [Test]
        public void APersonOnAnUnturnedLyingPlaceLiesHeadToTheModelsBack()
        {
            var model = new GameObject("Model");
            made.Add(model);
            model.transform.rotation = Quaternion.Euler(0f, -60f, 0f);
            var couch = Place(ServicePlaces.NameOf(PlaceRole.Occupant, PlacePose.Lie, 0), model.transform);
            Vector3 head = ServiceRule.LyingRotation(couch) * Vector3.back;
            head.y = 0f;
            Assert.Greater(Vector3.Dot(head.normalized, model.transform.forward), 0.999f);
        }

        [Test]
        public void ZeroTimeMovesAreDrawnAtOnceUnlessACustomAnimationIsSwitchedOn()
        {
            var go = new GameObject("Views");
            made.Add(go);
            Assert.IsFalse(go.AddComponent<PersonAnimator>().animatePlaceMoves, "no walk in / out / between places by default");
            Assert.IsFalse(go.AddComponent<ItemCarrier>().animateTransfers, "no carrier roll or slide by default");
        }

        // ── the library's places ─────────────────────────────────────────────

        private static IEnumerable<(string path, GameObject model)> LibraryAssets()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:GameObject", LibraryModels.Roots().ToArray()))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go != null) yield return (path, go);
            }
        }

        private static readonly string[] RoomKinds = { "Bay", "Room", "Box", "Theatre", "Gantry" };

        [Test]
        public void EveryLibraryModelsPlacesFollowTheConvention()
        {
            var problems = new List<string>();
            int models = 0;
            foreach (var (path, model) in LibraryAssets())
            {
                var root = model.transform;
                // Place_<n> alone is a vehicle's load slot (MilkRunTrainView), not a service place
                var nodes = root.GetComponentsInChildren<Transform>(true)
                                .Where(t => t.name.StartsWith(ServicePlaces.Prefix, System.StringComparison.Ordinal)
                                            && !System.Text.RegularExpressions.Regex.IsMatch(t.name, @"^Place_\d+$")).ToList();
                if (nodes.Count == 0) continue;
                models++;
                string who = System.IO.Path.GetFileNameWithoutExtension(path);
                var places = new List<Place>();
                foreach (var t in nodes)
                {
                    if (!ServicePlaces.TryGet(t, out var p)) { problems.Add($"{who}: '{t.name}' is no place name"); continue; }
                    places.Add(p);
                    Vector3 up = Quaternion.Inverse(root.rotation) * t.rotation * Vector3.up;
                    if (up.y < 0.999f) problems.Add($"{who}: {t.name} is tilted (only a turn about the vertical is a place's)");
                }
                foreach (var g in places.GroupBy(p => p.Point.name).Where(g => g.Count() > 1))
                    problems.Add($"{who}: {g.Key} appears {g.Count()} times");

                Vector3 Local(Transform t) => root.InverseTransformPoint(t.position);
                var target = places.FirstOrDefault(p => p.Role == PlaceRole.Occupant).Point
                             ?? places.FirstOrDefault(p => p.Role == PlaceRole.Carrier).Point;
                foreach (var p in places)
                {
                    if (p.Role != PlaceRole.Staff || (p.Pose != PlacePose.Stand && p.Pose != PlacePose.Work)) continue;
                    Vector3 to = (target != null ? Local(target) : Vector3.zero) - Local(p.Point);
                    to.y = 0f;
                    if (to.magnitude < 0.2f) continue;
                    Vector3 face = Quaternion.Inverse(root.rotation) * ServiceRule.Facing(p.Point);
                    if (Vector3.Dot(face, to.normalized) < 0.2f)
                        problems.Add($"{who}: {p.Point.name} looks away from what it serves (turn the node to face it)");
                }

                bool room = RoomKinds.Any(k => who.IndexOf(k, System.StringComparison.Ordinal) >= 0);
                bool beds = places.Any(p => p.Role == PlaceRole.Carrier || p.Pose == PlacePose.Lie);
                if (room && !places.Any(p => p.Role == PlaceRole.Occupant || p.Role == PlaceRole.Carrier))
                    problems.Add($"{who}: a room with no occupant or carrier place");
                if (room && beds && !places.Any(p => p.Role == PlaceRole.Staff))
                    problems.Add($"{who}: a bed space with no staff place");
            }
            Assert.Greater(models, 10, "the library's models with places are read");
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        /// <summary>The waiting chairs' seats face the model's +X (the kit's frame), so a seated patient looks there —
        /// not along the row, which an unturned seat place would make them do.</summary>
        [Test, RequiresPack(SimuLeanPacks.Healthcare)]
        public void APatientOnAWaitingChairFacesOutOfTheSeat()
        {
            var model = LibraryModels.Load("WaitingChairs/Seat_Row");
            Assert.IsNotNull(model, "the waiting chair row");
            var seat = model.transform.GetComponentsInChildren<Transform>(true)
                            .FirstOrDefault(t => t.name == ServicePlaces.NameOf(PlaceRole.Occupant, PlacePose.Sit, 0));
            Assert.IsNotNull(seat, "its seat place");
            Vector3 face = Quaternion.Inverse(model.transform.rotation) * ServiceRule.Facing(seat);
            Assert.Greater(Vector3.Dot(face, Vector3.right), 0.99f, $"faces {face}, not out of the seat (+X)");
        }
    }
}
