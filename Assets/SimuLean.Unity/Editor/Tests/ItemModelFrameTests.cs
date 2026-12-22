using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The library's item models are in the vehicle frame — their leading end on local +Z, their right on +X — because
    /// every item view turns an item so that its +Z points the way it travels (architecture §4.8, <i>The item frame</i>).
    /// A model exported with its front on −Z would ride backwards along every line. The carriers of the car body keep that
    /// frame, so the body sits on their socket with identity rotation.
    /// </summary>
    public class ItemModelFrameTests
    {
        private static GameObject Model(string path)
        {
            var asset = LibraryModels.Load(path);
            Assert.IsNotNull(asset, path);
            return asset;
        }

        private static Transform Node(GameObject root, string name)
        {
            var t = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == name);
            Assert.IsNotNull(t, $"{root.name}: node {name}");
            return t;
        }

        // a node's position in the model root's own axes
        private static Vector3 Local(GameObject root, string name) => root.transform.InverseTransformPoint(Node(root, name).position);

        // the highest vertex of the model's LOD0 meshes, in the root's axes (kit pieces import readable)
        private static Vector3 Highest(GameObject root)
        {
            Vector3 best = new Vector3(0f, float.NegativeInfinity, 0f);
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.name.EndsWith("_LOD0") || mf.sharedMesh == null) continue;
                Assert.IsTrue(mf.sharedMesh.isReadable, $"{mf.name} is readable (a kit piece)");
                foreach (var v in mf.sharedMesh.vertices)
                {
                    Vector3 p = root.transform.InverseTransformPoint(mf.transform.TransformPoint(v));
                    if (p.y > best.y) best = p;
                }
            }
            Assert.IsFalse(float.IsNegativeInfinity(best.y), $"{root.name}: a LOD0 mesh");
            return best;
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheCarBodyHasItsNoseOnLocalPlusZ()
        {
            var body = Model("CarBody/CarBody.fbx");
            foreach (var front in new[] { "Wheel_FL", "Wheel_FR" })
                Assert.AreEqual(1.30f, Local(body, front).z, 0.02f, $"{front}: the front axle ahead, on +Z");
            foreach (var rear in new[] { "Wheel_RL", "Wheel_RR" })
                Assert.AreEqual(-1.35f, Local(body, rear).z, 0.02f, $"{rear}: the rear axle behind, on −Z");
            Assert.Less(Local(body, "Wheel_FL").x, 0f, "the left wheels on −X (+X is the car's right)");
            Vector3 steering = Local(body, "SteeringSocket");
            Assert.Greater(steering.z, 0f, "the steering wheel ahead of the body centre");
            Assert.Less(steering.x, 0f, "left-hand drive: the driver on the left, −X");
        }

        // the box of the model's LOD0 vertices, in the root's axes
        private static Bounds Lod0Bounds(GameObject root)
        {
            Bounds? box = null;
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.name.EndsWith("_LOD0") || mf.sharedMesh == null) continue;
                Assert.IsTrue(mf.sharedMesh.isReadable, $"{mf.name} is readable (a kit piece)");
                foreach (var v in mf.sharedMesh.vertices)
                {
                    Vector3 p = root.transform.InverseTransformPoint(mf.transform.TransformPoint(v));
                    if (box is Bounds b) { b.Encapsulate(p); box = b; }
                    else box = new Bounds(p, Vector3.zero);
                }
            }
            Assert.IsTrue(box.HasValue, $"{root.name}: a LOD0 mesh");
            return box.Value;
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheCarBodysSeatSocketsAreOnTheCabinFloorBehindTheWheel()
        {
            // a seat placed on a socket with no turn sits on the floor (0.40 m) facing the nose, the driver's behind the
            // steering wheel (left-hand drive), the rear bench behind the front row
            var body = Model("CarBody/CarBody.fbx");
            foreach (var name in new[] { "SeatSocket", "SeatSocket_FL", "SeatSocket_FR", "SeatSocket_R" })
            {
                Assert.AreEqual(0.40f, Local(body, name).y, 0.005f, $"{name}: on the cabin floor");
                Quaternion local = Quaternion.Inverse(body.transform.rotation) * Node(body, name).rotation;
                Assert.Less(Quaternion.Angle(local, Quaternion.identity), 0.5f, $"{name}: the body's axes, a seat on it faces +Z");
            }
            Vector3 fl = Local(body, "SeatSocket_FL"), fr = Local(body, "SeatSocket_FR"), steering = Local(body, "SteeringSocket");
            Assert.AreEqual(steering.x, fl.x, 0.02f, "the driver's seat behind the steering wheel");
            Assert.AreEqual(-fl.x, fr.x, 1e-3f, "the passenger's seat opposite");
            Assert.AreEqual(fl.z, fr.z, 1e-3f, "one front row");
            Assert.Less(fl.z, steering.z - 0.25f, "the front row behind the wheel");
            Assert.Less(Vector3.Distance((fl + fr) / 2f, Local(body, "SeatSocket")), 1e-3f, "SeatSocket: the front row's centre");
            Vector3 rear = Local(body, "SeatSocket_R");
            Assert.AreEqual(0f, rear.x, 1e-3f, "the rear bench centred");
            Assert.Less(rear.z, fl.z - 0.5f, "the rear bench behind the front row");
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheSeatSetStandsOnItsSocketInsideTheCarBodysCabin()
        {
            // on SeatSocket the set rests on the floor, faces the nose, stays under the roof lining (1.30 m over the front
            // row), between the side walls (0.79 m from the centre) and behind the dash (its rear face 0.42 m ahead of the
            // body centre), reaches back to the rear bench on SeatSocket_R and leaves the 0.30 m CentralConsole room
            // between the front seats
            var set = Model("JisSeats/SeatSet.fbx");
            var body = Model("CarBody/CarBody.fbx");
            Bounds box = Lod0Bounds(set);
            Vector3 socket = Local(body, "SeatSocket"), bench = Local(body, "SeatSocket_R") - socket;
            Assert.AreEqual(0f, box.min.y, 0.005f, "its pivot on the floor it stands on");
            Assert.Less(Highest(set).z, -0.2f, "the headrests behind: the seats face +Z");
            Assert.Less(socket.y + box.max.y, 1.30f, "under the roof lining");
            Assert.Less(Mathf.Max(-box.min.x, box.max.x), 0.79f, "between the side walls");
            Assert.Less(socket.z + box.max.z, 0.42f - 0.15f, "knee room to the dash");
            Assert.That(box.min.z, Is.InRange(bench.z - 0.6f, bench.z - 0.2f), "the rear bench's back behind SeatSocket_R");
            float inner = float.PositiveInfinity;
            foreach (var mf in set.GetComponentsInChildren<MeshFilter>(true).Where(m => m.name.EndsWith("_LOD0")))
                foreach (var v in mf.sharedMesh.vertices)
                {
                    Vector3 p = set.transform.InverseTransformPoint(mf.transform.TransformPoint(v));
                    if (p.z > bench.z / 2f) inner = Mathf.Min(inner, Mathf.Abs(p.x));   // the front row
                }
            Assert.GreaterOrEqual(inner, 0.15f, "a CentralConsole fits between the front seats");
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void ThePowertrainHasItsFrontOnLocalPlusZ()
        {
            // the drive unit on the front axle module is the drivetrain's highest part
            Vector3 top = Highest(Model("MarriageStation/Powertrain.fbx"));
            Assert.Greater(top.z, 0.5f, "the front axle module with the drive unit on +Z, where the body's nose is");
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheFrontSeatFacesLocalPlusZ()
        {
            // the headrest is the seat's highest point, behind the cushion
            Vector3 top = Highest(Model("JisSeats/FrontSeat.fbx"));
            Assert.Less(top.z, -0.2f, "the backrest behind, on −Z: the seat faces +Z, the car's nose");
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheSeatRackTravelsTowardsLocalPlusZ()
        {
            var rack = Model("JisSeats/JisSeatRack.fbx");
            Assert.Greater(Local(rack, "Hitch_Front").z, 0f, "its drawbar ahead, on +Z");
            Assert.Less(Local(rack, "Hitch_Rear").z, 0f, "its rear pin behind, on −Z");
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void TheBodyCarriersSeatTheBodyWithoutATurn()
        {
            // the hanger holds the body by its HangSocket (ItemCarrier.Mount), the standing carriers by their BodySocket
            foreach (var (path, socket) in new[] { ("SkidConveyor/Skid.fbx", "BodySocket"), ("AssemblyCarriers/Skillet.fbx", "BodySocket"),
                                                   ("AssemblyCarriers/OverheadHanger.fbx", ItemCarrier.HangSocket) })
            {
                var carrier = Model(path);
                var seat = Node(carrier, socket);
                Quaternion local = Quaternion.Inverse(carrier.transform.rotation) * seat.rotation;
                Assert.Less(Quaternion.Angle(local, Quaternion.identity), 0.5f,
                            $"{path}: a CarBody on its {socket} keeps the carrier's axes, its nose on the carrier's +Z");
            }
        }
    }
}
