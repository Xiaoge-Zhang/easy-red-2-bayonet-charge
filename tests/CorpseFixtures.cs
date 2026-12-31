using System;
using System.Collections.Generic;
using UnityEngine;

// Test the recorded world poses and the handoff to physics. There is no
// simulated joint solver, gravity or frame interpolation in these fixtures.
namespace UnityEngine
{
    public class MonoBehaviour : Component
    {
        public MonoBehaviour(IntPtr pointer) { }
    }

    public partial struct Vector3
    {
        public static Vector3 right => new(1, 0, 0);
        public static Vector3 Cross(Vector3 a, Vector3 b) =>
            new(a.y*b.z - a.z*b.y, a.z*b.x - a.x*b.z, a.x*b.y - a.y*b.x);
        public static Vector3 operator -(Vector3 v) => new(-v.x, -v.y, -v.z);
    }

    public readonly struct Quaternion
    {
        private readonly Vector3 xyz;
        private readonly float w;
        private Quaternion(Vector3 xyz, float w) { this.xyz = xyz; this.w = w; }
        public static Quaternion identity => new(Vector3.zero, 1);
        public Quaternion normalized
        {
            get
            {
                float length = MathF.Sqrt(xyz.sqrMagnitude + w * w);
                return length > 1e-6f ? new Quaternion(xyz / length, w / length) : identity;
            }
        }
        public static Quaternion Inverse(Quaternion q) => new(-q.xyz, q.w);
        public static Quaternion Lerp(Quaternion a, Quaternion b, float t)
        {
            float u = Math.Clamp(t, 0, 1);
            float v = Vector3.Dot(a.xyz, b.xyz) + a.w * b.w < 0f ? -u : u;
            return new Quaternion(a.xyz * (1f - u) + b.xyz * v, a.w * (1f - u) + b.w * v).normalized;
        }
        public static Quaternion AngleAxis(float angle, Vector3 axis)
        {
            if (axis.sqrMagnitude < 1e-10f) return identity;
            float half = angle * (MathF.PI / 360f);
            return new(axis.normalized * MathF.Sin(half), MathF.Cos(half));
        }
        public static Quaternion operator *(Quaternion a, Quaternion b) =>
            new(a.w * b.xyz + b.w * a.xyz + Vector3.Cross(a.xyz, b.xyz),
                a.w * b.w - Vector3.Dot(a.xyz, b.xyz));
        public static Vector3 operator *(Quaternion q, Vector3 v)
        {
            Vector3 twiceCross = 2f * Vector3.Cross(q.xyz, v);
            return v + q.w * twiceCross + Vector3.Cross(q.xyz, twiceCross);
        }
        public static float Angle(Quaternion a, Quaternion b)
        {
            float dot = MathF.Abs(a.w * b.w + Vector3.Dot(a.xyz, b.xyz));
            return dot > .999999f ? 0 : MathF.Acos(dot) * (360f / MathF.PI);
        }
    }

    public partial class Transform
    {
        public Quaternion rotation
        {
            get => relative && parent ? parent.rotation * localRotation : localRotation;
            // Unity stores a unit rotation. Without normalization, rounding
            // error compounds at each joint of a fully articulated hand.
            set => localRotation = (relative && parent ? Quaternion.Inverse(parent.rotation) * value : value).normalized;
        }
        public Vector3 forward => rotation * Vector3.forward;
        public T[] GetComponentsInChildren<T>(bool includeInactive) where T : Object
        {
            var found = new List<T>();
            void Visit(Transform node)
            {
                if (!node || node.gameObject?.destroyed == true) return;
                if (!includeInactive && node != this && node.gameObject?.activeSelf == false) return;
                T component = node.GetComponent<T>();
                if (component) found.Add(component);
                foreach (Transform child in node.children) Visit(child);
            }
            Visit(this);
            return found.ToArray();
        }
    }

    public class Rigidbody : Component
    {
        public bool isKinematic, detectCollisions = true;
        public Vector3 velocity, angularVelocity;
        public Vector3 position { get => transform.position; set => transform.position = value; }
        public Quaternion rotation { get => transform.rotation; set => transform.rotation = value; }
        public int moves, rotations, wakes;
        public bool throwOnMove;
        public void MovePosition(Vector3 value)
        {
            if (throwOnMove) throw new InvalidOperationException("Simulated MovePosition failure");
            position = value;
            ++moves;
        }
        public void MoveRotation(Quaternion value)
        {
            if (throwOnMove) throw new InvalidOperationException("Simulated MoveRotation failure");
            rotation = value;
            ++rotations;
        }
        public void WakeUp() => ++wakes;
    }

    public enum HumanBodyBones
    {
        Hips, Spine, Chest, UpperChest, Neck, Head, LeftUpperArm, RightUpperArm, LeftLowerArm, RightLowerArm,
        LeftUpperLeg, RightUpperLeg, LeftLowerLeg, RightLowerLeg
    }
    public partial class Animator
    {
        public bool isHuman = true, isInitialized = true;
        public readonly Dictionary<HumanBodyBones, Transform> bones = new();
        public Transform GetBoneTransform(HumanBodyBones bone) =>
            bones.TryGetValue(bone, out var transform) ? transform : null;
    }
}

public class RagdollManager : Component
{
    public Transform startBone;
    public List<Transform> rigidbodyToAddList = new();
    public bool ragdollized;
}
public partial class Creature { public RagdollManager ragdoll_manager; }
