using System;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class Charge
    {
        // The Arisaka's two locomotion assets are already part of ER2.
        // Only substitute the standing sprint, leaving all weapon actions alone.
        private const string FpsSprint = "sprint_standing";
        private const string TpsSprint = "Forward_Sprint";
        private const string BayonetSprint = "Rifle_Sprint_Bayonet";
        private static BakedAnimationData fpsPose;
        private static bool fpsUnavailable, tpsUnavailable;
        private static Animator poseAnimator;
        private static AnimatorOverrideController savedController, privateController;
        private static GenericGun gripWeapon;
        private static HandheldItem.HandHeldAnims savedGrip, chargeGrip;

        // This Update can run separately from PlayerController.Update. Match
        // the manager's soldier explicitly and change only its current sample.
        internal static void FirstPersonPose(FPSGunManager __instance, ref BakedAnimationData __0)
        {
            if (!Plugin.Ready || !state.Active || suspended || fpsUnavailable || __0 == null) return;
            try
            {
                if (!owner || !__instance || __instance.unit != owner || !owner.IsFPSPlayer() ||
                    owner != Soldier.CurrentControlledSoldierOrNull() || !OnFoot(owner) ||
                    !rifle || !owner.HasHeldGun(0) || owner.GetHeldGun(0) != rifle || __0.clipName != FpsSprint) return;
                if (fpsPose == null)
                {
                    var sets = FPSAnimationCollection.fps_anims;
                    if (sets == null || !sets.TryGetValue("anims_rifle_bayonet", out var set) || !set ||
                        (fpsPose = set.GetBakedAnimation(FpsSprint)) == null || fpsPose.clipName != FpsSprint)
                    {
                        fpsUnavailable = true;
                        Plugin.Info("First-person bayonet sprint unavailable. Keeping the weapon pose.");
                        return;
                    }
                    Plugin.Info("First-person charge pose selected (anims_rifle_bayonet).");
                }
                __0 = fpsPose;
            }
            catch (Exception ex)
            {
                fpsUnavailable = true;
                Plugin.Info("First-person charge pose skipped. " + ex.Message);
            }
        }

        private static void UpdateThirdPersonPose()
        {
            if (tpsUnavailable) return;
            try
            {
                if (owner.IsFPSPlayer())
                {
                    if (poseAnimator != null || privateController != null || chargeGrip != null) RestoreController();
                    return;
                }
                var animator = owner.m_Animator;
                if (!animator) return;
                var active = animator.runtimeAnimatorController;
                if (poseAnimator == animator && active && active == (privateController ? privateController : savedController))
                    return;
                // A view swap or native reload can replace the controller.
                // Never put a stale controller back over the game's new one.
                RestoreController();
                var original = active ? active.TryCast<AnimatorOverrideController>() : null;
                if (!original || !original.runtimeAnimatorController ||
                    !original.runtimeAnimatorController.name.StartsWith("CCV2_base", StringComparison.Ordinal)) return;
                var current = original[TpsSprint];
                if (!current) return;
                poseAnimator = animator;
                savedController = original;
                if (current.name == BayonetSprint)
                {
                    ApplySupportGrip();
                    Plugin.Info("Third-person charge already uses the bayonet sprint.");
                    return;
                }
                var source = OverrideControllerManager.GetHumanoidAnimatorController("CCV2_rifle_jap");
                var japanese = source ? source.TryCast<AnimatorOverrideController>() : null;
                var clip = japanese ? japanese[TpsSprint] : null;
                if (!clip || clip.name != BayonetSprint)
                {
                    tpsUnavailable = true;
                    Plugin.Info("Third-person bayonet sprint unavailable. Keeping the weapon pose.");
                    return;
                }
                // Never edit an asset shared with other soldiers. Duplicate the
                // existing overrides, including this weapon's reload and grip.
                var copy = OverrideControllerManager.DuplicateOverrideController(original);
                if (!copy || copy == original || copy == japanese)
                    throw new InvalidOperationException("No independent sprint controller.");
                privateController = copy;
                copy.name = original.name;
                copy[TpsSprint] = clip;
                if (copy[TpsSprint] != clip)
                    throw new InvalidOperationException("No standing sprint slot.");
                animator.runtimeAnimatorController = copy;
                ApplySupportGrip();
                Plugin.Info($"Third-person charge pose selected ({current.name} to {BayonetSprint}).");
            }
            catch (Exception ex)
            {
                tpsUnavailable = true;
                RestoreController();
                Plugin.Info("Third-person charge pose skipped. " + ex.Message);
            }
        }

        private static void ApplySupportGrip()
        {
            // Some weapons normally drop the left hand during sprint. Keep
            // their own grip transform and let ER2 solve the arm during the
            // bayonet sprint. Never mutate the original animation settings.
            try
            {
                var settings = rifle.tpsAnims;
                if (settings == null || settings.IKWhenSprinting || !rifle.leftHandHoldPosition) return;
                var copy = settings.MemberwiseClone()?.TryCast<HandheldItem.HandHeldAnims>();
                if (copy == null || copy.Pointer == settings.Pointer)
                    throw new InvalidOperationException("No independent grip settings.");
                copy.IKWhenSprinting = true;
                gripWeapon = rifle;
                savedGrip = settings;
                chargeGrip = copy;
                gripWeapon.tpsAnims = copy;
                Plugin.Info($"Enabled supporting hand during charge for {rifle.name}.");
            }
            catch (Exception ex) { Plugin.Info("Charge grip skipped. " + ex.Message); }
        }

        private static void RestoreSupportGrip()
        {
            try
            {
                if (gripWeapon && chargeGrip != null && gripWeapon.tpsAnims?.Pointer == chargeGrip.Pointer)
                    gripWeapon.tpsAnims = savedGrip;
            }
            catch (Exception ex) { Plugin.Info("Charge grip cleanup skipped. " + ex.Message); }
            finally
            {
                gripWeapon = null;
                savedGrip = chargeGrip = null;
            }
        }

        private static void RestoreController()
        {
            RestoreSupportGrip();
            try
            {
                if (!privateController) return;
                if (poseAnimator && poseAnimator.runtimeAnimatorController == privateController)
                {
                    if (!savedController) return;
                    poseAnimator.runtimeAnimatorController = savedController;
                }
                UnityEngine.Object.Destroy(privateController);
            }
            catch (Exception ex) { Plugin.Info("Charge pose cleanup skipped. " + ex.Message); }
            finally
            {
                privateController = savedController = null;
                poseAnimator = null;
            }
        }

        private static void ClearPose()
        {
            RestoreController();
            fpsPose = null;
            fpsUnavailable = tpsUnavailable = false;
        }
    }
}
