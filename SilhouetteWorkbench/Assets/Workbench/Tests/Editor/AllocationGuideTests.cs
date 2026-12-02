using System;
using NUnit.Framework;
using Workbench.Demo;

namespace Workbench.Tests
{
    public sealed class AllocationGuideTests
    {
        [Test]
        public void StartupKeepsTheWorkbenchAndLegacyFlightCaptureSeparate()
        {
            Assert.That(AllocationGuideState.ShouldStart("OrbitalSalvage", Array.Empty<string>(), false), Is.False);
            Assert.That(AllocationGuideState.ShouldStart("OrbitalSalvageMenu", new[] { "--smoke-allocation-guide" }, false), Is.True);
            Assert.That(AllocationGuideState.ShouldStart("ShuttleFlight", Array.Empty<string>(), false), Is.False);
            Assert.That(AllocationGuideState.ShouldStart("OrbitalSalvage", Array.Empty<string>(), true), Is.False);
            Assert.That(AllocationGuideState.ShouldStart("OrbitalSalvage", new[] { "--guide-allocation" }, true), Is.True);
            Assert.That(AllocationGuideState.ShouldStart("ShuttleFlight", new[] { "--record-allocation-guide" }, false), Is.True);
            Assert.That(AllocationGuideState.ShouldStart("OrbitalSalvage", new[] { "--free-orbital-salvage" }, false), Is.False);
            Assert.That(AllocationGuideState.ShouldStart("OrbitalSalvage", new[] { "-stageD-shot", "out" }, false), Is.False);
            Assert.That(AllocationGuideState.ShouldStart("OrbitalSalvage", new[] { "--workbench-locked-timing" }, false), Is.False);
            Assert.That(AllocationGuideState.ShouldStart("InspectionExpanded", new[] { "--guide-allocation" }, true), Is.False);
        }

        [Test]
        public void PolicySwitchPreservesTheCameraPoseAndBudgetAndPausesReplay()
        {
            var state = new AllocationGuideState();
            Assert.That(state.Playing, Is.False);
            Assert.That(state.Step, Is.EqualTo(AllocationGuideStep.Opening));
            state.MoveTo(AllocationGuideStep.Comparison);
            var lockedTime = state.Time;
            var lockedView = state.View;
            var lockedCap = state.Cap;
            state.Scrub(0);
            state.ChangeView(0);
            state.ChangeBudget(64000);
            state.SelectPolicy(2);
            Assert.That(state.Policy, Is.EqualTo(2));
            Assert.That(state.Time, Is.EqualTo(lockedTime));
            Assert.That(state.View, Is.EqualTo(lockedView));
            Assert.That(state.Cap, Is.EqualTo(lockedCap));

            state.MoveTo(AllocationGuideStep.Replay);
            state.ChangeView(0);
            state.ChangeBudget(64000);
            state.Scrub(3.25f);
            state.TogglePlaying();
            state.SelectPolicy(3);
            Assert.That(state.Policy, Is.EqualTo(3));
            Assert.That(state.Time, Is.EqualTo(3.25f));
            Assert.That(state.View, Is.Zero);
            Assert.That(state.Cap, Is.EqualTo(64000));
            Assert.That(state.Playing, Is.False);
        }

        [Test]
        public void RecordedPoliciesUseTheSameCameraPosesAndCap()
        {
            var state = new AllocationGuideState();
            Assert.That(state.ApplyRecording(19.99f), Is.True);
            Assert.That(state.Step, Is.EqualTo(AllocationGuideStep.Opening));
            Assert.That(state.ApplyRecording(20f), Is.True);
            Assert.That(state.Step, Is.EqualTo(AllocationGuideStep.Comparison));
            Assert.That(state.ApplyRecording(51f), Is.True);
            var time = state.Time;
            var view = state.View;
            var cap = state.Cap;
            Assert.That(state.Policy, Is.Zero);
            Assert.That(state.ApplyRecording(55f), Is.True);
            Assert.That(state.Policy, Is.EqualTo(1));
            Assert.That(state.Time, Is.EqualTo(time));
            Assert.That(state.ApplyRecording(59f), Is.True);
            Assert.That(state.Policy, Is.EqualTo(2));
            Assert.That(state.Time, Is.EqualTo(time));
            Assert.That(state.View, Is.EqualTo(view));
            Assert.That(state.Cap, Is.EqualTo(cap));
            Assert.That(state.ApplyRecording(63f), Is.True);
            Assert.That(state.Policy, Is.EqualTo(3));
            Assert.That(state.Time, Is.EqualTo(time));
            Assert.That(state.View, Is.EqualTo(view));
            Assert.That(state.Cap, Is.EqualTo(cap));
            Assert.That(state.ApplyRecording(70f), Is.True);
            Assert.That(state.Step, Is.EqualTo(AllocationGuideStep.Tie));
            Assert.That(state.ApplyRecording(90f), Is.False);
        }
    }
}
