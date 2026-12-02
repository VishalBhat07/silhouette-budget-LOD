#if UNITY_EDITOR
using System.Collections;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Workbench.Demo;

namespace Workbench.Tests
{
    public class SalvageMissionTests
    {
        [UnityTest]
        public IEnumerator PausedFlightSelectionReadoutMatchesTheRenderedMeshes()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/Workbench/Scenes/ShuttleFlight.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var flight = Object.FindAnyObjectByType<SalvageFlight>();
            flight.SetPlaying(false);
            flight.SetView(1);
            flight.SetClock(2.45f);
            var controller = flight.FlightLods;
            controller.TriangleBudget = 32000;
            foreach (var policy in new[] { LodPolicy.ScreenSize, LodPolicy.ThreeNearest })
            {
                controller.ActivePolicy = policy;
                yield return null;
                controller.CompareAtCurrentPose();
                var spend = 0;
                for (var i = 0; i < controller.PartCount; i++)
                {
                    var (part, level) = controller.CurrentSelectionAt(i);
                    if (level < 0) continue;
                    Assert.That(part.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(part.MeshAt(level)), part.Id);
                    spend += part.TrianglesAt(level);
                }
                Assert.That(spend, Is.GreaterThan(0));
                Assert.That(spend, Is.EqualTo(controller.CurrentDecision.Spent));
                Assert.That(flight.Clock, Is.EqualTo(2.45f));
                Assert.That(flight.View, Is.EqualTo(1));
            }
        }

        [UnityTest]
        public IEnumerator FlightHardwareHasFourMeasuredLevelsAndFitsEveryPilotCap()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/Workbench/Scenes/ShuttleFlight.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var flight = Object.FindAnyObjectByType<SalvageFlight>();
            flight.SetPlaying(false);
            var controller = flight.FlightLods;
            Assert.That(controller, Is.Not.Null);
            var parts = controller.PrepareEvaluation();
            Assert.That(parts.Count, Is.GreaterThan(10));
            var levels = new int[parts.Count];
            foreach (var part in parts) Assert.That(part.FinestLevel, Is.EqualTo(3), part.Id);

            foreach (var time in new[] { 0f, 2.45f, 3.4f, 4.6f, 6.25f, SalvageFlight.Duration })
            {
                flight.SetClock(time);
                foreach (var camera in new[] { flight.CockpitCamera, flight.ChaseCamera })
                {
                    camera.aspect = 16f / 9;
                    foreach (var cap in new[] { 32000, 64000, 112000 })
                    foreach (LodPolicy policy in System.Enum.GetValues(typeof(LodPolicy)))
                    {
                        var decision = controller.SelectForPose(camera, policy, cap, levels);
                        Assert.That(decision.Feasible, Is.True, $"{camera.name}, {time}, {policy}, {cap}");
                        Assert.That(decision.Spent, Is.LessThanOrEqualTo(cap));
                    }
                }
            }
        }

        [UnityTest]
        public IEnumerator RelayRoverWaitsWhenTheTechnicianBlocksItsPath()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/Workbench/Scenes/ShuttleFlight.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var flight = Object.FindAnyObjectByType<SalvageFlight>();
            flight.SetClock(SalvageFlight.Duration);
            Assert.That(flight.BeginRelayWalk(), Is.True);
            var rover = GameObject.Find("Maintenance rover").transform;
            flight.RelayPlayer.transform.position = rover.position + new Vector3(0, .2f, 2.8f);
            Physics.SyncTransforms();
            var start = rover.position;

            flight.SendMessage("AdvanceRover", .25f);

            Assert.That(rover.position, Is.EqualTo(start), "The rover should yield to the technician.");
            flight.RelayPlayer.transform.position += Vector3.left * 4;
            Physics.SyncTransforms();
            flight.SendMessage("AdvanceRover", .25f);
            Assert.That(Vector3.Distance(rover.position, start), Is.GreaterThan(.5f));
        }

        [UnityTest]
        public IEnumerator FullRecoveryMissionCanBeCompletedAndRestarted()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/Workbench/Scenes/OrbitalSalvage.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var mission = Object.FindAnyObjectByType<SalvageMission>();
            Assert.That(mission.Player, Is.Not.Null);
            var spawn = mission.Player.transform.position;
            mission.Interact();
            Assert.That(mission.Phase, Is.EqualTo(SalvagePhase.RecoverCell));

            WalkTo(0, -6.25f);
            WalkTo(0, 0);
            WalkTo(-2.8f, 8);
            WalkTo(-3.1f, 11);
            Assert.That(mission.Interact(), Is.True);
            Assert.That(mission.Phase, Is.EqualTo(SalvagePhase.PowerLift));
            WalkTo(-2.8f, 12.45f);
            for (int step = 0; step < 20; step++)
                mission.Player.Move(new Vector3(0, -.03f, .18f));
            Assert.That(mission.Player.transform.position.z, Is.LessThan(14.35f), "The unpowered lift must block passage.");
            Assert.That(mission.Interact(), Is.True);
            Assert.That(mission.Phase, Is.EqualTo(SalvagePhase.RetrieveCell));
            Assert.That(mission.Interact(), Is.False, "The lift must finish before the cell is available.");
            var dock = mission.GetComponent<SalvageDock>();
            yield return new WaitUntil(() => dock.LiftOpen, System.TimeSpan.FromSeconds(5),
                () => Assert.Fail("Cargo lift failed to open."));
            Assert.That(mission.Interact(), Is.True);
            Assert.That(mission.Phase, Is.EqualTo(SalvagePhase.RestoreEngine));

            WalkTo(-2.8f, 16);
            WalkTo(2, 16.7f);
            Assert.That(mission.Interact(), Is.True);
            Assert.That(mission.Phase, Is.EqualTo(SalvagePhase.RecoverCore));
            WalkTo(-2, 17);
            WalkTo(-2, 18.65f);
            Assert.That(mission.Interact(), Is.True);
            Assert.That(mission.Phase, Is.EqualTo(SalvagePhase.ReachExit));
            WalkTo(0, 20.65f);
            WalkTo(0, 21.7f);
            Assert.That(mission.Interact(), Is.False, "Extraction requires crossing the hatch.");
            yield return new WaitForSeconds(1.1f);
            WalkTo(0, 23.95f);
            Assert.That(mission.Interact(), Is.True);
            Assert.That(mission.Phase, Is.EqualTo(SalvagePhase.Complete));
            mission.RestartMission();
            Assert.That(mission.Phase, Is.EqualTo(SalvagePhase.RecoverCell));
            Assert.That(Vector3.Distance(mission.Player.transform.position, spawn), Is.LessThan(.3f));

            void WalkTo(float x, float z)
            {
                var target = new Vector2(x, z);
                for (int step = 0; step < 240; step++)
                {
                    var position = mission.Player.transform.position;
                    var remaining = target - new Vector2(position.x, position.z);
                    if (remaining.magnitude < .12f) return;
                    var delta = Vector2.ClampMagnitude(remaining, .09f);
                    mission.Player.Move(new Vector3(delta.x, -.04f, delta.y));
                }
                Assert.Fail($"Walkable mission route blocked before ({x}, {z}) at {mission.Player.transform.position}.");
            }
        }
    }
}
#endif
