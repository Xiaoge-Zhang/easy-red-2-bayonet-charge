using System;
using UnityEngine;
using Photon.Pun;
using HarmonyLib;

namespace ER2BayonetCharge
{
    internal static partial class ChargeTests
    {
        private static Soldier player;
        private static PlayerController pc;
        private static int checks;
        private static float speed, steering;
        private static bool canSprint, canShoot, canAim, canMelee;
        private static double forwardAxis;
        private static bool sprintRequest;
        private static void Check(bool ok, string what)
        {
            if (!ok) throw new InvalidOperationException(what + " in " + Charge.Mode);
            ++checks;
        }
        private static void Init()
        {
            Charge.Reset();
            ItemsDatabase.Reset();
            AudioSettings.dspTime = 0;
            Time.time = Time.unscaledTime = 0;
            Time.timeScale = 1;
            Time.inFixedTimeStep = false;
            Physics.world = Array.Empty<Collider>();
            PhotonNetwork.InRoom = PhotonNetwork.OfflineMode = false;
            pc = PlayerController.currentController = new PlayerController { IsSprinting = true };
            player = Soldier.local = new Soldier { isSprinting = true, fps = true };
            MatchData.data = new MatchData();
            BattleManager.instance = new BattleManager();
            ResourcesManager.menu = ResourcesManager.textbox = ResourcesManager.isLoadingScene = false;
            Pause.paused = PlayerGUI.IsChatOpen = MiniMapGUI.MiniMapOpened = InventoryPanel.isOpen = false;
            GamepadsAPI.pad = new VirtualGamepad();
            DamageFeedback.count = 0;
            DamageFeedback.throwOnFeedback = false;
            DamageFeedback.lastPoint = default;
        }

        private static bool Allowed(GameInput button)
        {
            bool value = true;
            Charge.Button(button, ref value);
            return value;
        }
        private static void Frame(string input = "", float dt = .02f, Action during = null, bool moving = true,
            GameInput? action = null)
        {
            ++Time.frameCount;
            Time.unscaledTime += dt;
            Time.deltaTime = Pause.paused ? 0f : dt;
            Time.time += Time.deltaTime;
            AudioSettings.dspTime += Time.deltaTime;
            GamepadsAPI.pad.down = input == "press";
            GamepadsAPI.pad.held = input == "press" || input == "hold";
            GamepadsAPI.pad.up = input == "release";
            GamepadsAPI.pad.pressed = action;
            Charge.Before(pc);
            forwardAxis = action == GameInput.MoveBack ? -1d : player.isSprinting ? 1d : 0d;
            Charge.Forward(ControllerAxis.LeftStickY, ref forwardAxis);
            sprintRequest = (pc.IsSprinting || player.isSprinting) && !player.isBleeding;
            Vector3 motion = new Vector3(.2f, -.8f, 1f);
            Charge.Move(player, ref motion, ref sprintRequest);
            bool request = true;
            Charge.Move(player, ref motion, ref request);
            if (motion.y != -.8f || (forwardAxis != 0 && motion.z == 0))
                throw new InvalidOperationException("Unexpected movement override");
            canSprint = request && Allowed(GameInput.Sprint);
            canShoot = Charge.Trigger(player, true) && Allowed(GameInput.Fire);
            canAim = Allowed(GameInput.Aim);
            canMelee = Charge.Melee(player) && Allowed(GameInput.Melee);
            speed = player.SlowDownMultiplier();
            Charge.Boost(player, ref speed);
            var rotation = new Vector2 { x = 2, y = 1 };
            Charge.Steer(ref rotation);
            if (rotation.x != 2) throw new InvalidOperationException("Pitch clamped");
            steering = rotation.y;
            if (moving) player.transform.position += player.velocity * Time.deltaTime * speed * (float)forwardAxis;
            during?.Invoke();
            Charge.After(pc);
        }
        private static void Tap() { Frame("press"); Frame("release"); }
        private static void Begin()
        {
            Frame("press");
            Check(Charge.Mode == Phase.Pressed && !canMelee && speed == 1, "Tap pending");
            Frame("release");
            Check(Charge.Mode == Phase.Charging && !canMelee && !canShoot && !canAim, "Charge started");
        }
        private static Collider Body(Soldier unit, float z) => new CharacterController
        {
            parentUnit = unit, radius = .12f,
            transform = { position = player.transform.position + new Vector3(0, 1.16f, z) }
        };
        private static void Contact()
        {
            var near = new Soldier { faction = "B" };
            var far = new Soldier { faction = "B" };
            near.deathAction = () => Check(Charge.Mode == Phase.Recovering, "Deactivate tip before callbacks");
            Physics.world = new[] { Body(far, 2.8f), Body(near, 1.8f) };
            Frame(dt: .12f);
            Check(Charge.Mode == Phase.Recovering && near.deathCount == 1 &&
                far.deathCount == 0 && DamageFeedback.count == 1, "One terminal contact");
            Check(DamageFeedback.lastPoint.z > 1f && DamageFeedback.lastPoint.y > 0f, "Feedback at contact");
            Frame(during: () =>
            {
                bool ai = true;
                var native = Vector3.forward;
                Charge.Move(far, ref native, ref ai);
                Check(ai && Allowed(GameInput.Reload), "Recovery leaves AI and reload alone");
                bool movementRequest = true;
                Charge.Move(player, ref native, ref movementRequest);
                Check(!movementRequest && !Allowed(GameInput.Sprint), "Block both toggle and held sprint");
            });
            Check(!canSprint && canShoot && canAim && canMelee && speed == 1 && steering == 1,
                "Only sprint locked");
            Check(far.deathCount == 0 && near.deathCount == 1 && DamageFeedback.count == 1,
                "No repeated kill");
        }

        private static void Gestures()
        {
            Init();
            Frame("press"); Frame("hold", .30f);
            Check(Charge.Mode == Phase.Ready && canMelee, "Hold belongs to knife");
            Frame("release");
            Check(Charge.Mode == Phase.Ready, "Long release ignored");
            Init(); Frame("press"); player.IsGrounded = false; Frame("release");
            Check(Charge.Mode == Phase.Ready, "Airborne release cancelled");
            foreach (var setup in new Action[]
            {
                () => pc.IsSprinting = player.isSprinting = false,
                () => player.HasBayonetReady = player.gun.blade.IsMounted = false,
                () => player.gun = null, () => player.HoldsInventoryItem = true,
                () => { player.gun.blade.foldable = true; player.gun.blade.IsMounted = false; },
                () => player.inVehicle = true, () => player.Pose = SoldierPose.Prone,
                () => player.exhausted = true, () => player.IsGunReloadingNow = true,
                () => player.IsInjured = true, () => player.IsDead = true, () => player.IsAlive = false,
                () => player.surrendered = true, () => player.slowed = true,
                () => MiniMapGUI.MiniMapOpened = true, () => InventoryPanel.isOpen = true,
                () => PlayerGUI.IsChatOpen = true, () => ResourcesManager.textbox = true,
                () => MatchData.data.isMultiplayer = true, () => PhotonNetwork.InRoom = true,
                () => MatchData.data.editorAction = MatchData.EditorAction.Editing,
                () => BattleManager.instance.isPreview = true, () => player.fighting = true
            })
            {
                Init(); setup(); Tap();
                Check(Charge.Mode == Phase.Ready && canMelee && canSprint && steering == 1,
                    "Ineligible action left alone: " + setup.Method.Name);
            }
            Init(); player.gun.blade = null;
            player.gun.integratedBayonet = new AttachmentBayonet { foldable = true };
            Begin();
        }
        private static void StanceAndAttachments()
        {
            foreach (bool fps in new[] { true, false })
            {
                Init();
                player.fps = fps;
                pc.pose = player.Pose = SoldierPose.Crouch;
                Frame("press");
                Check(player.stanceCalls == 0 && player.Pose == SoldierPose.Crouch, "Wait for tap before standing");
                pc.IsSprinting = player.isSprinting = false;
                Frame("release", during: () =>
                    Check(player.Pose == SoldierPose.Idle && pc.pose == SoldierPose.Idle && forwardAxis == 1 &&
                        sprintRequest && Charge.Mode == Phase.Charging, "Stand before first charge movement"));
                Frame();
                Check(player.stanceCalls == 1 && Charge.Mode == Phase.Charging, "Stand once");
            }
            Init(); player.lowCeiling = true;
            pc.pose = player.Pose = SoldierPose.Crouch;
            Tap();
            Check(player.Pose == SoldierPose.Crouch && pc.pose == SoldierPose.Crouch && player.stanceCalls == 1 &&
                Charge.Mode == Phase.Ready && canSprint && canMelee, "No space to stand, no charge or lockout");
            Init(); pc.pose = player.Pose = SoldierPose.Crouch;
            Frame("press"); Frame("hold", .3f); Frame("release");
            Check(canMelee && player.stanceCalls == 0 && Charge.Mode == Phase.Ready, "Crouch hold stays native");
            pc.IsSprinting = player.isSprinting = false;
            Tap();
            Check(canMelee && player.stanceCalls == 0 && Charge.Mode == Phase.Ready, "Walking crouch melee stays native");

            foreach (var gun in new[] { "ArisakaT99LW", "Type11_LMG" })
            {
                Init();
                player.gun.name = gun;
                player.HasBayonetReady = false;
                player.gun.blade = null;
                var slot = new SupportedAttachment();
                player.gun.supportedAttachments = new[] {
                    new SupportedAttachment { installed = new Attachment() }, slot
                };
                Tap();
                Check(Charge.Mode == Phase.Ready && canMelee, gun + " flag or bipod alone");
                slot.installed = new AttachmentBayonet { foldable = true, IsMounted = false };
                Tap();
                Check(Charge.Mode == Phase.Ready, gun + " folded bayonet");
                slot.installed = new AttachmentBayonet();
                Begin();
                Frame();
                Check(Charge.Mode == Phase.Charging, gun + " bayonet behind accessory");
                slot.installed = null;
                Frame();
                Check(Charge.Mode == Phase.Recovering, gun + " removing bayonet during charge");
            }
        }
        private static void HandsFree()
        {
            foreach (bool fps in new[] { true, false })
            {
                Init(); player.fps = fps; Begin();
                pc.IsSprinting = player.isSprinting = false;
                float start = player.transform.position.z;
                for (int i = 0; i < 30; ++i) Frame();
                Check(Charge.Mode == Phase.Charging && forwardAxis == 1d && sprintRequest &&
                    player.transform.position.z > start + 3.6f, "Release all movement, keep charging");
                Frame(action: GameInput.ChangeCameraView, during: () =>
                {
                    var other = new Soldier();
                    bool ai = false;
                    var native = Vector3.forward;
                    Charge.Move(other, ref native, ref ai);
                    double lateral = -.25;
                    Charge.Forward(ControllerAxis.LeftStickX, ref lateral);
                    Check(!ai && lateral == -.25 && Charge.Mode == Phase.Charging, "No AI or lateral input override");
                    player.fps = !fps;
                });
                double idle = 0;
                Charge.Forward(ControllerAxis.LeftStickY, ref idle);
                bool request = false;
                var native = Vector3.forward;
                Charge.Move(player, ref native, ref request);
                Check(!request && idle == 0 && Allowed(GameInput.Fire), "No hook leakage after Update");
                Frame();
                Check(Charge.Mode == Phase.Charging && sprintRequest && forwardAxis == 1, "Change view mid-charge");
            }
            Init(); Begin();
            pc.IsSprinting = player.isSprinting = false;
            Frame(action: GameInput.Start, during: () =>
            {
                Charge.ControllerOff(pc);
                Pause.paused = true;
                ResourcesManager.menu = true;
            });
            Check(Charge.Mode == Phase.Charging && forwardAxis == 0 && !sprintRequest, "Escape suspends");
            Charge.ControllerOff(pc);
            var enemy = new Soldier { faction = "B" };
            Physics.world = new[] { Body(enemy, 1.3f) };
            Frame(dt: 12f);
            Check(Charge.Mode == Phase.Charging && !enemy.IsDead && forwardAxis == 0, "No timeout or sweep paused");
            Pause.paused = ResourcesManager.menu = false;
            player.transform.position += Vector3.forward * 5f;
            Frame();
            Check(!enemy.IsDead && Charge.Mode == Phase.Charging && forwardAxis == 1 && sprintRequest,
                "Resume without sweeping the pause or requiring keys");
            for (int i = 0; i < 498; ++i) Frame();
            Check(Charge.Mode == Phase.Charging, "Full active time after resume");
            Frame();
            Check(Charge.Mode == Phase.Recovering && forwardAxis == 0 && !sprintRequest, "Stop driving at timeout");
        }
        private static void CancelActions()
        {
            Init(); pc.pose = player.Pose = SoldierPose.Crouch;
            Frame("press"); Frame("release", action: GameInput.Fire);
            Check(Charge.Mode == Phase.Ready && canShoot && canSprint && player.stanceCalls == 0,
                "Conflicting tap never stands or incurs recovery");
            foreach (var input in new[] { GameInput.Fire, GameInput.Aim, GameInput.Reload, GameInput.Grenade,
                GameInput.SmokeGrenade, GameInput.UseBandages, GameInput.Inventory, GameInput.SwitchWeapon,
                GameInput.SwitchMeleeWeapon, GameInput.ChangeWeaponUp, GameInput.ChangeWeaponDown, GameInput.Crouch,
                GameInput.Prone, GameInput.Jump, GameInput.MoveBack })
            {
                Init(); Begin();
                var enemy = new Soldier { faction = "B" };
                Physics.world = new[] { Body(enemy, 1.3f) };
                Frame(action: input, during: () =>
                {
                    bool samePress = GamepadsAPI.pad.GetButtonDown(input, StickPressCondition.All);
                    Check(samePress && canShoot && canAim && canMelee && !canSprint &&
                        Charge.Mode == Phase.Recovering, "Immediate handoff on " + input);
                });
                Check(!enemy.IsDead && speed == 1 && steering == 1, "No final hit or boost on " + input);
                Frame(dt: 2.5f);
                Check(Charge.Mode == Phase.Ready && canSprint, "Recovery after " + input);
            }
            foreach (bool fps in new[] { true, false })
            {
                Init(); player.fps = fps; Begin();
                pc.IsSprinting = player.isSprinting = false;
                Frame(action: GameInput.MoveLeft);
                Frame(action: GameInput.MoveRight);
                Frame(action: GameInput.MoveForward);
                Frame();
                Check(Charge.Mode == Phase.Charging && forwardAxis == 1d, "Other directions and key release keep charging");
                float previous = player.transform.position.z;
                Frame(action: GameInput.MoveBack);
                Check(Charge.Mode == Phase.Recovering && forwardAxis == -1d && !sprintRequest &&
                    player.transform.position.z < previous, "Move Back immediately returns the movement axis to ER2");
            }
        }
        private static void ChargeVoice()
        {
            foreach (bool fps in new[] { true, false })
            {
                Init(); player.fps = fps;
                player.faction = fps ? "Japan_axis" : "B";
                pc.pose = player.Pose = SoldierPose.Crouch;
                Frame("press");
                Check(player.voiceRequests == 0, "No voice before tap completes");
                Frame("release");
                Check(player.voiceRequests == 1 && player.correctSpeech, "Controlled soldier speaks on successful launch");
                Frame(); player.fps = !fps; Frame();
                Pause.paused = true; Frame(dt: 1f); Pause.paused = false; Frame();
                Frame(action: GameInput.MoveBack); Tap();
                Check(player.voiceRequests == 1, "No replay on camera change, resume, cancel or recovery");
                Frame(dt: 2.5f); Begin();
                Check(player.voiceRequests == 2 && player.correctSpeech, "Next charge makes exactly one new request");
            }
            foreach (Action setup in new Action[]
            {
                () => { player.lowCeiling = true; player.Pose = SoldierPose.Crouch; },
                () => player.isBleeding = true,
                () => player.gun = null,
                () => MatchData.data.isMultiplayer = true,
                () => PhotonNetwork.InRoom = true,
                () => pc.IsSprinting = player.isSprinting = false
            })
            {
                Init(); setup(); Tap();
                Check(player.voiceRequests == 0, "No speech for a rejected charge");
            }
            Init(); Frame("press"); Frame("hold", .3f); Frame("release");
            Frame("press"); Frame("release", action: GameInput.Fire);
            Check(player.voiceRequests == 0, "Silent on knife hold or interrupted tap");
            Init(); player.throwOnSpeech = true; Begin(); Contact();
            Check(player.voiceRequests == 1 && Plugin.Ready, "Audio failure cannot stop a charge or cause retries");
        }
        private static void WoundDuringCharge()
        {
            Init(); Frame("press"); player.isBleeding = true; Frame("release");
            Check(Charge.Mode == Phase.Ready && canMelee, "Wound before tap completes");
            Init(); Begin();
            pc.IsSprinting = player.isSprinting = false;
            player.isBleeding = player.slowed = true;
            player.health = 39;
            var enemy = new Soldier { faction = "B" };
            Physics.world = new[] { Body(enemy, 1.3f) };
            Frame(dt: .3f, moving: false);
            Check(!enemy.IsDead && Charge.Mode == Phase.Charging && sprintRequest && speed == .35f,
                "Wound reaction leaves charge active without stationary damage");
            Frame();
            Check(enemy.IsDead && Charge.Mode == Phase.Recovering && player.isBleeding && player.health == 39,
                "Wounded charge can finish without clearing the wound");
            Frame(dt: 2.5f);
            player.slowed = false;
            pc.IsSprinting = player.isSprinting = true;
            Tap();
            Check(Charge.Mode == Phase.Ready && canMelee && player.health == 39 && player.isBleeding,
                "Cannot charge again while bleeding, even when sprint flag is set");
            player.isBleeding = false;
            Begin();
            Check(player.health == 39, "Bandaged at low health can charge");
            player.isBleeding = true;
            Frame(action: GameInput.UseBandages);
            Check(Charge.Mode == Phase.Recovering && player.isBleeding && player.health == 39,
                "Bandage action interrupts and leaves actual healing to game");
            Init(); Begin(); player.isBleeding = true;
            for (int i = 0; i < 8; ++i) Frame(dt: .10f, moving: false);
            Check(Charge.Mode == Phase.Recovering && player.isBleeding && player.health == 100,
                "A prolonged obstruction stops even a wounded charge");
        }
        private static void FeedbackFailure()
        {
            Init(); Begin();
            DamageFeedback.throwOnFeedback = true;
            Contact();
            Check(Plugin.Ready, "Native feedback failure does not disable the mod");
            Frame(dt: 2.5f);
            DamageFeedback.throwOnFeedback = false;
            DamageFeedback.count = 0;
            Physics.world = Array.Empty<Collider>();
            Begin(); Contact();
            Check(Plugin.Ready, "Subsequent charge works");
        }
        private static void Timing()
        {
            Init(); Begin();
            Frame(dt:.2f);
            Check(Math.Abs(speed-1.175f) < .0001f && Math.Abs(steering-.9f) < .0001f, "Half ramp");
            Frame(dt:.2f, during: () =>
            {
                float ai = .5f;
                var other = new Soldier();
                Charge.Boost(other, ref ai);
                Check(ai == .5f && Charge.Melee(other) && Charge.Trigger(other,true), "AI untouched");
                Check(Allowed(GameInput.ChangeCameraView), "View switch allowed");
                float hurt = .35f;
                Charge.Boost(player, ref hurt);
                Check(hurt == .35f, "Never override a stock movement penalty");
            });
            Check(Math.Abs(speed-1.35f) < .0001f && steering == .8f, "Max boost and steer");
            player.fps = false;
            for (int i = 0; i < 479; i++) Frame();
            Check(Charge.Mode == Phase.Charging && player.spent == 0, "No stamina cost through 9.98 seconds");
            Frame();
            Check(Charge.Mode == Phase.Recovering && !canSprint && canShoot, "10 s timeout");
            Tap();
            Check(Charge.Mode == Phase.Recovering && canMelee, "No repeat charge");
            Pause.paused = true;
            Frame(dt:4);
            Pause.paused = false;
            Frame(dt:2.45f);
            Check(!canSprint && Charge.Mode == Phase.Recovering, "Paused time excluded, 2.49 s elapsed");
            Frame(dt:.01f);
            Check(canSprint && Charge.Mode == Phase.Ready, "Sprint restored at 2.5 s");
            Begin();
        }
        private static void Obstructions()
        {
            foreach (int fps in new[] { 20, 30, 60, 144, 240 })
            {
                Init(); Begin();
                int frames = (fps * 3 + 3) / 4;
                for (int i = 1; i < frames; ++i) Frame(dt: 1f / fps, moving: false);
                Check(Charge.Mode == Phase.Charging, "Grace before sustained stop at " + fps);
                Frame(dt: 1f / fps, moving: false);
                Check(Charge.Mode == Phase.Recovering, "Stop after 0.75 s at " + fps);
            }
            Init(); pc.pose = player.Pose = SoldierPose.Crouch;
            Frame("press"); Frame("release", moving: false);
            var enemy = new Soldier { faction = "B" };
            Physics.world = new[] { Body(enemy, 1.3f) };
            Frame(moving: false, dt: .3f);
            Check(player.Pose == SoldierPose.Idle && enemy.deathCount == 0 && Charge.Mode == Phase.Charging,
                "Stationary stand has time to get moving and cannot kill");
            Frame();
            Check(enemy.IsDead && Charge.Mode == Phase.Recovering, "Contact after getting moving");

            Init(); Begin();
            enemy = new Soldier { faction = "B" };
            var shielded = Body(enemy, 1.43f);
            var wall = new Collider { radius = .10f,
                transform = { position = player.transform.position + new Vector3(0, 1.16f, .8f) } };
            Physics.world = new[] { wall, shielded };
            Frame(); Frame();
            Check(!enemy.IsDead && Charge.Mode == Phase.Charging, "Cover denies contact without ending movement");
            Physics.world = new[] { shielded };
            Frame();
            Check(enemy.IsDead && enemy.deathCount == 1 && Charge.Mode == Phase.Recovering,
                "Clear contact after brushing cover");

            // Compare actual horizontal travel with 20% of 4 * 1.23 * 1.35 m/s.
            foreach (float baseline in new[] { 4f, float.NaN, 0f, 8f })
            {
                Init(); player.runSpeed = baseline; Begin();
                player.velocity = new Vector3(baseline == 8f ? 1.50f : .93f, 0, 0);
                for (int i = 0; i < 74; ++i) Frame(dt: .01f);
                Check(Charge.Mode == Phase.Charging, "Grace during slow drift");
                Frame(dt: .01f);
                Check(Charge.Mode == Phase.Recovering, "Sustained drift below individual speed threshold");
            }
            Init(); Begin(); player.velocity = new Vector3(1.05f, 0, 0);
            for (int i = 0; i < 120; ++i) Frame(dt: .01f);
            Check(Charge.Mode == Phase.Charging, "Moving sideways above threshold keeps the charge");
            Init(); Begin();
            var anchor = player.transform.position;
            for (int i = 0; i < 110; ++i)
            {
                float sign = (i % 2 == 0) ? 1 : -1;
                Frame(moving: false, dt: 1f / 120, during: () =>
                    player.transform.position = anchor + new Vector3(sign * .03f, sign * .08f, 0));
            }
            Check(Charge.Mode == Phase.Recovering, "Sideways jitter and vertical bobs are not real progress");
            Init(); Begin();
            for (int i = 0; i < 74; ++i) Frame(moving: false, dt: .01f);
            for (int i = 0; i < 40; ++i) Frame(dt: .01f);
            Check(Charge.Mode == Phase.Charging, "Escape on the deadline clears stale slow samples");
            Frame(moving: false, dt: .3f); Frame(moving: false, dt: .3f);
            Pause.paused = true; Frame(dt: 2f); Pause.paused = false;
            Frame(moving: false, dt: .25f);
            Check(Charge.Mode == Phase.Charging, "Resume samples from the current position");
            Frame(action: GameInput.Reload); Frame(dt: 2.5f); Begin();
            Frame(moving: false, dt: .3f); Frame(moving: false, dt: .3f);
            Check(Charge.Mode == Phase.Charging, "New charge does not inherit a partial stall");
        }
        private static void Interruption()
        {
            Init(); Begin();
            player.gun = new GenericGun(); Frame();
            Check(Charge.Mode == Phase.Recovering && !canSprint, "Weapon switch");
            Init(); Begin();
            MiniMapGUI.MiniMapOpened = true; Frame();
            Check(!canSprint && Charge.Mode == Phase.Recovering, "Map does not bypass rest");
            Init(); Begin();
            Frame(during: () => PhotonNetwork.InRoom = true);
            Check(Charge.Mode == Phase.Ready, "Online switch");
            Init(); Begin(); Frame(during: () => player.transform.position = new Vector3(5,0,0));
            Check(Charge.Mode == Phase.Recovering, "Teleport not swept");
            Init(); Begin(); Frame(during: () => Soldier.local = new Soldier());
            Check(Charge.Mode == Phase.Ready, "Swapped units before sweep");
            Init(); Begin(); Charge.ControllerOff(pc);
            Check(Charge.Mode == Phase.Ready && Allowed(GameInput.Sprint), "Controller released");
        }
        private static void InjuryAndDeath()
        {
            foreach (bool fps in new[] { true, false })
            {
                Init(); player.fps = fps; Begin(); Contact();
                player.health = 37; player.isBleeding = true; player.slowed = true;
                Frame();
                Check(!canSprint && speed == .35f && canShoot && canAim, "Existing wound during recovery");
                Frame(dt:2.5f);
                Check(Charge.Mode == Phase.Ready && player.health == 37 && player.isBleeding &&
                    player.slowed && speed == .35f && player.spent == 0, "No healing or stamina edits at expiry");
            }
            Init(); Begin(); Contact(); player.Kill(); Frame();
            Check(Charge.Mode == Phase.Ready && player.IsDead && player.deathCount == 1 &&
                player.health == 0, "Death during weakness");
            player = Soldier.local = new Soldier { isSprinting = true };
            Frame();
            Check(canSprint && player.health == 100 && Charge.Mode == Phase.Ready, "Clean respawn");
            Init(); Begin();
            var enemy = new Soldier { faction = "B" };
            Physics.world = new[] { Body(enemy, 1.8f) };
            Frame(dt:.1f, during: () => { player.IsInjured = true; player.health = 1; });
            Check(player.IsInjured && player.health == 1 && Charge.Mode == Phase.Ready &&
                !enemy.IsDead, "Incapacitation takes priority over a hit");
            Init(); Begin(); Contact(); player.IsInjured = true; Frame();
            Check(player.IsInjured && Charge.Mode == Phase.Ready, "Incapacitation takes control in recovery");
            Init(); Begin(); Contact();
            player = Soldier.local = new Soldier { isSprinting = true };
            Frame(); Check(canSprint && Charge.Mode == Phase.Ready, "No inherited weakness after squad switch");
        }
        public static void Main()
        {
            var plugin = new Plugin();
            plugin.Load();
            Check(Plugin.Ready && Harmony.Targets.Count == 20, "Expected hook set");
            TipTests.Run();
            Gestures();
            StanceAndAttachments();
            HandsFree();
            CancelActions();
            ChargeVoice();
            ShoutVolume();
            ShoutPriority();
            HitSound();
            PreviewHits();
            WoundDuringCharge();
            FeedbackFailure();
            Timing();
            Obstructions();
            Interruption();
            InjuryAndDeath();
            PoseTests();
            WithdrawalTests();
            LowTargetTests();
            CorpseTests();
            TimingSliderTests(plugin);
            StaminaTests();
            Check(plugin.Unload() && !Plugin.Ready && Harmony.Targets.Count == 0, "Plugin unload");
            Console.WriteLine($"Charge workflow: {checks} checks passed.");
        }
    }
}
