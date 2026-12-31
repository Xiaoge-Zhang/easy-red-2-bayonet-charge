using System;
using Photon.Pun;
using UnityEngine;

namespace ER2BayonetCharge
{
    internal static partial class Charge
    {
        private static readonly ChargeState state = new();
        private static PlayerController controller;
        private static Soldier owner;
        private static GenericGun rifle;
        private static int battleId, frame = -1;
        private const float SpeedWindow = .125f, StallSeconds = .75f, StallFraction = .20f;
        private static Vector3 lastOrigin, lastTip, sampleOrigin;
        private static float stalled, sampleSeconds, minimumSpeed, airborne;
        private static int boosts, turns, forwardSamples, missedRequests;
        private static int pauseFrame = -1;
        private static bool suspended, feedbackWarning, notedWound;
        private static readonly GameInput[] interrupts =
        {
            GameInput.Fire, GameInput.Aim, GameInput.Reload, GameInput.Grenade,
            GameInput.SmokeGrenade, GameInput.UseBandages, GameInput.Inventory,
            GameInput.SwitchWeapon, GameInput.SwitchMeleeWeapon, GameInput.ChangeWeaponUp,
            GameInput.ChangeWeaponDown, GameInput.Crouch, GameInput.Prone, GameInput.Jump,
            GameInput.MoveBack
        };
        internal static Phase Mode => state.Mode;

        // Only the local controller's native Update can consume inputs, change
        // movement or resolve a contact. No state is written to any AI driver.
        private static bool InFrame => Plugin.Ready && frame >= 0 && frame == Time.frameCount;
        private static bool Owns(Soldier soldier) => InFrame && owner != null && soldier == owner;

        internal static void Reset(string reason = "reset")
        {
            StopImpactDip();
            ReleaseCorpse(reason);
            frame = -1;
            if (state.Weak) LogWindedEnd(reason, false);
            else if (state.Active)
                Plugin.Info($"Charge interrupted ({reason}) after {state.Seconds:F3}s. No winded timer started.");
            skippedSprintCosts = 0;
            ++voiceRequest;
            ShoutPlaying();
            HitAudio.Reset();
            EndWithdrawal("reset");
            state.Reset();
            ClearPose();
            controller = null;
            owner = null;
            rifle = null;
            battleId = 0;
            missedRequests = 0;
            pauseFrame = -1;
            suspended = false;
        }

        internal static void ControllerOff(PlayerController __instance)
        {
            if (controller != __instance) return;
            if (Pause.IsPaused() || pauseFrame == Time.frameCount) Suspend();
            else Reset("controller disabled");
        }

        private static void Suspend()
        {
            RestoreImpactDip();
            frame = -1;
            if (state.Pending) state.Reset();
            suspended = state.Active;
            if (suspended) ClearPose();
        }

        private static bool Solo(out int id)
        {
            id = 0;
            var battle = BattleManager.instance;
            if (!battle || battle.isPreview || BattleManager.isBattleEnded || ResourcesManager.isLoadingScene ||
                (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode)) return false;
            var match = MatchData.data;
            if (match == null || match.isMultiplayer ||
                (match.editorAction != MatchData.EditorAction.None &&
                 match.editorAction != MatchData.EditorAction.TestingMission)) return false;
            id = battle.GetInstanceID();
            return true;
        }

        private static bool OnFoot(Soldier s) =>
            s && s.IsAlive && !s.IsDead && !s.IsInjured && !s.HasSurrended() &&
            !s.IsOnVehicle() && !s.IsEnteringVehicle && !s.IsExitingFromVehicle() && !s.IsCarried();

        private static bool BlockedUI() =>
            !Application.isFocused || MiniMapGUI.MiniMapOpened || PlayerGUI.IsChatOpen ||
            InventoryPanel.isOpen || ResourcesManager.UsingGUI() || ResourcesManager.UsingTextBoxGUI();

        private static bool Grounded(Soldier s) =>
            s.IsGrounded || (s.m_controller && s.m_controller.enabled && s.m_controller.isGrounded);

        private static bool Sprinting => owner.isSprinting || controller.IsSprinting;

        private static GenericGun ReadyGun(Soldier s)
        {
            if (s.Pose == SoldierPose.Prone || s.IsJumping() || s.IsCarryingBody() ||
                s.IsThrowing || s.IsGunReloadingNow || s.IsBlocking || s.HoldsInventoryItem ||
                !s.HasHeldGun(0)) return null;
            var gun = s.GetHeldGun(0);
            if (!gun) return null;
            var attachment = gun.GetInstalledAttachment(AttachmentType.bayonet);
            var blade = attachment ? attachment.TryCast<AttachmentBayonet>() : gun.integratedBayonet;
            if (blade && blade.foldable && !blade.IsMounted) return null;
            if (s.HasBayonetReady || (blade && blade.IsMounted)) return gun;
            // A second attachment (flag, bipod, etc.) must neither qualify a
            // weapon nor mask a blade mounted in a different physical slot.
            var slots = gun.supportedAttachments;
            if (slots != null)
                for (int i = 0; i < slots.Length; ++i)
                {
                    var slot = slots[i];
                    if (slot == null || !gun.TryGetInstalledAttachmentForSlot(slot, out var actual) || !actual)
                        continue;
                    var fixedBlade = actual.TryCast<AttachmentBayonet>();
                    if (fixedBlade && (!fixedBlade.foldable || fixedBlade.IsMounted)) return gun;
                }
            return null;
        }

        private static bool StandForCharge(Soldier s)
        {
            if (s.Pose == SoldierPose.Crouch)
            {
                // ER2 checks overhead clearance and manages the collider itself.
                s.SetPose(SoldierPose.Idle, true, true, -1f);
                if (s.Pose != SoldierPose.Idle) return false;
            }
            if (controller.pose == SoldierPose.Crouch) controller.pose = SoldierPose.Idle;
            return s.Pose == SoldierPose.Idle;
        }

        private static GameInput? Interruption(VirtualGamepad pad)
        {
            foreach (var action in interrupts)
                if (pad.GetButtonDown(action, StickPressCondition.All)) return action;
            return null;
        }

        private static string Equipment(Soldier s)
        {
            if (!s.HasHeldGun(0)) return "no firearm";
            var gun = s.GetHeldGun(0);
            if (!gun) return "no firearm";
            try
            {
                var parts = gun.GetAttachmentsList();
                string ids = "";
                if (parts != null)
                    for (int i = 0; i < parts.Count && i < 12; ++i)
                        ids += (i == 0 ? "" : ", ") + parts[i];
                return $"{gun.name} [{ids}]";
            }
            catch (Exception) { return gun.name; }
        }

        internal static void Before(PlayerController __instance)
        {
            if (!Plugin.Ready || __instance != PlayerController.currentController) return;
            RestoreImpactDip();
            RestoreFinisherAim();
            frame = -1;
            ShoutPlaying();
            try
            {
                if (!Solo(out int id)) { Reset("left solo battle"); return; }
                if (Pause.IsPaused() || Time.timeScale <= 0f) { Suspend(); return; }
                // A missing Unity callback must never leave a frozen body behind.
                if (corpse != null && Time.frameCount - lastCorpseTick > 8)
                    ReleaseCorpse("driver stopped updating");
                var s = Soldier.CurrentControlledSoldierOrNull();
                if (!OnFoot(s)) { Reset("soldier unavailable or off foot"); return; }
                if (battleId != id || controller != __instance || owner != s)
                {
                    Reset("controller, soldier or battle changed");
                    owner = s;
                    controller = __instance;
                    battleId = id;
                    HitAudio.Prepare();
                }
                HitAudio.Tick();
                var pad = GamepadsAPI.GetGamepad();
                if (pad && (state.Active || state.Pending || state.Weak) &&
                    pad.GetButtonDown(GameInput.Start, StickPressCondition.All))
                {
                    pauseFrame = Time.frameCount;
                    Suspend();
                    return;
                }
                if (suspended)
                {
                    suspended = false;
                    // Never sweep across a camera or player reposition during pause.
                    ResetTravel(s);
                }
                if (state.Advance(Time.deltaTime))
                {
                    if (state.Weak)
                    {
                        LogWindedEnd("timer", true);
                        state.Reset();
                    }
                    else Finish("time limit");
                }
                if (!ReferenceEquals(withdrawalGun, null)) UpdateWithdrawal(pad);
                // Read unfiltered actions before enabling our button hooks for
                // this Update. Otherwise the mod would mask its own Fire/Aim checks.
                if (!state.Weak) ReadControls(s, pad);
                frame = Time.frameCount;
            }
            catch (Exception e) { Plugin.Disable(e); }
        }

        private static void ReadControls(Soldier s, VirtualGamepad pad)
        {
            if (!pad)
            {
                if (state.Active) Finish("lost input device");
                else state.Reset();
                return;
            }
            if (state.Active && Interruption(pad) is GameInput action)
            {
                // Return this same press to ER2 in the current Update.
                Finish("input " + action);
                return;
            }
            if (BlockedUI())
            {
                if (state.Active) Finish("interrupted");
                if (state.Pending) state.Reset();
                return;
            }
            if (state.Mode == Phase.Ready) HitAudio.PreviewControls();
            if (state.Active)
            {
                if (!rifle || ReadyGun(s) != rifle || s.IsAiming || s.Pose != SoldierPose.Idle)
                {
                    Finish("weapon, aim or stance");
                    return;
                }
                if (s.isBleeding && !notedWound)
                {
                    notedWound = true;
                    Plugin.Info("Wounded during charge. Continuing with native bleeding.");
                }
                return;
            }

            // Observe ER2's mapped action before it runs its own melee code.
            // The hold gesture remains available to the game's knife toggle.
            bool freshPress = !state.Pending;
            if (freshPress)
            {
                if (!pad.GetButtonDown(GameInput.Melee, StickPressCondition.All)) return;
                // Test actual travel after Move/MoveFPS. A physics tick may
                // have reset the previous velocity just before Update.
                if (s.isBleeding)
                {
                    if (Sprinting || pad.GetButton(GameInput.Sprint, StickPressCondition.All))
                        Plugin.Notify("Bandage before charging");
                    return;
                }
                if (!Sprinting || !Grounded(s) || controller.IsAiming || s.DoingMelee() || s.HasMovementsSlowed() || s.IsOutOfStamina() ||
                    !(rifle = ReadyGun(s)))
                {
                    if (missedRequests++ < 12)
                        Plugin.Info($"Melee left to ER2. Weapon={Equipment(s)}, sprint={Sprinting}, ground={Grounded(s)}, " +
                            $"pose={s.Pose}, mounted={s.HasBayonetReady}, slowed={s.HasMovementsSlowed()}, tired={s.IsOutOfStamina()}.");
                    return;
                }
                state.Press(Time.unscaledTime);
            }
            bool up = pad.GetButtonUp(GameInput.Melee, StickPressCondition.All);
            // Ignore bindings shared with the initial melee press. A different
            // action before launch cancels the tap without starting recovery.
            if ((!freshPress || up) && Interruption(pad).HasValue) { state.Reset(); return; }
            bool held = pad.GetButton(GameInput.Melee, StickPressCondition.All);
            if (state.ResolvePress(Time.unscaledTime, PlayerController.holdButtonDuration, up, held,
                !s.isBleeding && !s.IsOutOfStamina() && Grounded(s) && !s.DoingMelee() && !controller.IsAiming &&
                rifle && ReadyGun(s) == rifle))
            {
                bool crouched = s.Pose == SoldierPose.Crouch;
                if (!StandForCharge(s))
                {
                    state.Reset();
                    rifle = null;
                    Plugin.Notify("No room to stand");
                    return;
                }
                if (s.IsPressingTrigger || s.pressTriggerRequest) s.SetGunTriggerPressed(false);
                ResetTravel(s);
                boosts = turns = forwardSamples = skippedSprintCosts = 0;
                notedWound = false;
                ReleaseCorpse("new charge");
                state.Start(maximumTime.Seconds, windedTime.Seconds);
                Plugin.Notify("Bayonet charge");
                Plugin.Info($"Charge started. View={(s.IsFPSPlayer() ? "first" : "third")}, crouched={crouched}, " +
                    $"weapon={Equipment(s)}, limit={state.MaxSeconds:0.#}s, winded={state.RestSeconds:0.#}s. {StaminaStatus()}");
                PlayChargeVoice(s);
                HitAudio.Prepare();
            }
        }

        // No reliance on animated hands or the first-person camera's position.
        // The synthetic blade sits in front of the standing soldier in both views.
        private static Vector3 Origin(Soldier s) => s.transform.position + Vector3.up * ChargeState.TipHeight;
        private static Vector3 Tip(Vector3 origin, Soldier s)
        {
            var direction = s.transform.forward;
            direction.y = 0;
            return origin + direction.normalized * ChargeState.Reach;
        }

        private static void ResetTravel(Soldier soldier)
        {
            sampleOrigin = lastOrigin = Origin(soldier);
            lastTip = Tip(lastOrigin, soldier);
            stalled = sampleSeconds = airborne = 0;
            float run = soldier.runSpeed;
            // ER2 2.1.2 applies a 1.23 multiplier to standing run speed.
            // Use the normal sprint baseline even while slowed or wounded.
            if (!float.IsFinite(run) || run <= 0) run = 4f;
            minimumSpeed = run * 1.23f * ChargeState.MaxSpeed * StallFraction;
        }

        private static bool Stalled(Vector3 origin, Vector3 horizontalStep, float dt)
        {
            // Sample net movement, including sliding sideways along cover.
            // Short windows tolerate jitter and uneven physics/render ticks.
            if (state.Seconds <= 0 || !float.IsFinite(dt) || dt <= 0)
            {
                sampleOrigin = origin;
                return false;
            }
            sampleSeconds += dt;
            bool alreadyOverdue = stalled >= StallSeconds - 1e-6f;
            bool atDeadline = !alreadyOverdue && stalled + sampleSeconds >= StallSeconds - 1e-6f;
            if (!atDeadline && sampleSeconds < SpeedWindow - 1e-6f) return false;
            var travel = origin - sampleOrigin;
            travel.y = 0;
            float minimumTravel = minimumSpeed * sampleSeconds;
            bool slow = travel.sqrMagnitude < minimumTravel * minimumTravel;
            stalled = slow ? stalled + sampleSeconds : 0;
            sampleOrigin = origin;
            sampleSeconds = 0;
            if (stalled < StallSeconds - 1e-6f) return false;

            // Movement may have resumed on the last frame of a slow sample.
            // Give that step one window to distinguish escape from a single bump.
            float minimumStep = minimumSpeed * dt;
            return alreadyOverdue || horizontalStep.sqrMagnitude < minimumStep * minimumStep;
        }

        internal static void After(PlayerController __instance)
        {
            if (!InFrame || __instance != controller) return;
            frame = -1;
            if (!state.Active) return;
            try
            {
                if (Pause.IsPaused() || Time.timeScale <= 0f) { Suspend(); return; }
                // The native update could have opened a menu, changed soldier,
                // or invalidated the weapon between input and movement.
                if (controller != PlayerController.currentController || !Solo(out int id) || id != battleId ||
                    owner != Soldier.CurrentControlledSoldierOrNull() || !OnFoot(owner))
                { Reset("controller, soldier or battle changed"); return; }
                if (BlockedUI()) { Finish("menu opened"); return; }
                if (!rifle || ReadyGun(owner) != rifle || owner.Pose != SoldierPose.Idle)
                { Finish("weapon or stance"); return; }
                UpdateThirdPersonPose();
                var origin = Origin(owner);
                var tip = Tip(origin, owner);
                Vector3 step = origin - lastOrigin;
                // Never sweep a teleport, large discontinuity or airborne jump.
                float dt = Time.deltaTime;
                float limit = .5f + 12f * dt;
                if (!float.IsFinite(step.sqrMagnitude) || !float.IsFinite(tip.sqrMagnitude) ||
                    step.sqrMagnitude > limit * limit)
                { Finish("displacement interrupted"); return; }
                step.y = 0;
                bool forward = Vector3.Dot(step, owner.transform.forward) > .5f * dt;
                airborne = Grounded(owner) ? 0 : airborne + dt;
                if (airborne > .15f) { Finish("airborne"); return; }
                if (Stalled(origin, step, dt))
                { Finish($"stalled below {minimumSpeed:F2} m/s for {stalled:F2}s"); return; }
                if (!forward || airborne > 0)
                {
                    // No stationary/airborne hits and no buffered sweep on landing.
                    lastOrigin = origin;
                    lastTip = tip;
                    return;
                }

                var victim = TipSweep.FindFirst(owner, origin, lastTip, tip, ChargeState.TipRadius,
                    out bool blocked, out var contact, lastOrigin);
                lastOrigin = origin;
                lastTip = tip;
                // Cover can block this hit while the soldier keeps moving.
                // Never reuse an old tip position after brushing a wall.
                if (blocked || !victim) return;

                // Consume the charge BEFORE any death callbacks. Use the native
                // death routine once, without melee damage, manual stats or HP edits.
                var attacker = owner;
                var contactGun = rifle;
                var hitPose = victim.Pose;
                // Keep the two-handed sprint as the source of the body blend.
                // The charge itself still ends before the native kill callback.
                Finish("contact", handOffPose: true);
                var poseTest = PrepareCorpse(attacker, victim, hitPose);
                victim.Kill();
                if (victim && victim.IsDead && attacker && attacker == Soldier.CurrentControlledSoldierOrNull())
                {
                    BeginCorpse(poseTest);
                    ReportContact(attacker, victim, contact);
                    StartWithdrawal(attacker, contactGun);
                    if (execution != null) PlanFinalStep(contact - origin);
                    if (execution == null) HitAudio.Contact();
                    if (hitPose == SoldierPose.Crouch || hitPose == SoldierPose.Prone)
                        Plugin.Info($"Bayonet hit {hitPose} at {contact.y - origin.y + ChargeState.TipHeight:F2} m above attacker feet.");
                }
                else Plugin.Info("Target no longer available or death unconfirmed. No extra hit was sent.");
                // Only a live third-person withdrawal takes ownership of the pose.
                // Exceptions above go through Disable -> Reset -> ClearPose.
                if (!withdrawalAnimator) ClearPose();
            }
            catch (Exception e) { Plugin.Disable(e); }
        }

        private static void ReportContact(Soldier attacker, Soldier victim, Vector3 point)
        {
            try
            {
                // The optional parameter is a boxed IL2CPP struct. Passing
                // the C# default null causes the generated wrapper to throw.
                DamageFeedback.OnSoldierHit(attacker, victim, new Il2CppSystem.Nullable<Vector3>(point));
            }
            catch (Exception error)
            {
                // The victim has already died. Never retry the kill, change
                // counters manually or disable subsequent charges over feedback.
                if (!feedbackWarning)
                    Plugin.Info("Hit feedback unavailable. Charge remains enabled. " + error);
                feedbackWarning = true;
            }
        }

        private static void Finish(string reason, bool handOffPose = false)
        {
            float duration = state.Seconds;
            if (!state.Finish()) return;
            windedStartedAt = Time.unscaledTime;
            if (!handOffPose) ClearPose();
            rifle = null;
            Plugin.Info($"Charge ended ({reason}) after {duration:F2}s. Forward={forwardSamples}, movement={boosts}, steering={turns}. " +
                $"Winded started for {state.RestSeconds:0.#}s. Sprint costs skipped={skippedSprintCosts}. {StaminaStatus()}");
            Plugin.Notify($"Winded  -  {state.RestSeconds:0.#} s");
        }

        // Both movement paths in 2.1.2 use this multiplier. Never scale the
        // frame delta, write a transform or change the shared run speed.
        internal static void Boost(Soldier __instance, ref float __result)
        {
            if (!state.Active || !Owns(__instance) || __result < 1f) return;
            __result *= state.Speed;
            ++boosts;
        }

        internal static void Steer(ref Vector2 __result)
        {
            if (!state.Active || !InFrame) return;
            __result.y *= state.Steering;
            ++turns;
        }

        // Feed the same forward axis as a held W. ER2 transforms the input
        // relative to the camera in TPS and the soldier in FPS. Never move the
        // transform manually, synthesize key events or touch a sprint toggle.
        internal static void Forward(ControllerAxis __0, ref double __result)
        {
            if (!InFrame) return;
            // Brace the attacker through contact. The sprint slider still owns
            // the deadline, and a deliberate combat action yields on this frame.
            if (Planted && __0 is ControllerAxis.LeftStickX or ControllerAxis.LeftStickY)
            { __result = 0d; return; }
            if (__0 != ControllerAxis.LeftStickY || !state.Active) return;
            __result = 1d;
            ++forwardSamples;
        }

        // ER2 drops the sprint request on key-up and while bleeding. Override
        // just this frame's movement argument. Injury and death stay native.
        internal static void Move(Soldier __instance, ref Vector3 __0, ref bool __2)
        {
            if ((!state.Active && !state.Weak) || !Owns(__instance)) return;
            __2 = state.Active;
            // Clear lingering horizontal movement after the dash without
            // changing vertical movement, position or the soldier's physics.
            if (Planted) { __0.x = 0f; __0.z = 0f; }
        }
        internal static bool Trigger(Soldier __instance, bool __0) =>
            !__0 || !state.Active || !Owns(__instance);
        internal static bool Melee(Soldier __instance) =>
            (!state.Pending && !state.Active) || !Owns(__instance);
        internal static void Button(GameInput __0, ref bool __result)
        {
            if (!__result || !InFrame) return;
            if ((state.Weak && __0 == GameInput.Sprint) ||
                (state.Active && __0 is GameInput.Fire or GameInput.Aim or GameInput.Melee))
                __result = false;
        }
    }
}
