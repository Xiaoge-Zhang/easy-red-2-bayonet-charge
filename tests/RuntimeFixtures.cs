using System;
using System.Reflection;
using System.Collections.Generic;
using UnityEngine;

// Only linked into the offline tests. Build.ps1 compiles the plugin separately
// against the actual ER2 assembly and loader.
namespace UnityEngine
{
    public partial class CharacterController { public bool enabled = true, isGrounded; }
    public partial struct Vector2 { public float x, y; }
    public static class Time
    {
        public static int frameCount;
        public static bool inFixedTimeStep;
        public static float time, unscaledTime, deltaTime, timeScale = 1, fixedDeltaTime = .02f;
    }
    public static class Application { public static bool isFocused = true; }
}
namespace Photon.Pun
{
    public static class PhotonNetwork { public static bool InRoom, OfflineMode; }
}
namespace Il2CppSystem
{
    public sealed class Action<T>
    {
        private System.Action<T> fn;
        public static implicit operator Action<T>(System.Action<T> fn) => new() { fn = fn };
        public void Invoke(T argument) => fn(argument);
    }
    public sealed class Nullable<T> where T : struct
    {
        public T Value { get; }
        public Nullable(T value) { Value = value; }
    }
}
public static partial class ResourcesManager
{
    public static bool isLoadingScene, menu, textbox;
    public static bool UsingGUI() => menu;
    public static bool UsingTextBoxGUI() => textbox;
}
public partial class BattleManager : Component
{
    public static BattleManager instance;
    public static bool isBattleEnded;
    public bool isPreview;
}
public class MatchData
{
    public enum EditorAction { None, TestingMission, Editing }
    public static MatchData data;
    public bool isMultiplayer;
    public EditorAction editorAction;
}
public static class Pause { public static bool paused; public static bool IsPaused() => paused; }
public static class MiniMapGUI { public static bool MiniMapOpened; }
public static class InventoryPanel { public static bool isOpen; }
public class PlayerGUI : Component
{
    public static PlayerGUI instance = new();
    public static bool IsChatOpen;
    public static string lastText;
    public static void ShowShortText(string text, bool ignored) => lastText = text;
}
public enum GameInput
{
    Sprint, Melee, Fire, Aim, Reload, Jump, ChangeCameraView, Start, Grenade, SmokeGrenade,
    UseBandages, Inventory, SwitchWeapon, SwitchMeleeWeapon, ChangeWeaponUp, ChangeWeaponDown, Crouch, Prone,
    MoveForward, MoveBack, MoveLeft, MoveRight
}
public enum ControllerAxis { LeftStickX, LeftStickY, RightStickX, RightStickY }
public enum StickPressCondition { All }
public enum SoldierPose { Idle, Crouch, Prone }
public enum AttachmentType { bayonet }
public class Attachment : Component { }
public class AttachmentBayonet : Attachment { public bool foldable, IsMounted = true; }
public class SupportedAttachment { public Attachment installed; }
public class HandheldItem : Component
{
    public class HandHeldAnims
    {
        private static int nextPointer;
        public IntPtr Pointer = new(++nextPointer);
        public bool IKWhenSprinting = true;
        public string userController;
        public new HandHeldAnims MemberwiseClone()
        {
            var copy = (HandHeldAnims)base.MemberwiseClone();
            copy.Pointer = new IntPtr(++nextPointer);
            return copy;
        }
        public T TryCast<T>() where T : class => this as T;
    }
    public HandHeldAnims tpsAnims = new();
    public Transform leftHandHoldPosition = new();
}
public partial class GenericGun : HandheldItem
{
    public bool genericSlot;
    public bool UseGenericFPSJoint() => genericSlot;
    public string name = "Test rifle";
    public AttachmentBayonet integratedBayonet;
    public AttachmentBayonet blade = new();
    public Attachment GetInstalledAttachment(AttachmentType type) => blade;
    public SupportedAttachment[] supportedAttachments;
    public bool TryGetInstalledAttachmentForSlot(SupportedAttachment slot, out Attachment attachment)
    {
        attachment = slot.installed;
        return attachment;
    }
    public List<string> GetAttachmentsList() => new();
}
public class VoiceManager
{
    public enum VoiceClip { imCharging = 17, charge = 22 }
}
public partial class Soldier
{
    public int voiceRequests;
    public bool throwOnSpeech, correctSpeech;
    public bool IsVoiceLocked, deferVoice;
    public AudioClip chosenVoice = new();
    public AudioSource voiceSoundEmitter = new();
    public Il2CppSystem.Action<AudioClip> speechCallback;
    public void Say(VoiceManager.VoiceClip clip, float delay, int index, Il2CppSystem.Action<AudioClip> callback)
    {
        ++voiceRequests;
        correctSpeech = this == local && Pose == SoldierPose.Idle &&
            ER2BayonetCharge.Charge.Mode == ER2BayonetCharge.Phase.Charging &&
            clip == VoiceManager.VoiceClip.charge && delay == 0 && index == -1 && callback != null;
        if (throwOnSpeech) throw new InvalidOperationException("Voice not available");
        speechCallback = callback;
        if (deferVoice) return;
        if (!IsVoiceLocked && voiceSoundEmitter)
        {
            voiceSoundEmitter.clip = chosenVoice;
            voiceSoundEmitter.spatialBlend = fps ? 0f : 1f;
            voiceSoundEmitter.Play();
        }
        callback?.Invoke(chosenVoice);
    }
    public bool IsInjured, IsEnteringVehicle, isSprinting, HasBayonetReady = true, IsGrounded = true;
    public bool IsThrowing, IsGunReloadingNow, IsBlocking, HoldsInventoryItem, IsPressingTrigger, pressTriggerRequest;
    public bool IsAiming, inVehicle, exiting, carried, carrying, jumping, fighting, slowed, exhausted, fps;
    public bool isBleeding;
    public bool lowCeiling;
    public int stanceCalls;
    public int health = 100, spent, deathCount;
    public float staminaCount = 100f, slowDownMovement_time;
    public SoldierPose Pose;
    public Vector3 m_GroundNormal = Vector3.up;
    public float runSpeed = 4f;
    public GenericGun gun = new();
    public Vector3 velocity = Vector3.forward * 6f;
    public CharacterController m_controller = new();
    public Action deathAction;
    public static Soldier local;
    public static Soldier CurrentControlledSoldierOrNull() => local;
    public bool IsOnVehicle() => inVehicle;
    public bool IsExitingFromVehicle() => exiting;
    public bool IsCarried() => carried;
    public bool IsCarryingBody() => carrying;
    public bool IsJumping() => jumping;
    public bool DoingMelee() => fighting;
    public bool HasMovementsSlowed() => slowed;
    public bool IsOutOfStamina() => exhausted;
    public bool IsFPSPlayer() => fps;
    public void SetPose(SoldierPose pose, bool refresh, bool anim, float dt)
    {
        if (ER2BayonetCharge.Charge.Mode != ER2BayonetCharge.Phase.Pressed)
            throw new InvalidOperationException("Stand must precede activation");
        ++stanceCalls;
        if (!lowCeiling) Pose = pose;
    }
    public bool HasHeldGun(int slot) => gun;
    public GenericGun GetHeldGun(int slot) => gun;
    public Vector3 GetCurrentVelocity() => velocity;
    public void DecreaseStamina(int amount)
    {
        if (!ER2BayonetCharge.Charge.AllowStaminaCost(this, amount)) return;
        spent += amount;
        staminaCount -= amount;
        if (staminaCount < 0f) { staminaCount = 0f; exhausted = true; }
    }
    public void SetGunTriggerPressed(bool active) => IsPressingTrigger = pressTriggerRequest = active;
    public void Kill() { ++deathCount; IsDead = true; IsAlive = false; health = 0; deathAction?.Invoke(); }
    public void MoveFPS(Vector3 dir, SoldierPose pose, bool sprint, float dt) { }
    public void Move(Vector3 dir, SoldierPose pose, bool sprint, float dt) { }
    public float SlowDownMultiplier() => slowed ? .35f : 1f;
    public void Melee() { }
}
public static class DamageFeedback
{
    public static int count;
    public static bool throwOnFeedback;
    public static Vector3 lastPoint;
    public static void OnSoldierHit(Soldier attacker, Soldier victim, Il2CppSystem.Nullable<Vector3> hitPoint)
    {
        if (attacker != Soldier.local || !victim.IsDead || victim.deathCount != 1 ||
            hitPoint == null || !float.IsFinite(hitPoint.Value.sqrMagnitude))
            throw new InvalidOperationException("Invalid hit feedback");
        lastPoint = hitPoint.Value;
        count++;
        if (throwOnFeedback) throw new NullReferenceException("Simulated native feedback failure");
    }
}
public class PlayerController : Component
{
    public static PlayerController currentController;
    public static float holdButtonDuration = .28f;
    public bool IsAiming, IsSprinting;
    public SoldierPose pose;
    public void Update() {}
    public void OnDisable() {}
    public static Vector2 GetCameraRotationInput() => default;
}
public static class GamepadsAPI
{
    public static VirtualGamepad pad = new();
    public static VirtualGamepad GetGamepad() => pad;
}
public class VirtualGamepad : Component
{
    public bool down, held, up;
    public GameInput? pressed;
    public double GetAxis(ControllerAxis axis) => 0d;
    public bool GetButtonDown(GameInput action, StickPressCondition condition)
    {
        bool value = pressed == action || (action == GameInput.Melee && down);
        ER2BayonetCharge.Charge.Button(action, ref value);
        return value;
    }
    public bool GetButtonUp(GameInput action, StickPressCondition condition) => action == GameInput.Melee && up;
    public bool GetButton(GameInput action, StickPressCondition condition) => action == GameInput.Melee && held;
    public bool GetButtonUpNotHeld(GameInput action, StickPressCondition condition) => up;
}
namespace BepInEx.Configuration
{
    public sealed class ConfigEntry<T> { public T Value { get; set; } }
}
namespace BepInEx
{
    public sealed class BepInPlugin : Attribute { public BepInPlugin(string id, string name, string version) { } }
    public sealed class BepInProcess : Attribute { public BepInProcess(string name) { } }
    public sealed class Config
    {
        public bool Value;
        public Config Bind(string group, string name, bool value, string explanation) => new() { Value = value };
        public Configuration.ConfigEntry<int> Bind(string group, string name, int value, string explanation) =>
            new() { Value = value };
        public static readonly Dictionary<string, Configuration.ConfigEntry<float>> timings = new();
        public Configuration.ConfigEntry<float> Bind(string group, string name, float value, string explanation)
        {
            if (!timings.TryGetValue(name, out var entry))
                timings[name] = entry = new() { Value = value };
            return entry;
        }
    }
}
namespace BepInEx.Logging
{
    public class ManualLogSource
    {
        public void LogError(object o) => throw new InvalidOperationException(o.ToString());
        public static readonly List<string> Entries = new();
        public void LogInfo(object o) { Entries.Add(o.ToString()); }
        public void LogWarning(object o) => throw new InvalidOperationException(o.ToString());
    }
}
namespace BepInEx.Unity.IL2CPP
{
    public abstract class BasePlugin
    {
        public Logging.ManualLogSource Log = new();
        public Config Config = new();
        public T AddComponent<T>() where T : Component =>
            (T)Activator.CreateInstance(typeof(T), new object[] { IntPtr.Zero });
        public abstract void Load();
        public abstract bool Unload();
    }
}
namespace HarmonyLib
{
    public static class AccessTools
    {
        public static MethodInfo Method(Type type, string method, Type[] args = null)
        {
            var flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            return args == null ? type.GetMethod(method, flags) : type.GetMethod(method, flags, null, args, null);
        }
    }
    public class HarmonyMethod { public HarmonyMethod(MethodInfo m) { } }
    public class Harmony
    {
        public Harmony(string id) {}
        public static readonly HashSet<MethodInfo> Targets = new();
        public void Patch(MethodInfo original, HarmonyMethod prefix, HarmonyMethod postfix)
        {
            if (!Targets.Add(original) || (prefix == null && postfix == null))
                throw new InvalidOperationException("Invalid simulated hook");
        }
        public void UnpatchSelf() => Targets.Clear();
    }
}
