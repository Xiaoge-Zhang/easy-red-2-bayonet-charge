using System;
using BepInEx.Logging;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        private static void TurnTimingTests(Action<int> steps)
        {
            foreach (bool first in new[] { true, false })
            foreach (float heading in new[] { 180f, 145f, 90f, -90f, 0f })
            {
                var rig = new CorpseRig(first: first, heading: heading);
                var fps = player.fpsManager;
                var tps = player.m_Animator;
                string scenario = $"{(first ? "FPS" : "TPS")} heading {heading}";
                float turn = .12f + .28f * (180f - Math.Abs(heading)) / 180f;
                float approach = -1f, strike = -1f, released = -1f;
                float contact = Time.time;
                for (int tick = 0; tick < 75; ++tick)
                {
                    // The fixture runs player input before the next physics
                    // tick. Inspect the pose that was visible to that input.
                    var chest = rig.ChestForward;
                    steps(1);
                    float age = Time.time - contact;
                    if (approach < 0 && (fps.plays > 0 || tps.fades > 0))
                    {
                        approach = age;
                        var facing = new Vector3(chest.x, 0, chest.z).normalized;
                        Check(facing.z < -.999f && chest.y > .15f,
                            $"Chest already facing the attacker at first clip for {scenario}");
                        Check(first ? fps.plays == 1 && tps.fades == 0 :
                            fps.plays == 0 && tps.fades == 1 && tps.state == Animator.Stab,
                            $"Only the active view starts the thrust for {scenario}");
                    }
                    if (strike < 0 && Logged("Finisher strike Idle")) strike = age;
                    if (released < 0 && !rig.hips.isKinematic) released = age;
                }
                Check(approach >= turn - .0001f && approach <= turn + .05f,
                    $"Start thrust promptly for {scenario}, turn={turn:F3}s, clip={approach:F3}s");
                Check(strike > approach && Math.Abs(strike - turn - .34f) < .025f,
                    $"Keep recorded approach speed for {scenario}, strike={strike:F3}s");
                Check(released == strike,
                    $"Release on the impact frame for {scenario}, release={released:F3}s");
                Check(ManualLogSource.Entries.FindAll(s => s.StartsWith("Finisher strike Idle")).Count == 1 &&
                    ManualLogSource.Entries.FindAll(s => s.StartsWith("Hit audio #") && s.Contains(" submitted ")).Count == 1,
                    $"One visual strike and one impact sound for {scenario}");
                rig.Released(scenario);
            }
        }
    }
}
