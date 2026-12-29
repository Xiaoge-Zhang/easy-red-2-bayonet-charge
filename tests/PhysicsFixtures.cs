// Test doubles for the exact game and IL2CPP calls made by TipSweep.
using System;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    public class Il2CppReferenceArray<T> where T : class
    {
        private readonly T[] items;
        public Il2CppReferenceArray(long size) => items = new T[size];
        public int Length => items.Length;
        public T this[int index] { get => items[index]; set => items[index] = value; }
    }

    public class Il2CppStructArray<T> where T : struct
    {
        private readonly T[] items;
        public Il2CppStructArray(long size) => items = new T[size];
        public int Length => items.Length;
        public T this[int index] { get => items[index]; set => items[index] = value; }
    }
}

namespace UnityEngine
{
    public partial class Object
    {
        private static int next;
        private readonly int id = ++next;
        public int GetInstanceID() => id;
        public bool destroyed;
        public static implicit operator bool(Object o) => o != null && !o.destroyed;
        public T TryCast<T>() where T : class => this as T;
    }

    public partial class Component : Object { public Transform transform = new(); }

    public partial class Transform : Object
    {
        public Transform parent;
        public Vector3 position;
        public bool IsChildOf(Transform other)
        {
            for (var node = this; node; node = node.parent)
                if (node == other) return true;
            return false;
        }
    }

    public partial struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 zero => default;
        public static Vector3 forward => new(0, 0, 1);
        public static Vector3 up => new(0, 1, 0);
        public static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public float sqrMagnitude => Dot(this, this);
        public float magnitude => (float)Math.Sqrt(sqrMagnitude);
        public Vector3 normalized => magnitude > .00001f ? this / magnitude : default;
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x+b.x, a.y+b.y, a.z+b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.x-b.x, a.y-b.y, a.z-b.z);
        public static Vector3 operator *(Vector3 a, float b) => new(a.x*b, a.y*b, a.z*b);
        public static Vector3 operator *(float a, Vector3 b) => b * a;
        public static Vector3 operator /(Vector3 a, float b) => new(a.x/b, a.y/b, a.z/b);
    }

    public partial class Collider : Component
    {
        public float radius;
        public bool isTrigger;
        public BodyPart part;
        public Soldier parentUnit;
        public T GetComponent<T>() where T : class => part as T;
        public T GetComponentInParent<T>() where T : class => parentUnit as T;
        public Vector3 ClosestPoint(Vector3 p)
        {
            var offset = p - transform.position;
            return offset.sqrMagnitude <= radius * radius ? p : transform.position + offset.normalized * radius;
        }
    }

    public partial class CharacterController : Collider { }
    public enum QueryTriggerInteraction { UseGlobal, Ignore, Collide }
    public struct RaycastHit { public Collider collider; public float distance; public Vector3 point; }

    // Small analytic sphere world. Return hits in insertion order, skip initial
    // overlaps on casts and leave unused result slots dirty, like a real buffer.
    public static partial class Physics
    {
        public static Collider[] world = Array.Empty<Collider>();
        public static int OverlapSphereNonAlloc(Vector3 p, float radius, Il2CppReferenceArray<Collider> buffer,
            int mask, QueryTriggerInteraction triggers)
        {
            int n = 0;
            foreach (var c in world)
            {
                if (!c || (c.isTrigger && triggers != QueryTriggerInteraction.Collide)) continue;
                float r = c.radius + radius;
                if ((c.transform.position - p).sqrMagnitude > r * r) continue;
                buffer[n++] = c;
                if (n == buffer.Length) break;
            }
            return n;
        }

        public static int SphereCastNonAlloc(Vector3 start, float radius, Vector3 direction,
            Il2CppStructArray<RaycastHit> buffer, float length, int mask, QueryTriggerInteraction triggers)
        {
            if (Math.Abs(direction.sqrMagnitude - 1f) > .0001f || length <= 0)
                throw new InvalidOperationException("Invalid cast direction or length.");
            int n = 0;
            foreach (var c in world)
            {
                if (!c || (c.isTrigger && triggers != QueryTriggerInteraction.Collide)) continue;
                var delta = c.transform.position - start;
                var projection = Vector3.Dot(delta, direction);
                float r = c.radius + radius;
                float d = delta.sqrMagnitude - r * r;
                float disc = projection * projection - d;
                if (d <= 0 || disc < 0 || projection < 0) continue;
                float t = projection - (float)Math.Sqrt(disc);
                if (t > length) continue;
                buffer[n++] = new RaycastHit { collider = c, distance = t, point = c.ClosestPoint(start + direction * t) };
                if (n == buffer.Length) break;
            }
            return n;
        }

        public static int RaycastNonAlloc(Vector3 origin, Vector3 direction, Il2CppStructArray<RaycastHit> buffer,
            float length, int mask, QueryTriggerInteraction triggers) =>
            SphereCastNonAlloc(origin, 0f, direction, buffer, length, mask, triggers);
    }
}

public partial class Creature : Component { public bool IsAlive = true, IsDead, IsInvincible; }
public partial class Soldier : Creature
{
    public string faction = "A";
    public bool surrendered;
    public bool HasSurrended() => surrendered;
}
public class Target : Soldier { }
public class BodyPart : Component { public Creature unit; public Creature GetUnit() => unit; }
public static partial class ResourcesManager
{
    public static bool IsUnknown(string faction) => faction == "Unknown";
    public static bool IsCivilian(string faction) => faction == "Civilian";
    public static bool IsEnemyFaction(string a, string b) => a[0] != b[0];
}
