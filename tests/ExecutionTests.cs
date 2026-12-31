using System;
using BepInEx.Logging;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        private static void ExecutionTests(Action<int> steps)
        {
            AimTests(steps);
            StandingMotionTests(steps);

            // Each setup creates a fresh loaded sound and resets the recorded events.
            // Count actual submissions across emitters, including across view changes.
            static int Impacts() => ManualLogSource.Entries.FindAll(line =>
                line.StartsWith("Hit audio #") && line.Contains(" submitted ")).Count;

            foreach (int rate in new[] { 24, 30, 60, 144 })
            {
                var rig = new CorpseRig(stance: SoldierPose.Prone);
                var pivot = AttachAimRig(player, true);
                var start = pivot.position;
                var stationary = player.transform.position;
                var other = new Soldier();
                float hit = Time.time, fixedAt = .02f;
                float peak = 0, pull = 0;
                int planted = 0;
                Vector3 atImpact = default;
                for (int i = 1; i <= rate * 1.7f; ++i)
                {
                    float age = (float)i / rate;
                    float saved = Time.time;
                    while (fixedAt <= age + .00001f)
                    {
                        Time.time = hit + fixedAt;
                        Charge.CorpseHost.FixedUpdate();
                        fixedAt += .02f;
                    }
                    Time.time = saved;
                    Frame(dt: 1f/rate, during: () =>
                    {
                        bool sprint = true;
                        var motion = new Vector3(.7f, -.4f, .8f);
                        Charge.Move(other, ref motion, ref sprint);
                        Check(sprint && motion.x == .7f && motion.z == .8f, "Never arrest another soldier");
                        Charge.Move(player, ref motion, ref sprint);
                        if (age < 1.38f)
                            Check(!sprint && motion.x == 0 && motion.z == 0 && motion.y == -.4f &&
                                (player.transform.position - stationary).sqrMagnitude < .00001f,
                                "Stop the charge and retain vertical motion while the blade is planted");
                    });
                    Charge.CorpseHost.LateUpdate();
                    Charge.AimFirstPerson(player.fpsManager);
                    var travel = pivot.position - start;
                    if (age < .699f)
                        Check(travel.sqrMagnitude == 0 && player.fpsManager.plays == 0, "No thrust during turn");
                    if (age > .71f && age < 1.039f)
                    {
                        Check(travel.magnitude >= peak - .001f && Impacts() == 0, "Continuous drive until impact");
                        peak = travel.magnitude;
                    }
                    if (age > 1.041f && age < 1.199f)
                    {
                        if (planted++ == 0) atImpact = travel;
                        Check(travel.magnitude > .279f && travel.magnitude < .481f &&
                            (travel - atImpact).magnitude < .001f && Impacts() == 1,
                            "Visible hold at full reach at " + rate + " FPS");
                    }
                    if (age > 1.20f && travel.z < 0) pull = Math.Max(pull, travel.magnitude);
                }
                Check(planted >= 3 && pull > .105f && (pivot.position - start).sqrMagnitude < .00001f &&
                    Impacts() == 1 && forwardAxis == 1, $"Pull through neutral at {rate} FPS, planted={planted}, " +
                    $"pull={pull}, origin error={(pivot.position - start).magnitude}, impacts={Impacts()}, forward={forwardAxis}");
                rig.Released("render rate " + rate);
            }

            var incomplete = new CorpseRig(missing: "spine");
            steps(50);
            incomplete.Untouched("incomplete chain");
            Check(Impacts() == 1 && player.fpsManager.plays == 1 && forwardAxis == 1,
                "Incomplete pose falls back to a single impact and withdrawal");

            foreach (bool first in new[] { true, false })
            foreach (var pose in new[] { SoldierPose.Idle, SoldierPose.Crouch, SoldierPose.Prone })
            {
                var rig = new CorpseRig(first: first, stance: pose);
                var fps = player.fpsManager;
                var tps = player.m_Animator;
                var initial = fps.activeOverrides[0];
                int impactTick = pose == SoldierPose.Idle ? 30 : 52;
                steps(impactTick - 18); // one tick before approach
                Check(fps.plays == 0 && tps.fades == 0 && forwardAxis == 0 &&
                    rig.head.moves > 0 && Impacts() == 0,
                    "Give the victim the full turn before starting either attacker's clip");
                steps(7); // 220 ms before impact
                if (first)
                    Check(fps.plays == 1 && tps.fades == 0 && fps.activeOverrides.Count == 2,
                        "Start the local arms after the victim begins to turn");
                else
                    Check(fps.plays == 0 && tps.fades == 1 && tps.state == Animator.Stab &&
                        tps.lastOffset >= 0 && tps.lastOffset < .16f,
                        "Third-person playback starts in the approach to the strike");
                steps(9); // 40 ms before impact
                Check(Impacts() == 0 && forwardAxis == 0, "No premature impact while the blade approaches");
                steps(3);  // one physics tick after impact
                rig.Released("visual strike");
                Check(Impacts() == 1 && rig.victim.deathCount == 1 && DamageFeedback.count == 1,
                    "Only the visual strike emits audio, without a second kill or feedback call");
                if (first)
                    Check(Math.Abs(fps.activeOverrides[1].AnimationTime - .40f) < .025f,
                        "The first-person clip is at full extension on impact");
                steps(6); // 140 ms after impact, the blade should still be planted
                if (first)
                    Check(Math.Abs(fps.activeOverrides[1].AnimationTime - .40f) < .045f,
                        "Hold full extension before the pull");
                Check(Impacts() == 1 && forwardAxis == 0, "One impact during the distinct pause");
                steps(13); // 400 ms after impact
                if (first)
                    Check(fps.activeOverrides.Count == 2 && fps.activeOverrides[1].AnimationTime > .55f,
                        "The rifle withdraws after the coordinated strike");
                rig.Released("independent withdrawal");
                steps(10);
                rig.Released("paired " + pose);
                Check(fps.activeOverrides.Count == 1 && fps.activeOverrides[0] == initial &&
                    Impacts() == 1 && canShoot && !canSprint && forwardAxis == 1,
                    "The original layer and movement return without a second impact");
                steps(124 - impactTick - 30); // 2.48 s from contact for every posture
                Check(!canSprint && Charge.Mode == Phase.Recovering, "Execution time counts toward recovery");
                steps(2);
                Check(canSprint && Charge.Mode == Phase.Ready, "Recovery keeps the 2.5 s deadline");
            }

            foreach (bool first in new[] { true, false })
            {
                var rig = new CorpseRig(first: first);
                steps(18); // .36 s
                Pause.paused = true;
                Time.timeScale = 0;
                Frame(dt: 1f, moving: false);
                Charge.CorpseHost.LateUpdate();
                rig.Held();
                Check(Impacts() == 0, "A pause during the thrust does not trigger the impact");
                Pause.paused = false;
                Time.timeScale = 1;
                player.fps = !first;
                steps(1);  // .38 s
                var fps = player.fpsManager;
                var tps = player.m_Animator;
                if (first)
                    Check(fps.activeOverrides.Count == 1 && tps.fades == 1 &&
                        Math.Abs(tps.lastOffset - (.38f - .60f + 20f / 60f)) < .025f,
                        "Switch from first person into the corresponding third-person thrust frame");
                else
                    Check(fps.activeOverrides.Count == 2 && fps.plays == 1,
                        "Switch from third person into the active first-person thrust");
                steps(13); // .64 s
                Check(Impacts() == 1 && (first || Math.Abs(fps.activeOverrides[1].AnimationTime - .4f) < .04f),
                    "The camera change preserves impact time");
                player.fps = first;
                steps(28);
                rig.Released("two view changes");
                Check(Impacts() == 1 && fps.activeOverrides.Count == 1, "Camera changes leave no duplicate effects");
            }

            var late = new CorpseRig(delayed: true);
            steps(5);
            late.manager.ragdollized = true;
            steps(27); // .64 s since hit, .52 s since pose capture
            Check(Impacts() == 0, "Do not advance the attack before the victim is ready");
            steps(6);
            Check(Impacts() == 1, "A delayed native ragdoll shifts both the thrust and impact");
            steps(28);
            late.Released("late impact");

            foreach (var interrupt in new[] { "death", "injury", "reload" })
            {
                var rig = new CorpseRig();
                steps(21);
                rig.Held();
                Check(player.fpsManager.activeOverrides.Count == 2, "Interrupt a live approach");
                if (interrupt == "death") player.Kill();
                if (interrupt == "injury") player.IsInjured = true;
                Frame(moving: false, action: interrupt == "reload" ? GameInput.Reload : null);
                Charge.CorpseHost.LateUpdate();
                rig.Released(interrupt + " during thrust");
                if (interrupt == "reload")
                    Check(Logged("interrupted by Reload"), "Identify the precise input that stopped the thrust");
                Check(player.fpsManager.activeOverrides.Count == 1 && Allowed(GameInput.Reload),
                    "Yield to the game on " + interrupt);
                steps(45);
                Check(Impacts() == 0 && player.fpsManager.plays == 1,
                    "No stale impact or replay after " + interrupt);
            }
        }
    }
}
