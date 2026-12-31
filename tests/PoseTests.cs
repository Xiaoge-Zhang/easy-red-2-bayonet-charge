using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityEngine
{
    public partial class Object
    {
        public static void Destroy(Object obj) { obj.destroyed = true; }
    }
    public partial class Animator : Component { public RuntimeAnimatorController runtimeAnimatorController; }
    public class RuntimeAnimatorController : Object { public string name; }
    public class AnimationClip : Object { public string name; }
    public class AnimatorOverrideController : RuntimeAnimatorController
    {
        public RuntimeAnimatorController runtimeAnimatorController = new() { name = "CCV2_base" };
        private Dictionary<string, AnimationClip> slots = new();
        public AnimationClip this[string key]
        {
            get => slots.TryGetValue(key, out var clip) ? clip : null;
            set => slots[key] = value;
        }
        public AnimatorOverrideController Copy() => new()
        {
            name = name + "(Clone)", runtimeAnimatorController = runtimeAnimatorController,
            slots = new Dictionary<string, AnimationClip>(slots)
        };
    }
}

public partial class BakedAnimationData { public string clipName; }
public partial class FPSGunManager : Component
{
    public Soldier unit;
    public void CalculateKeyframes(BakedAnimationData data, float contribution, float duration) { }
}
public class FPSAnimationCollection : UnityEngine.Object
{
    public static Dictionary<string, FPSAnimationCollection> fps_anims = new();
    public BakedAnimationData sprint, stab;
    public BakedAnimationData GetBakedAnimation(string key) =>
        key == "sprint_standing" ? sprint : key == "melee_bayonet_standing" ? stab : null;
}
public static class OverrideControllerManager
{
    public static AnimatorOverrideController japanese;
    public static bool shared;
    public static RuntimeAnimatorController GetHumanoidAnimatorController(string name) =>
        name == "CCV2_rifle_jap" ? japanese : null;
    public static AnimatorOverrideController DuplicateOverrideController(AnimatorOverrideController controller) =>
        shared ? controller : controller.Copy();
}
public partial class Soldier { public Animator m_Animator; }

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        private static AnimatorOverrideController Controller(string name, string sprint) =>
            new() { name = name, ["Forward_Sprint"] = new AnimationClip { name = sprint },
                ["Reload"] = new AnimationClip { name = "Weapon-specific reload" } };

        private static BakedAnimationData Sample(Soldier soldier, BakedAnimationData clip)
        {
            Charge.FirstPersonPose(new FPSGunManager { unit = soldier }, ref clip);
            return clip;
        }

        private static void PoseTests()
        {
            var normal = new BakedAnimationData { clipName = "sprint_standing" };
            var bayonet = new BakedAnimationData { clipName = "sprint_standing" };
            var reload = new BakedAnimationData { clipName = "reload" };
            var japanese = Controller("CCV2_rifle_jap", "Rifle_Sprint_Bayonet");
            OverrideControllerManager.japanese = japanese;
            FPSAnimationCollection.fps_anims["anims_rifle_bayonet"] = new FPSAnimationCollection { sprint = bayonet };
            Init(); player.gun.name = "FN_SXS";
            Check(Sample(player, normal) == normal, "Ordinary sprint retained");
            Begin();
            Check(Sample(player, normal) == bayonet && Sample(player, bayonet) == bayonet, "FPS bayonet sprint");
            Check(Sample(player, reload) == reload && Sample(player, null) == null, "FPS reload unaffected");
            Check(Sample(new Soldier { fps = true }, normal) == normal, "Unrelated manager unaffected");
            Pause.paused = true; Frame();
            Check(Sample(player, normal) == normal, "No FPS substitutions during pause");
            Pause.paused = false; Frame();
            Check(Sample(player, normal) == bayonet, "FPS resumes on unpause");
            player.fps = false; Frame();
            Check(Sample(player, normal) == normal, "FPS manager inactive in TPS");
            Frame(action: GameInput.Reload); player.fps = true;
            Check(Sample(player, normal) == normal, "FPS returns to ordinary pose on cancel");

            // Cover each standing sprint and supporting-hand combination in
            // the 2.1.2 item and DLC bundles. Japan's native pose is below.
            foreach (var (controllerName, sprint, usesGrip) in new[]
            {
                ("CCV2_shotgun", "Rifle_Sprint", true),
                ("CCV2_rifle", "Rifle_Sprint", true),
                ("CCV2_Bren", "Rifle_Sprint", true),
                ("CCV2_MG", "LMG_Sprint", true),
                ("CCV2_garand", "Rifle_Sprint", true),
                ("CCV2_rifle_ger", "Rifle_Sprint_German", false),
                ("CCV2_mp40", "Rifle_Sprint_German", false),
                ("CCV2_stenmk2", "SMG_Sprint", true),
                ("CCV2_thompson", "SMG_Sprint", true),
                ("CCV2_thompson", "SMG_Sprint", false)
            })
            {
                Init();
                player.faction = "Other";
                player.gun.tpsAnims.userController = controllerName;
                var saved = player.gun.tpsAnims;
                saved.IKWhenSprinting = usesGrip;
                var otherGun = new GenericGun { tpsAnims = saved };
                var hand = player.gun.leftHandHoldPosition;
                var original = Controller(controllerName, sprint);
                var animator = player.m_Animator = new Animator { runtimeAnimatorController = original };
                var ai = new Animator { runtimeAnimatorController = original };
                Begin();
                Check(Sample(player, normal) == bayonet && player.gun.tpsAnims == saved,
                    "First-person pose with unchanged third-person settings for " + controllerName);
                player.fps = false; Frame();
                var copy = animator.runtimeAnimatorController as AnimatorOverrideController;
                Check(copy && copy != original && copy != japanese && copy.name == original.name &&
                    copy["Forward_Sprint"] == japanese["Forward_Sprint"], controllerName + " uses the sprint override");
                Check(copy["Reload"] == original["Reload"] && ai.runtimeAnimatorController == original &&
                    original["Forward_Sprint"] != copy["Forward_Sprint"], "Shared controller and other slots untouched");
                Check(player.gun.tpsAnims.IKWhenSprinting && player.gun.tpsAnims.userController == controllerName &&
                    player.gun.leftHandHoldPosition == hand && (player.gun.tpsAnims == saved) == usesGrip,
                    "Use weapon-specific support hand during charge");
                Check(otherGun.tpsAnims == saved && saved.IKWhenSprinting == usesGrip, "Shared grip unchanged");
                Frame();
                Check(animator.runtimeAnimatorController == copy, "Reuse one controller during charge");
                player.fps = true; Frame();
                Check(copy.destroyed && animator.runtimeAnimatorController == original && player.gun.tpsAnims == saved,
                    "Restore on switch to first person");
                player.fps = false; Frame();
                var second = animator.runtimeAnimatorController;
                Check(second && second != original && second != copy, "Reapply on switch to third person");
                Contact();
                Check(animator.runtimeAnimatorController == second && animator.state == Animator.Stab &&
                    player.gun.tpsAnims.IKWhenSprinting && ai.runtimeAnimatorController == original,
                    "Keep the bayonet sprint as the source of the body crossfade for " + controllerName);
                Frame(dt:.51f);
                Check(second.destroyed && animator.runtimeAnimatorController == original && !original.destroyed &&
                    player.gun.tpsAnims == saved,
                    "Restore after withdrawal");
            }

            Init(); player.fps = false;
            player.m_Animator = new Animator { runtimeAnimatorController = japanese };
            Begin();
            Check(player.m_Animator.runtimeAnimatorController == japanese, "Existing Japanese sprint retained");
            Frame(action: GameInput.Fire);
            Check(!japanese.destroyed, "Native Japanese controller survives cleanup");

            foreach (var reason in new[] { "pause", "death", "swap", "input", "controller off", "timeout", "replaced", "gun" })
            {
                Init(); player.fps = false;
                var gun = player.gun;
                var expectedGrip = gun.tpsAnims;
                expectedGrip.IKWhenSprinting = false;
                var original = Controller("CCV2_rifle_ger", "Rifle_Sprint_German");
                var animator = player.m_Animator = new Animator { runtimeAnimatorController = original };
                Begin();
                var copy = animator.runtimeAnimatorController;
                RuntimeAnimatorController expected = original;
                switch (reason)
                {
                    case "pause": Pause.paused = true; Frame(); break;
                    case "death": player.Kill(); Frame(); break;
                    case "swap": Soldier.local = new Soldier(); Frame(); break;
                    case "gun": player.gun = new GenericGun(); Frame(); break;
                    case "input": Frame(action: GameInput.UseBandages); break;
                    case "controller off": Charge.ControllerOff(pc); break;
                    case "timeout": Frame(dt: 10f); break;
                    case "replaced":
                        expectedGrip = gun.tpsAnims = new HandheldItem.HandHeldAnims();
                        expected = animator.runtimeAnimatorController = new RuntimeAnimatorController();
                        Frame(); break;
                }
                Check(copy.destroyed && animator.runtimeAnimatorController == expected && !expected.destroyed,
                    "Private override cleanup on " + reason);
                Check(gun.tpsAnims == expectedGrip, "Weapon-specific grip cleanup on " + reason);
            }
            Init(); player.fps = false;
            var shared = Controller("CCV2_shotgun", "Rifle_Sprint");
            player.m_Animator = new Animator { runtimeAnimatorController = shared };
            OverrideControllerManager.shared = true;
            Begin(); Frame();
            Check(Plugin.Ready && Charge.Mode == Phase.Charging && !shared.destroyed &&
                shared["Forward_Sprint"].name == "Rifle_Sprint", "Never edit an aliased controller");
            OverrideControllerManager.shared = false;
            Init(); player.fps = false;
            player.m_Animator = new Animator { runtimeAnimatorController = shared };
            OverrideControllerManager.japanese = null;
            FPSAnimationCollection.fps_anims.Clear();
            Begin(); Frame();
            Check(player.m_Animator.runtimeAnimatorController == shared && Charge.Mode == Phase.Charging,
                "TPS missing asset preserves native animation");
            player.fps = true; Frame();
            Check(Sample(player, normal) == normal && Charge.Mode == Phase.Charging,
                "FPS missing asset preserves native animation");
            Contact();
        }
    }
}
