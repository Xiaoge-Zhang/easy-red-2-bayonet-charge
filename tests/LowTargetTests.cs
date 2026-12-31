using System;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        private static void LowTargetTests()
        {
            Collider AtHeight(Soldier unit, float z, float height)
            {
                var body = Body(unit, z);
                body.transform.position = player.transform.position + new Vector3(0, height, z);
                return body;
            }

            // Both targets enter the same sweep. Supply the farther collider first.
            foreach (bool first in new[] { true, false })
            foreach (var pose in new[] { SoldierPose.Crouch, SoldierPose.Prone })
            foreach (bool lowFirst in new[] { true, false })
            {
                var manager = SetupWithdrawal(first);
                Begin();
                var low = new Soldier { faction = "B", Pose = pose };
                var standing = new Soldier { faction = "B" };
                float height = pose == SoldierPose.Prone ? .22f : .72f;
                var lower = AtHeight(low, lowFirst ? 1.8f : 2.1f, height);
                var upper = Body(standing, lowFirst ? 2.1f : 1.8f);
                Physics.world = lowFirst ? new[] { upper, lower } : new[] { lower, upper };
                Frame(dt:.1f);
                var victim = lowFirst ? low : standing;
                var other = lowFirst ? standing : low;
                var body = lowFirst ? lower : upper;
                Check(victim.deathCount == 1 && victim.IsDead && !other.IsDead && Charge.Mode == Phase.Recovering,
                    "First contact wins across heights for " + pose);
                Check(DamageFeedback.count == 1 &&
                    Math.Abs((DamageFeedback.lastPoint - body.transform.position).magnitude - body.radius) < .001f &&
                    DamageFeedback.lastPoint.z < body.transform.position.z, "Feedback on the contacted body surface");
                Check(manager.plays == (first ? 1 : 0) && player.m_Animator.fades == (first ? 0 : 1) &&
                    GameObject.latest.emitter.shots == 1, "One finisher and one impact in the active view");
                Frame(dt:.54f);
                Check(!canSprint && canShoot && manager.activeOverrides.Count == 1 &&
                    victim.deathCount == 1 && other.deathCount == 0 && DamageFeedback.count == 1,
                    "No follow-through kill during recovery");
            }

            foreach (string reason in new[] { "standing foot", "dead", "injured", "friendly", "invincible", "cover" })
            {
                var manager = SetupWithdrawal();
                Begin();
                var unit = new Soldier
                {
                    faction = reason == "friendly" ? "A" : "B",
                    Pose = reason == "standing foot" ? SoldierPose.Idle : SoldierPose.Prone,
                    IsDead = reason == "dead", IsAlive = reason != "dead",
                    IsInjured = reason == "injured", IsInvincible = reason == "invincible"
                };
                var body = AtHeight(unit, 1.8f, .22f);
                // Below the original tip, across the descending chest-to-contact line.
                var cover = new Collider { radius = .19f,
                    transform = { position = player.transform.position + new Vector3(0, .64f, 1.18f) } };
                Physics.world = reason == "cover" ? new[] { body, cover } : new[] { body };
                Frame(dt:.1f);
                Check(Charge.Mode == Phase.Charging && unit.deathCount == 0 && DamageFeedback.count == 0 &&
                    manager.plays == 0 && !GameObject.latest, "No low strike on " + reason);
            }
            Charge.Reset();
            FPSAnimationCollection.fps_anims.Clear();
        }
    }
}
