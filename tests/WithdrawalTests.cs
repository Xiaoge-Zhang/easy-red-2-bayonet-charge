using System;
using System.Collections.Generic;
using UnityEngine;

// Simulate layer ownership, time and Animator requests, not the rendered poses.
public partial class BakedAnimationData
{
    private static int next;
    public IntPtr Pointer = new(++next);
    public float length = .8f;
    public List<object> events = new();
}
public enum AnimationBlendMode { Override, Additive }
public class AnimationOverrideLayer
{
    public BakedAnimationData animData;
    public float startTime, duration;
    public Vector3 pos_weight, rot_weight;
    public float AnimationTime => Time.time - startTime;
    public bool IsActive => AnimationTime < duration;
}
public partial class FPSGunManager
{
    public List<AnimationOverrideLayer> activeOverrides = new();
    public int plays;
    public bool fail;
    public float PlayOverrideAnimation(BakedAnimationData clip, AnimationBlendMode mode, float length,
        Vector3 pos, Vector3 rot, float fadeIn, float fadeOut)
    {
        if (fail) throw new InvalidOperationException("Failed FPS playback");
        if (mode != AnimationBlendMode.Additive || length != .8f || clip.events.Count != 0 ||
            pos.sqrMagnitude != 3f || rot.sqrMagnitude != 3f || fadeIn != 0 || fadeOut != .2f)
            throw new InvalidOperationException("Unexpected FPS bayonet layer");
        ++plays;
        activeOverrides.Add(new() { animData = clip, startTime = Time.time, duration = length,
            pos_weight = pos, rot_weight = rot });
        return length;
    }
}
public partial class Soldier
{
    public FPSGunManager fpsManager;
    public FPSGunManager GetFPSGunManager() => fpsManager;
}
namespace UnityEngine
{
    public struct AnimatorStateInfo { public int fullPathHash; public float normalizedTime; }
    public partial class Animator
    {
        public const int Stab = 161655449, Strafe = 1614969776;
        public bool isActiveAndEnabled = true, hasStab = true;
        public int state = Strafe, next, fades;
        public float lastOffset;
        public static int StringToHash(string name) => name switch
        {
            "FullBody.Bayonet.BayonetStanding" => Stab,
            "FullBody.Standing Strafe" => Strafe, _ => -1
        };
        public bool HasState(int layer, int hash) =>
            layer == 0 && (hash == Strafe || (hash == Stab && hasStab));
        public bool IsInTransition(int layer) => next != 0;
        public AnimatorStateInfo GetNextAnimatorStateInfo(int layer) => new() { fullPathHash = next };
        public AnimatorStateInfo GetCurrentAnimatorStateInfo(int layer) => new()
        { fullPathHash = state, normalizedTime = lastOffset / .883333f };
        public void CrossFadeInFixedTime(int hash, float fade, int layer, float offset)
        {
            if (!HasState(layer, hash) || fade <= 0 || (hash == Stab && (offset < 0f || offset >= .6f)))
                throw new InvalidOperationException("Unexpected TPS entry");
            ++fades;
            state = hash;
            next = 0;
            lastOffset = offset;
        }
    }
}

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        private static FPSGunManager SetupWithdrawal(bool first = true)
        {
            Init();
            player.fps = first;
            player.m_Animator = new Animator
            {
                runtimeAnimatorController = Controller("CCV2_rifle_jap", "Rifle_Sprint_Bayonet")
            };
            FPSAnimationCollection.fps_anims.Clear();
            FPSAnimationCollection.fps_anims["anims_rifle"] = new FPSAnimationCollection
            {
                stab = new BakedAnimationData { clipName = "melee_bayonet_standing" }
            };
            var manager = player.fpsManager = new FPSGunManager { unit = player };
            manager.activeOverrides.Add(new AnimationOverrideLayer { startTime = -5f, duration = 9f });
            return manager;
        }

        private static Soldier LandHit(Action callback = null)
        {
            Begin();
            var victim = new Soldier { faction = "B", deathAction = callback };
            Physics.world = new[] { Body(victim, 1.8f) };
            Frame(dt:.1f);
            return victim;
        }

        private static void WithdrawalTests()
        {
            var manager = SetupWithdrawal();
            var other = manager.activeOverrides[0];
            var victim = LandHit(() => Check(manager.plays == 0 && Charge.Mode == Phase.Recovering,
                "No animation before the native kill returns"));
            Check(manager.plays == 1 && manager.activeOverrides.Count == 2 &&
                player.m_Animator.fades == 0 && GameObject.latest.emitter.shots == 1,
                "Only the active view plays on the confirmed hit, with one impact");
            var layer = manager.activeOverrides[1];
            Check(Math.Abs(layer.AnimationTime - .4f) < .0001f &&
                layer.pos_weight.sqrMagnitude == 0 && layer.rot_weight.sqrMagnitude == 0,
                "Contact starts from the current pose without an instant additive offset");
            player.isBleeding = true;
            Frame(dt:.26f);
            Check(Math.Abs(layer.AnimationTime - .6f) < .0001f && Logged("FPS layer active") &&
                canShoot && canMelee && canAim && !canSprint && player.isBleeding, "Halfway despite bleeding");
            Pause.paused = true; Frame(dt:2f);
            Check(Math.Abs(layer.AnimationTime - .6f) < .0001f && layer.IsActive, "Pause holds withdrawal");
            Pause.paused = false; Frame(dt:.27f);
            Check(manager.activeOverrides.Count == 1 && manager.activeOverrides[0] == other &&
                other.startTime == -5f && manager.plays == 1 && victim.deathCount == 1 &&
                DamageFeedback.count == 1 && Charge.Mode == Phase.Recovering, "Clean FPS finish, recovery continues");
            Frame(dt:1.96f); Check(!canSprint, "Recovery includes withdrawal");
            Frame(dt:.01f); Check(canSprint && Charge.Mode == Phase.Ready, "No extra sprint lock");

            foreach (var action in new[] { GameInput.Reload, GameInput.Fire, GameInput.Melee,
                GameInput.Aim, GameInput.UseBandages, GameInput.MoveBack, GameInput.SwitchWeapon })
            {
                manager = SetupWithdrawal();
                LandHit();
                Frame(action:action);
                Check(manager.activeOverrides.Count == 1 && Allowed(action) && canShoot && canMelee &&
                    Charge.Mode == Phase.Recovering && !canSprint, "Yield current press to " + action);
            }
            foreach (string reason in new[] { "gun", "destroyed", "swap", "death", "injury",
                "off", "reset", "manager", "removed", "multiplayer", "menu" })
            {
                manager = SetupWithdrawal();
                other = manager.activeOverrides[0];
                LandHit();
                switch (reason)
                {
                    case "gun": player.gun = new GenericGun(); break;
                    case "destroyed": UnityEngine.Object.Destroy(player.gun); break;
                    case "swap": Soldier.local = new Soldier(); break;
                    case "death": player.Kill(); break;
                    case "injury": player.IsInjured = true; break;
                    case "off": Charge.ControllerOff(pc); break;
                    case "reset": Charge.Reset(); break;
                    case "manager": player.fpsManager = new FPSGunManager { unit = player }; break;
                    case "removed": manager.activeOverrides.RemoveAt(1); break;
                    case "multiplayer": MatchData.data.isMultiplayer = true; break;
                    case "menu": InventoryPanel.isOpen = true; break;
                }
                Frame();
                Check(Plugin.Ready && manager.activeOverrides.Count == 1 && manager.activeOverrides[0] == other &&
                    manager.plays == 1 && DamageFeedback.count == 1, "Lose only charge layer on " + reason);
            }
            foreach (string reason in new[] { "missing", "events", "wrong", "throw", "another soldier",
                "unconfirmed", "attacker died", "transferred" })
            {
                manager = SetupWithdrawal();
                var clip = FPSAnimationCollection.fps_anims["anims_rifle"].stab;
                if (reason == "missing") FPSAnimationCollection.fps_anims.Clear();
                if (reason == "wrong") clip.length = .55f;
                if (reason == "events") clip.events.Add(new object());
                if (reason == "throw") manager.fail = true;
                if (reason == "another soldier") manager.unit = new Soldier();
                Begin();
                var target = new Soldier { faction = "B" };
                if (reason == "unconfirmed") target.deathAction = () => target.IsDead = false;
                if (reason == "attacker died") target.deathAction = player.Kill;
                if (reason == "transferred") target.deathAction = () => Soldier.local = new Soldier();
                Physics.world = new[] { Body(target, 1.8f) };
                Frame(dt:.1f);
                Check(Plugin.Ready && manager.plays == 0 && Charge.Mode == Phase.Recovering &&
                    target.deathCount == 1, "Do not retry kill or play invalid finish on " + reason);
            }
            foreach (var reason in new[] { "exit", "timeout", "interrupt", "death", "transition", "replacement", "missing" })
            {
                manager = SetupWithdrawal(false);
                var rig = player.m_Animator;
                if (reason == "missing") rig.hasStab = false;
                LandHit();
                if (reason == "missing")
                {
                    Check(rig.fades == 0 && Charge.Mode == Phase.Recovering && Plugin.Ready, "Missing TPS state");
                    continue;
                }
                Check(manager.plays == 0 && rig.fades == 1 && rig.state == Animator.Stab &&
                    Math.Abs(rig.lastOffset - 20f/60f) < .0001f, "Enter the standing clip once at frame 20");
                Frame(dt:.08f);
                Check(Logged("TPS state active") && rig.fades == 1, "Confirm TPS state without restarting");
                switch (reason)
                {
                    case "exit": rig.state = Animator.Strafe; Frame(dt:.45f); break;
                    case "timeout": Frame(dt:.45f); break;
                    case "interrupt": Frame(action:GameInput.Aim); break;
                    case "death": player.Kill(); Frame(); break;
                    case "transition": rig.next = 123; Frame(action:GameInput.Reload); break;
                    case "replacement": rig.runtimeAnimatorController = new(); Frame(action:GameInput.Aim); break;
                }
                Check(reason is "timeout" or "interrupt" ? rig.fades == 2 && rig.state == Animator.Strafe :
                    rig.fades == 1, "Respect TPS state ownership on " + reason);
            }
            manager = SetupWithdrawal();
            LandHit(); player.fps = false; Frame(dt:.08f);
            Check(manager.activeOverrides.Count == 1 && player.m_Animator.fades == 1 &&
                Math.Abs(player.m_Animator.lastOffset - 20f/60f - .08f) < .0001f, "Switch to TPS at same phase");
            player.fps = true; Frame(dt:.18f);
            Check(manager.activeOverrides.Count == 2 && Math.Abs(manager.activeOverrides[1].AnimationTime - .6f)
                < .0001f && DamageFeedback.count == 1 && GameObject.latest.emitter.shots == 1, "Switch back without a hit");
            player.fps = false; Frame(dt:.1f);
            Check(player.m_Animator.fades == 1 && manager.activeOverrides.Count == 1, "No TPS restart after exit");
            manager = SetupWithdrawal(); Begin(); Frame(action:GameInput.Reload);
            Check(manager.plays == 0 && player.m_Animator.fades == 0 && Charge.Mode == Phase.Recovering,
                "Cancelled charge has no finisher");
            WithdrawalTimingTests();
            WithdrawalRigTests();
            FPSAnimationCollection.fps_anims.Clear();
        }

        private static void WithdrawalTimingTests()
        {
            var manager = SetupWithdrawal();
            LandHit();
            var layer = manager.activeOverrides[1];
            Frame(dt:.025f);
            Check(Math.Abs(layer.pos_weight.z - .5f) < .0001f && layer.rot_weight.z > 0 &&
                layer.rot_weight.z < layer.pos_weight.z, "The hands move in before the full rifle roll");
            Frame(dt:.075f);
            float brace = layer.AnimationTime;
            Check(Math.Abs(brace - 13f/30f) < .0001f && layer.pos_weight.sqrMagnitude == 3f &&
                layer.rot_weight.sqrMagnitude == 3f, "Brace on the steady extension through 100 ms");
            Frame(dt:.16f);
            Check(Math.Abs(layer.AnimationTime - .6f) < .0001f && layer.AnimationTime - brace > .16f,
                "Pull through the native withdrawal by 260 ms");
            Frame(dt:.185f);
            Check(Math.Abs(layer.pos_weight.z - .5f) < .0001f &&
                Math.Abs(layer.rot_weight.z - .5f) < .0001f, "Smooth return to the live weapon pose");

            foreach (int fps in new[] { 24, 30, 60, 144 })
            {
                manager = SetupWithdrawal();
                var other = manager.activeOverrides[0];
                other.pos_weight = new Vector3(.1f, .3f, .7f);
                other.rot_weight = new Vector3(.8f, .6f, .2f);
                var target = LandHit();
                layer = manager.activeOverrides[1];
                float previous = layer.AnimationTime;
                for (int tick = 1; tick < fps * .52f; ++tick)
                {
                    Frame(dt:1f/fps);
                    float current = layer.AnimationTime;
                    Check(current > previous && current < .8f && manager.activeOverrides.Contains(layer) &&
                        layer.pos_weight.z >= 0 && layer.pos_weight.z <= 1 &&
                        layer.rot_weight.z >= 0 && layer.rot_weight.z <= 1,
                        "One forward pass through the contact frames at " + fps + " FPS");
                    previous = current;
                }
                Frame(dt:1f/fps);
                Check(manager.plays == 1 && manager.activeOverrides.Count == 1 &&
                    manager.activeOverrides[0] == other && other.pos_weight.z == .7f && other.rot_weight.z == .2f &&
                    target.deathCount == 1 && DamageFeedback.count == 1 && !canSprint && canShoot,
                    "End on time without touching unrelated layers at " + fps + " FPS");
            }

            var rest = BepInEx.Config.timings["WindedSeconds"];
            float saved = rest.Value;
            rest.Value = .5f;
            manager = SetupWithdrawal();
            LandHit();
            layer = manager.activeOverrides[1];
            Frame(dt:.495f);
            Check(layer.pos_weight.sqrMagnitude == 0 && layer.rot_weight.sqrMagnitude == 0 && !canSprint,
                "Blend out before the shortest winded deadline");
            Frame(dt:.005f);
            Check(manager.activeOverrides.Count == 1 && canSprint && Charge.Mode == Phase.Ready,
                "No extra recovery even at 0.5 seconds");
            rest.Value = saved;
        }
    }
}
