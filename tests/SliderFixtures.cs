using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

// Simulate the native page hierarchy and callback lifetime for offline tests.
namespace UnityEngine
{
    public partial struct Vector2
    {
        public Vector2(float x, float y) { this.x = x; this.y = y; }
        public static Vector2 one => new(1, 1);
    }
    public static class Mathf
    {
        public static bool Approximately(float a, float b) => Math.Abs(a - b) < .0001f;
    }
    public enum TextAnchor { MiddleCenter }
    public struct Color { public static Color white => new(); }
    public class Font : Object { }
    public partial class Component { public GameObject gameObject => transform.gameObject; }
    public partial class Transform
    {
        private readonly List<Transform> children = new();
        public GameObject gameObject;
        public string name => gameObject.name;
        public int childCount => children.Count;
        public Transform GetChild(int index) => children[index];
        public T GetComponent<T>() where T : Object => gameObject.GetComponent<T>();
        public void SetParent(Transform target, bool worldPositionStays)
        {
            parent?.children.Remove(this);
            parent = target;
            target?.children.Add(this);
        }
    }
    public class RectTransform : Transform
    {
        public Vector2 sizeDelta, anchoredPosition, anchorMin, anchorMax, pivot;
    }
    public partial class GameObject
    {
        private readonly List<Object> components = new();
        public Transform transform;
        public string name;
        public int layer;
        public bool activeSelf = true;
        public bool activeInHierarchy => !destroyed && activeSelf &&
            (!transform.parent || transform.parent.gameObject.activeInHierarchy);
        public void SetActive(bool active) => activeSelf = active;
        public T GetComponent<T>() where T : Object
        {
            if (transform is T rect) return rect;
            foreach (var component in components)
                if (component && component is T match) return match;
            return null;
        }
        public T GetComponentInChildren<T>(bool includeInactive) where T : Object
        {
            if (destroyed || (!includeInactive && !activeInHierarchy)) return null;
            var found = GetComponent<T>();
            for (int i = 0; !found && i < transform.childCount; ++i)
                found = transform.GetChild(i).gameObject.GetComponentInChildren<T>(includeInactive);
            return found;
        }
    }
}

namespace UnityEngine.Events
{
    public sealed class UnityAction<T>
    {
        private readonly Action<T> fn;
        public UnityAction(Action<T> fn) => this.fn = fn;
        public static implicit operator UnityAction<T>(Action<T> fn) => new(fn);
        public void Invoke(T value) => fn(value);
    }
}

namespace UnityEngine.UI
{
    public class Text : Component
    {
        public string text;
        public Font font = new();
        public int fontSize = 7, resizeTextMinSize = 7, resizeTextMaxSize = 19;
        public bool raycastTarget = true, resizeTextForBestFit = true;
        public TextAnchor alignment;
        public Color color;
    }
    public class Slider : Component
    {
        public sealed class SliderEvent
        {
            public readonly List<UnityAction<float>> events = new();
            public void AddListener(UnityAction<float> fn) => events.Add(fn);
            public void RemoveListener(UnityAction<float> fn) => events.Remove(fn);
            public void Invoke(float v) { foreach (var fn in events.ToArray()) fn.Invoke(v); }
        }
        public SliderEvent onValueChanged = new();
        public float minValue, maxValue = 1;
        public bool wholeNumbers;
        private float raw;
        public float value
        {
            get => raw;
            set
            {
                float before = raw;
                SetValueWithoutNotify(value);
                if (raw != before) onValueChanged.Invoke(raw);
            }
        }
        public void SetValueWithoutNotify(float v)
        {
            raw = Math.Clamp(v, minValue, maxValue);
            if (wholeNumbers) raw = MathF.Round(raw);
        }
    }
}

public class SettingsGUI_V2 : Component
{
    public static SettingsGUI_V2 instance;
    public static int currentOpenedMenu;
    public bool isActiveAndEnabled = true;
    public Transform contentPage;
    public object fillingRoutine;
    public void Update() { }
    public void ClearContentPage() { }
}

namespace Corvostudio.SettingsData
{
    public enum SettingsPage { settings, gameplay, graphic, controls }
    public class SettingSlider
    {
        public static int creates, stockEvent, failAt = -1;
        public static string fail = "";
        public static bool reverseFields;
        public Text label, text;
        private readonly Il2CppSystem.Action<Text> caption;
        private readonly UnityAction<float> changed;
        private readonly float initial, min, max;
        private readonly bool whole;
        public SettingSlider(Il2CppSystem.Action<Text> caption, float initial, UnityAction<float> changed,
            float min, float max, string format, float multiplier, bool whole)
        {
            this.caption = caption; this.changed = changed; this.initial = initial;
            this.min = min; this.max = max; this.whole = whole;
        }
        private static GameObject Child(string name, Transform parent)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            return obj;
        }
        public float Create(Transform parent, float y)
        {
            ++creates;
            string fault = failAt == -1 || failAt == creates ? fail : "";
            if (fault == "throw") throw new InvalidOperationException("Native slider unavailable");
            if (fault == "empty") return y - 28;
            var row = Child("Settings_Slider(Clone)", parent).GetComponent<RectTransform>();
            row.anchoredPosition = new(0, y - 11.5f);
            label = Child("Label", row).AddComponent<Text>();
            text = Child("Value", row).AddComponent<Text>();
            text.text = initial.ToString();
            caption.Invoke(label);
            if (reverseFields) (text, label) = (label, text);
            if (fault == "partial") throw new InvalidOperationException("Native slider interrupted");
            if (fault != "missing")
            {
                var slider = Child("Slider", row).AddComponent<Slider>();
                slider.minValue = min; slider.maxValue = max; slider.wholeNumbers = whole;
                slider.SetValueWithoutNotify(initial);
                slider.onValueChanged.AddListener(new UnityAction<float>(v => { ++stockEvent; changed?.Invoke(v); }));
            }
            return fault == "nan" ? float.NaN : fault == "constant" ? y : y - 28;
        }
    }
}
