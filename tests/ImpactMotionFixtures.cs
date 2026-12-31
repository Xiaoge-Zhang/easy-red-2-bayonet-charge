using System;
using UnityEngine;

namespace UnityEngine
{
    [Flags] public enum CollisionFlags { None = 0, Sides = 1 }

    public partial class CharacterController
    {
        public bool wall;
        public int requests;
        public Vector3 total;
        public CollisionFlags Move(Vector3 displacement)
        {
            ++requests;
            if (wall) return CollisionFlags.Sides;
            total += displacement;
            transform.position += displacement;
            return CollisionFlags.None;
        }
    }
}

namespace Il2CppSystem
{
    public sealed class Action<T, U>
    {
        public System.Action<T, U> Callback;
        public static implicit operator Action<T, U>(System.Action<T, U> fn) => new() { Callback = fn };
        public static implicit operator System.Action<T, U>(Action<T, U> action) => action.Callback;
    }
}

namespace UnityEngine.Rendering
{
    public struct ScriptableRenderContext { }
    public static class RenderPipelineManager
    {
        private static event Action<ScriptableRenderContext, Camera> begin, end;
        public static int Subscribers => (begin?.GetInvocationList().Length ?? 0) + (end?.GetInvocationList().Length ?? 0);
        public static bool failBegin;
        public static event Action<ScriptableRenderContext, Camera> beginCameraRendering
        {
            add
            {
                if (failBegin) throw new InvalidOperationException("Unavailable render event");
                begin += value;
            }
            remove => begin -= value;
        }
        public static event Action<ScriptableRenderContext, Camera> endCameraRendering
        {
            add => end += value;
            remove => end -= value;
        }
        public static void Begin(Camera camera) => begin?.Invoke(default, camera);
        public static void End(Camera camera) => end?.Invoke(default, camera);
    }
}
