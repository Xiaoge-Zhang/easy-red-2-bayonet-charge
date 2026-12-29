using System;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class Charge
    {
        // Both rigs use the first part of the existing winded timer. The only
        // entry point is a confirmed contact, after the charge has been consumed.
        private const float WithdrawalSeconds = .52f;
        private const string WithdrawalClip = "melee_bayonet_standing";
        private const string StabState = "FullBody.Bayonet.BayonetStanding";
        private const string WalkState = "FullBody.Standing Strafe";
        private const float StabOffset = 20f / 60f;
        private static GenericGun withdrawalGun;
        private static FPSGunManager withdrawalManager;
        private static AnimationOverrideLayer withdrawalLayer;
        private static Animator withdrawalAnimator;
        private static RuntimeAnimatorController withdrawalController;
        private static bool withdrawalFirst, withdrawalObserved;

        private static bool CanWithdraw() =>
            state.Weak && owner && owner == Soldier.CurrentControlledSoldierOrNull() && OnFoot(owner) &&
            withdrawalGun && owner.HasHeldGun(0) && owner.GetHeldGun(0) == withdrawalGun &&
            owner.Pose == SoldierPose.Idle && !owner.IsAiming && !owner.IsGunReloadingNow &&
            !owner.IsThrowing && !owner.HoldsInventoryItem && !owner.DoingMelee();

        private static void StartWithdrawal(Soldier attacker, GenericGun gun)
        {
            if (attacker != owner || !gun || !state.Weak) return;
            withdrawalGun = gun;
            withdrawalObserved = false;
            try
            {
                if (!CanWithdraw()) { EndWithdrawal("attacker unavailable"); return; }
                ShowWithdrawal(owner.IsFPSPlayer(), 0f);
            }
            catch (Exception e) { EndWithdrawal("unavailable. " + e.Message); }
        }

        private static void ShowWithdrawal(bool first, float elapsed)
        {
            withdrawalFirst = first;
            withdrawalObserved = false;
            if (first) StartFirstPersonWithdrawal(elapsed);
            else StartThirdPersonWithdrawal(elapsed);
        }

        private static void UpdateWithdrawal(VirtualGamepad pad)
        {
            try
            {
                float elapsed = state.Seconds;
                if (!CanWithdraw()) { EndWithdrawal("soldier or weapon changed"); return; }
                if (elapsed >= WithdrawalSeconds) { EndWithdrawal("complete", true); return; }
                if (!pad || BlockedUI() || Interruption(pad).HasValue ||
                    pad.GetButtonDown(GameInput.Melee, StickPressCondition.All))
                {
                    EndWithdrawal("interrupted", true);
                    return;
                }
                bool first = owner.IsFPSPlayer();
                if (first != withdrawalFirst)
                {
                    ReleaseWithdrawal(false);
                    ShowWithdrawal(first, elapsed);
                    return;
                }
                if (first)
                {
                    if (!withdrawalManager || withdrawalManager.unit != owner ||
                        owner.GetFPSGunManager() != withdrawalManager || withdrawalManager.activeOverrides == null ||
                        !withdrawalManager.activeOverrides.Contains(withdrawalLayer))
                    {
                        EndWithdrawal("FPS layer removed by game");
                        return;
                    }
                    // Check the layer on a later game tick, before re-timing it.
                    if (!withdrawalObserved && withdrawalLayer.IsActive && withdrawalLayer.AnimationTime > .4f)
                    {
                        withdrawalObserved = true;
                        Plugin.Info($"Withdrawal FPS layer active at {withdrawalLayer.AnimationTime:F3}s.");
                    }
                    SeekWithdrawal(elapsed);
                }
                else if (!withdrawalObserved && OwnsWithdrawalState(false))
                {
                    withdrawalObserved = true;
                    Plugin.Info($"Withdrawal TPS state active at {withdrawalAnimator.GetCurrentAnimatorStateInfo(0).normalizedTime:F2} normalized.");
                }
            }
            catch (Exception e) { EndWithdrawal("skipped. " + e.Message); }
        }

        private static void StartFirstPersonWithdrawal(float elapsed)
        {
            var manager = owner.GetFPSGunManager();
            if (!manager || manager.unit != owner || manager.activeOverrides == null)
                throw new InvalidOperationException("No local FPS manager.");
            var sets = FPSAnimationCollection.fps_anims;
            BakedAnimationData clip = null;
            if (sets != null && sets.TryGetValue("anims_rifle_bayonet", out var bayonet) && bayonet)
                clip = bayonet.GetBakedAnimation(WithdrawalClip);
            if (clip == null && sets != null && sets.TryGetValue("anims_rifle", out var standard) && standard)
                clip = standard.GetBakedAnimation(WithdrawalClip);
            if (clip == null) throw new InvalidOperationException("No FPS standing bayonet clip.");
            if (clip.clipName != WithdrawalClip || !float.IsFinite(clip.length) || Math.Abs(clip.length - .8f) >= .01f ||
                (clip.events != null && clip.events.Count != 0))
                throw new InvalidOperationException($"Unexpected FPS clip {clip.clipName}, length={clip.length:F3}, events={clip.events?.Count}.");

            // ER2 appends one new additive layer. Keep its identity so a
            // concurrent recoil, suppression or injury layer is never edited.
            var layers = manager.activeOverrides;
            int index = layers.Count;
            var full = new Vector3(1f, 1f, 1f);
            manager.PlayOverrideAnimation(clip, AnimationBlendMode.Additive, clip.length, full, full, 0f, .2f);
            var layer = layers.Count == index + 1 ? layers[index] : null;
            if (layer == null || layer.animData?.Pointer != clip.Pointer)
                throw new InvalidOperationException("No new FPS bayonet layer.");
            withdrawalManager = manager;
            withdrawalLayer = layer;
            SeekWithdrawal(elapsed);
            Plugin.Info($"Withdrawal FPS started at {layer.AnimationTime:F3}s ({clip.clipName}).");
        }

        private static void SeekWithdrawal(float elapsed)
        {
            // AnimationTime is raw scaled seconds. Duration only controls
            // expiry and fades. Sample from peak extension to the last frame.
            withdrawalLayer.startTime = Time.time - (.4f + .4f * elapsed / WithdrawalSeconds);
        }

        private static void StartThirdPersonWithdrawal(float elapsed)
        {
            // This state begins its own exit at 0.601s. Don't enter the state
            // past its exit on a late camera change or play a second stab.
            float offset = StabOffset + elapsed;
            if (offset >= .55f) { EndWithdrawal("already settling in TPS"); return; }
            var animator = owner.m_Animator;
            int hash = Animator.StringToHash(StabState);
            if (!animator || !animator.isActiveAndEnabled || !animator.runtimeAnimatorController)
                throw new InvalidOperationException("No active TPS rig.");
            if (!animator.HasState(0, hash) || !animator.HasState(0, Animator.StringToHash(WalkState)))
                throw new InvalidOperationException($"Missing TPS bayonet or return state on {animator.runtimeAnimatorController.name}.");
            withdrawalAnimator = animator;
            withdrawalController = animator.runtimeAnimatorController;
            animator.CrossFadeInFixedTime(hash, .05f, 0, offset);
            Plugin.Info($"Withdrawal TPS started at {offset:F3}s ({StabState}).");
        }

        private static bool OwnsWithdrawalState(bool includeTransition)
        {
            var animator = withdrawalAnimator;
            if (!animator || !animator.isActiveAndEnabled || animator != owner.m_Animator ||
                animator.runtimeAnimatorController != withdrawalController) return false;
            int hash = Animator.StringToHash(StabState);
            if (includeTransition && animator.IsInTransition(0))
                return animator.GetNextAnimatorStateInfo(0).fullPathHash == hash;
            return animator.GetCurrentAnimatorStateInfo(0).fullPathHash == hash;
        }

        private static void ReleaseWithdrawal(bool blendOut)
        {
            try
            {
                if (withdrawalManager && withdrawalLayer != null)
                    withdrawalManager.activeOverrides?.Remove(withdrawalLayer);
                // Respect a native transition already taking over the body.
                // Never force standing on death, incapacitation or player swap.
                if (blendOut && withdrawalAnimator && CanWithdraw() && OwnsWithdrawalState(true))
                    withdrawalAnimator.CrossFadeInFixedTime(Animator.StringToHash(WalkState), .06f, 0, 0f);
            }
            catch (Exception e) { Plugin.Info("Withdrawal cleanup skipped. " + e.Message); }
            finally
            {
                withdrawalManager = null;
                withdrawalLayer = null;
                withdrawalAnimator = null;
                withdrawalController = null;
            }
        }

        private static void EndWithdrawal(string reason, bool blendOut = false)
        {
            if (ReferenceEquals(withdrawalGun, null)) return;
            ReleaseWithdrawal(blendOut);
            withdrawalGun = null;
            Plugin.Info($"Withdrawal ended ({reason}) at {state.Seconds:F3}s, observed={withdrawalObserved}.");
        }
    }
}
