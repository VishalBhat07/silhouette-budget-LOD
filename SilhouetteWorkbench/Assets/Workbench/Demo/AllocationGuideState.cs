using System;
using UnityEngine;

namespace Workbench.Demo
{
    public enum AllocationGuideStep { Opening, Comparison, Replay, Tie }

    public sealed class AllocationGuideState
    {
        internal const string DockScene = "OrbitalSalvage";
        internal const string FlightScene = "ShuttleFlight";
        internal const string GuideFlag = "--guide-allocation";
        internal const string RecordingFlag = "--record-allocation-guide";
        internal const string SmokeFlag = "--smoke-allocation-guide";

        internal const float OpeningTime = 2.45f;
        internal const int OpeningCap = 32000;
        internal const int OpeningView = 1;
        internal const float TieTime = OpeningTime;
        internal const int TieCap = 112000;
        internal const int TieView = 0;
        internal const int MinimumCap = 8000;
        internal const int MaximumCap = 128000;
        internal const float RecordingDockAt = 88f;
        internal const float RecordingDuration = 90f;
        internal const int LearnedBlendIndex = 3;
        internal const int PolicyCount = 4;

        public AllocationGuideStep Step { get; private set; }
        public float Time { get; private set; } = OpeningTime;
        public int Cap { get; private set; } = OpeningCap;
        public int View { get; private set; } = OpeningView;
        public int Policy { get; private set; }
        public bool Playing { get; private set; }
        internal bool CanScrub => Step == AllocationGuideStep.Replay;

        public static bool ShouldStart(string scene, string[] args, bool editor)
        {
            if (Array.IndexOf(args, "--free-orbital-salvage") >= 0 ||
                Array.IndexOf(args, "--workbench-timing") >= 0 ||
                Array.IndexOf(args, LockedStandaloneTiming.Flag) >= 0 ||
                Array.IndexOf(args, "-stageD-shot") >= 0)
                return false;

            bool requested = Array.IndexOf(args, GuideFlag) >= 0 ||
                Array.IndexOf(args, RecordingFlag) >= 0 ||
                Array.IndexOf(args, SmokeFlag) >= 0;
            return requested && (scene == DockScene || scene == FlightScene || scene == SalvageMenu.SceneName);
        }

        public void MoveTo(AllocationGuideStep step)
        {
            Step = step;
            Time = step == AllocationGuideStep.Tie ? TieTime : OpeningTime;
            Cap = step == AllocationGuideStep.Tie ? TieCap : OpeningCap;
            View = step == AllocationGuideStep.Tie ? TieView : OpeningView;
            Playing = false;
        }

        public void SelectPolicy(int index)
        {
            Policy = Mathf.Clamp(index, 0, PolicyCount - 1);
            Playing = false;
        }

        public void Scrub(float time)
        {
            if (!CanScrub) return;
            Time = Mathf.Clamp(time, 0, SalvageFlight.Duration);
            Playing = false;
        }

        public void ChangeView(int view)
        {
            if (!CanScrub) return;
            View = Mathf.Clamp(view, 0, 1);
            Playing = false;
        }

        public void ChangeBudget(int cap)
        {
            if (!CanScrub) return;
            Cap = Mathf.Clamp(cap, MinimumCap, MaximumCap);
            Playing = false;
        }

        public void TogglePlaying()
        {
            if (!CanScrub) return;
            if (!Playing && Time >= SalvageFlight.Duration) Time = 0;
            Playing = !Playing;
        }

        internal void Advance(float seconds)
        {
            if (!Playing) return;
            Time = Mathf.Min(Time + seconds, SalvageFlight.Duration);
            Playing = Time < SalvageFlight.Duration;
        }

        // Each replay pass starts at 1.7 s and ends at 3.4 s, using the same speed and chase camera.
        public bool ApplyRecording(float elapsed)
        {
            if (elapsed >= RecordingDuration) return false;

            if (elapsed < 20)
            {
                MoveTo(AllocationGuideStep.Opening);
                SelectPolicy(0);
            }
            else if (elapsed < 50)
            {
                MoveTo(AllocationGuideStep.Comparison);
                SelectPolicy((int)((elapsed - 20) / 7.5f));
            }
            else if (elapsed < 70)
            {
                MoveTo(AllocationGuideStep.Replay);
                if (elapsed < 66)
                {
                    var passage = (int)((elapsed - 50) / 4);
                    var progress = (elapsed - 50 - passage * 4) / 4;
                    SelectPolicy(passage);
                    Scrub(Mathf.Lerp(1.7f, 3.4f, progress));
                }
                else
                {
                    SelectPolicy(LearnedBlendIndex);
                    ChangeView(0);
                }
            }
            else
            {
                MoveTo(AllocationGuideStep.Tie);
                SelectPolicy((int)((elapsed - 70) / 4.5f));
            }
            return true;
        }
    }
}
