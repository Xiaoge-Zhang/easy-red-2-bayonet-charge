using System;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class Charge
    {
        // The native kill stays at contact. Both views sample the victim's
        // clock relative to maximum extension, including after a view switch.
        internal const float FpsApproach = .34f, WithdrawalSeconds = .56f;
        private const float BladeStop = .16f, LegacyDuration = .52f;
        private static CorpsePose execution;
        private static bool waitingForView, strikePlayed, thrustReported;
        private static float legacyStart;
        private static bool Planted => state.Weak && execution != null &&
            (!execution.Paired || execution.FromStrike < .35f);
        private const string WithdrawalClip = "melee_bayonet_standing";
        private const string StabState = "FullBody.Bayonet.BayonetStanding";
        private const string WalkState = "FullBody.Standing Strafe";
        private const float StabOffset = 20f / 60f;
        // From frame 20, BayonetStand braces for about six frames, then
        // withdraws through frame 35. ER2 starts leaving this state at ~.601s.
        private const float BodyBlendSeconds = .05f;
        private const float BraceEnd = .10f, PullEnd = .26f;
        private const float SettleStart = .40f, SettleEnd = .49f;
        private const float FpsContact = 12f / 30f, FpsEnd = 24f / 30f;
        private static GenericGun withdrawalGun;
        private static FPSGunManager withdrawalManager;
        private static AnimationOverrideLayer withdrawalLayer;
        private static Animator withdrawalAnimator;
        private static RuntimeAnimatorController withdrawalController;
        private static bool withdrawalFirst, withdrawalObserved, withdrawalBodyPlayed;

        private static bool CanWithdraw() =>
            (state.Weak || (execution != null && state.Mode == Phase.Ready)) &&
            owner && owner == Soldier.CurrentControlledSoldierOrNull() && OnFoot(owner) &&
            withdrawalGun && owner.HasHeldGun(0) && owner.GetHeldGun(0) == withdrawalGun &&
            owner.Pose == SoldierPose.Idle && !owner.IsAiming && !owner.IsGunReloadingNow &&
            !owner.IsThrowing && !owner.HoldsInventoryItem && !owner.DoingMelee();

        private static void StartWithdrawal(Soldier attacker, GenericGun gun)
        {
            if (attacker != owner || !gun || !state.Weak) return;
            withdrawalGun = gun;
            withdrawalObserved = withdrawalBodyPlayed = false;
            strikePlayed = waitingForView = thrustReported = false;
            legacyStart = 0f;
            aimReported = approachReported = false;
            ClearStandingRig();
            thrustReach = 0f;
            execution = corpse;
            try
            {
                if (!CanWithdraw()) { EndWithdrawal("attacker unavailable"); return; }
                ShowWithdrawal(owner.IsFPSPlayer(), execution != null ? -execution.StrikeAt : 0f);
            }
            catch (Exception e) { EndWithdrawal("unavailable. " + e.Message); }
        }

        private static void ResumeUnpaired()
        {
            legacyStart = state.Seconds;
            HitAudio.Contact();
            try { ShowWithdrawal(owner.IsFPSPlayer(), 0f); }
            catch (Exception e) { EndWithdrawal("fallback unavailable. " + e.Message); }
        }

        private static void ShowWithdrawal(bool first, float elapsed)
        {
            withdrawalFirst = first;
            waitingForView = elapsed < -(first ? FpsApproach : StabOffset);
            if (waitingForView) return;
            if (first)
            {
                // The hands are nearly neutral by now. Don't pop in a new
                // layer on the last few frames of a camera change.
                if (elapsed >= SettleStart)
                {
                    if (execution == null) EndWithdrawal("already settled in FPS");
                    return;
                }
                StartFirstPersonWithdrawal(elapsed);
            }
            else if (!withdrawalBodyPlayed) StartThirdPersonWithdrawal(elapsed);
            if (!thrustReported && execution?.Stance == SoldierPose.Idle && (withdrawalLayer != null || withdrawalBodyPlayed))
            {
                thrustReported = true;
                Plugin.Info($"Standing thrust {(first ? "FPS" : "TPS")} started at {execution.Age:F3}s, " +
                    $"turn submitted at {execution.TurnedAt:F3}s, gap={execution.Age - execution.TurnedAt:F3}s.");
            }
        }

        private static void UpdateWithdrawal(VirtualGamepad pad)
        {
            try
            {
                float elapsed = execution != null ? execution.FromStrike : state.Seconds - legacyStart;
                if (!CanWithdraw()) { EndWithdrawal("soldier or weapon changed"); return; }
                if (elapsed >= (execution != null ? WithdrawalSeconds : LegacyDuration) - 1e-5f)
                { EndWithdrawal("complete", true); return; }
                if (!pad || BlockedUI())
                {
                    EndWithdrawal(!pad ? "input lost" : "menu", true);
                    return;
                }
                var action = Interruption(pad);
                if (action.HasValue || pad.GetButtonDown(GameInput.Melee, StickPressCondition.All))
                {
                    EndWithdrawal("interrupted by " + (action ?? GameInput.Melee), true);
                    return;
                }
                if (execution != null)
                {
                    if (!execution.Paired) return;
                    if (!execution.HasAimPoint) { EndWithdrawal("target unavailable", true); return; }
                    if (!strikePlayed) AdvanceFinalStep();
                    // Native collision callbacks can end an execution.
                    if (execution == null) return;
                    if (!execution.TurnComplete) return;
                    if (!strikePlayed && elapsed >= -1e-5f)
                    {
                        strikePlayed = true;
                        execution.HandOffAtStrike();
                        HitAudio.Contact();
                        if (withdrawalFirst && owner.IsFPSPlayer()) StartImpactDip();
                        Plugin.Info($"Finisher strike {execution.Stance} at {execution.Age:F3}s.");
                    }
                    if (dipListening && elapsed >= (standingRig?.Weapon != null ? SettleEnd : DipDuration))
                        StopImpactDip();
                }
                bool first = owner.IsFPSPlayer();
                if (first != withdrawalFirst || waitingForView)
                {
                    if (first != withdrawalFirst)
                    {
                        ReleaseWithdrawal(false);
                        // A return to TPS seeks to the same strike clock. It
                        // must regain its rig before applying the pitch offset.
                        if (execution != null && first) withdrawalBodyPlayed = false;
                    }
                    ShowWithdrawal(first, elapsed);
                    return;
                }
                if (first)
                {
                    if (execution != null && elapsed >= SettleStart && withdrawalLayer == null) return;
                    if (!withdrawalManager || withdrawalManager.unit != owner ||
                        owner.GetFPSGunManager() != withdrawalManager || withdrawalManager.activeOverrides == null ||
                        !withdrawalManager.activeOverrides.Contains(withdrawalLayer))
                    {
                        EndWithdrawal("FPS layer removed by game");
                        return;
                    }
                    // Check the layer on a later game tick, before re-timing it.
                    if (!withdrawalObserved && withdrawalLayer.IsActive && withdrawalLayer.AnimationTime > FpsContact)
                    {
                        withdrawalObserved = true;
                        Plugin.Info($"Withdrawal FPS layer active at {withdrawalLayer.AnimationTime:F3}s.");
                    }
                    SeekWithdrawal(elapsed);
                }
                else if (!ReferenceEquals(withdrawalAnimator, null) && !HasWithdrawalRig())
                {
                    EndWithdrawal("TPS rig replaced");
                }
                else if (!withdrawalObserved && withdrawalAnimator && OwnsWithdrawalState(false))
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
            if (clip.clipName != WithdrawalClip || !float.IsFinite(clip.length) || Math.Abs(clip.length - FpsEnd) >= .01f ||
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
            withdrawalObserved = false;
            SeekWithdrawal(elapsed);
            Plugin.Info($"Withdrawal FPS started at {layer.AnimationTime:F3}s ({clip.clipName}), elapsed={elapsed:F3}s.");
        }

        private static float SmoothRamp(float fraction)
        {
            float x = Math.Clamp(fraction, 0f, 1f);
            return x * x * (3f - 2f * x);
        }

        private static void SeekWithdrawal(float elapsed)
        {
            // Frame 10 has a large camera kick. Use the steady extension at
            // frames 12-13 instead. Stretch that one frame over the brace,
            // smoothly catch up during the pull, then play the normal tail.
            // Always seek from contact time, including after a view switch.
            float brace = FpsContact + elapsed / (30f * BraceEnd);
            float normal = FpsContact + (FpsEnd - FpsContact) * elapsed / LegacyDuration;
            float pull = SmoothRamp((elapsed - BraceEnd) / (PullEnd - BraceEnd));
            // Stay on the steady extension during the procedural draw and
            // thrust. The earlier baked kick on frames 10-11 moves the camera.
            float sample = execution == null ? brace + (normal - brace) * pull :
                FpsContact + .36f * SmoothRamp((elapsed - BladeStop) / .33f);
            withdrawalLayer.startTime = Time.time - sample;

            // Seeking into the middle of the clip bypasses its native fade-in.
            // Let the gun plant first, then roll into the supporting hand. Ease
            // out before even the shortest (.5 s) winded setting releases it.
            float remaining = 1f - SmoothRamp((elapsed - SettleStart) / (SettleEnd - SettleStart));
            float plant = (execution == null ? SmoothRamp(elapsed / BodyBlendSeconds) :
                Drive(elapsed)) * remaining;
            float roll = (execution == null ? SmoothRamp(elapsed / .08f) :
                SmoothRamp((elapsed + FpsApproach) / FpsApproach)) * remaining;
            // Start with the correct weights even on a mid-stroke view swap.
            // Restore the original strengths if the rig cannot be mapped.
            if (execution?.Stance == SoldierPose.Idle && !strokeFallback)
            {
                var pose = SampleStroke(elapsed);
                plant = .25f * pose.Reach;
                roll = .45f * pose.Reach;
            }
            withdrawalLayer.pos_weight = new Vector3(plant, plant, plant);
            withdrawalLayer.rot_weight = new Vector3(roll, roll, roll);
        }

        private static void StartThirdPersonWithdrawal(float elapsed)
        {
            // Leave room for the native exit. Skipping a late body entry must
            // not discard the clock if the player switches back to FPS.
            float offset = StabOffset + elapsed;
            bool tail = offset + BodyBlendSeconds >= .60f;
            if (tail && (execution?.Stance != SoldierPose.Idle || elapsed >= SettleEnd)) return;
            var animator = owner.m_Animator;
            int hash = Animator.StringToHash(StabState);
            if (!animator || !animator.isActiveAndEnabled || !animator.runtimeAnimatorController)
                throw new InvalidOperationException("No active TPS rig.");
            if (!animator.HasState(0, hash) || !animator.HasState(0, Animator.StringToHash(WalkState)))
                throw new InvalidOperationException($"Missing TPS bayonet or return state on {animator.runtimeAnimatorController.name}.");
            withdrawalAnimator = animator;
            withdrawalController = animator.runtimeAnimatorController;
            // A late switch can join just the procedural return on the
            // standing locomotion rig without restarting a native stab.
            if (tail) return;
            animator.CrossFadeInFixedTime(hash, BodyBlendSeconds, 0, offset);
            withdrawalBodyPlayed = true;
            withdrawalObserved = false;
            Plugin.Info($"Withdrawal TPS started at {offset:F3}s ({StabState}).");
        }

        private static bool HasWithdrawalRig() =>
            withdrawalAnimator && withdrawalAnimator.isActiveAndEnabled && withdrawalAnimator == owner.m_Animator &&
            withdrawalAnimator.runtimeAnimatorController == withdrawalController;

        private static bool OwnsWithdrawalState(bool includeTransition)
        {
            var animator = withdrawalAnimator;
            int hash = Animator.StringToHash(StabState);
            if (includeTransition && animator.IsInTransition(0))
                return animator.GetNextAnimatorStateInfo(0).fullPathHash == hash;
            return animator.GetCurrentAnimatorStateInfo(0).fullPathHash == hash;
        }

        private static void ReleaseWithdrawal(bool blendOut)
        {
            StopImpactDip();
            RestoreFinisherAim();
            ClearStandingRig();
            try
            {
                if (withdrawalManager && withdrawalLayer != null)
                    withdrawalManager.activeOverrides?.Remove(withdrawalLayer);
                // Respect a native transition already taking over the body.
                // Never force standing on death, incapacitation or player swap.
                if (blendOut && CanWithdraw() && HasWithdrawalRig() && OwnsWithdrawalState(true))
                    withdrawalAnimator.CrossFadeInFixedTime(Animator.StringToHash(WalkState), .06f, 0, 0f);
            }
            catch (Exception e) { Plugin.Info("Withdrawal cleanup skipped. " + e.Message); }
            finally
            {
                withdrawalManager = null;
                withdrawalLayer = null;
                withdrawalAnimator = null;
                withdrawalController = null;
                ClearPose();
            }
        }

        private static void EndWithdrawal(string reason, bool blendOut = false)
        {
            if (ReferenceEquals(withdrawalGun, null)) return;
            var active = execution;
            stepController = null;
            ReleaseWithdrawal(blendOut);
            withdrawalGun = null;
            execution = null;
            waitingForView = false;
            if (active != null && active == corpse) ReleaseCorpse(reason);
            Plugin.Info($"Withdrawal ended ({reason}) at {state.Seconds:F3}s, observed={withdrawalObserved}.");
        }
    }
}
