using System;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        private static void WithdrawalRigTests()
        {
            var savedSource = OverrideControllerManager.japanese;
            OverrideControllerManager.japanese = Controller("CCV2_rifle_jap", "Rifle_Sprint_Bayonet");
            foreach (var reason in new[] { "complete", "interrupt", "replacement", "rapid switch",
                "unconfirmed", "missing", "death", "swap" })
            {
                var manager = SetupWithdrawal(false);
                var rig = player.m_Animator;
                var gun = player.gun;
                var grip = gun.tpsAnims;
                grip.IKWhenSprinting = false;
                grip.userController = "CCV2_rifle_ger";
                var original = Controller(grip.userController, "Rifle_Sprint_German");
                RuntimeAnimatorController expected = rig.runtimeAnimatorController = original;
                Begin();
                var copy = rig.runtimeAnimatorController;
                var support = gun.tpsAnims;
                Check(copy != original && support != grip && support.IKWhenSprinting,
                    "Non-Japanese charge owns its stance and grip");

                var victim = new Soldier { faction = "B" };
                if (reason == "missing") rig.hasStab = false;
                if (reason == "unconfirmed") victim.deathAction = () => victim.IsDead = false;
                if (reason == "death") victim.deathAction = player.Kill;
                if (reason == "swap") victim.deathAction = () => Soldier.local = new Soldier();
                Physics.world = new[] { Body(victim, 1.8f) };
                Frame(dt: .1f);
                if (reason is "unconfirmed" or "missing" or "death" or "swap")
                    Check(rig.fades == 0 && manager.plays == 0, "No invalid withdrawal on " + reason);
                else
                {
                    Frame(dt: .01f);
                    Check(rig.fades == 1 && rig.state == Animator.Stab && rig.runtimeAnimatorController == copy &&
                        !copy.destroyed && gun.tpsAnims == support, "No pose reset during the TPS crossfade");
                    switch (reason)
                    {
                        case "complete": Frame(dt: .54f); break;
                        case "interrupt": Frame(action: GameInput.Reload); break;
                        case "replacement":
                            expected = rig.runtimeAnimatorController = new RuntimeAnimatorController();
                            Frame();
                            Check(rig.fades == 1, "Leave the replacement controller's state alone");
                            break;
                        case "rapid switch":
                            player.fps = true; Frame();
                            Check(copy.destroyed && rig.runtimeAnimatorController == original &&
                                gun.tpsAnims == grip && manager.activeOverrides.Count == 2,
                                "Return the TPS pose as soon as the FPS rig takes over");
                            int fades = rig.fades;
                            player.fps = false; Frame();
                            Check(rig.fades == fades && manager.activeOverrides.Count == 1 &&
                                DamageFeedback.count == 1, "Rapid view changes never repeat the stab");
                            break;
                    }
                }
                Check(Plugin.Ready && victim.deathCount == 1 && copy.destroyed && !original.destroyed &&
                    rig.runtimeAnimatorController == expected && !expected.destroyed && gun.tpsAnims == grip &&
                    !grip.IKWhenSprinting, "Release only the private TPS pose on " + reason);
            }
            OverrideControllerManager.japanese = savedSource;

            // Compare with uninterrupted playback so the test also works with nonlinear timing.
            var reference = SetupWithdrawal();
            LandHit(); Frame(dt: .31f);
            float sample = reference.activeOverrides[1].AnimationTime;
            var fps = SetupWithdrawal();
            var other = fps.activeOverrides[0];
            var target = LandHit();
            player.fps = false; Frame(dt: .24f);
            Check(player.m_Animator.fades == 0 && fps.activeOverrides.Count == 1,
                "Late switch skips the body stab");
            player.fps = true; Frame(dt: .07f);
            Check(fps.activeOverrides.Count == 2 && fps.activeOverrides[0] == other &&
                Math.Abs(fps.activeOverrides[1].AnimationTime - sample) < .0001f,
                "FPS resumes at the uninterrupted 0.31 s sample");
            Frame(dt: .23f);
            Check(fps.activeOverrides.Count == 1 && fps.activeOverrides[0] == other &&
                player.m_Animator.fades == 0 && target.deathCount == 1 && DamageFeedback.count == 1 &&
                GameObject.latest.emitter.shots == 1 && Charge.Mode == Phase.Recovering,
                "Late switch preserves the original deadline, kill, sound and winded timer");
        }
    }
}
