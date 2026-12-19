using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Kinesis.UI
{
    /// <summary>
    /// Procedural 9-slice SDF rounded UI sprites, OFL typography loader, and MIT Lucide icon cache.
    /// Guarantees crisp vector-like UI scaling across 720p, 1080p, and 1440p with zero asset bloat.
    /// </summary>
    public static class UIStyleKit
    {
        // Opt-in menu styles. Never change the shared HUD sprites or fonts here.
        public static class Mineral
        {
            public static readonly Color32 Ground = new Color32(18, 26, 29, 255);
            public static readonly Color32 Surface = new Color32(27, 39, 43, 255);
            public static readonly Color32 Hover = new Color32(38, 56, 61, 255);
            public static readonly Color32 Pressed = new Color32(48, 69, 74, 255);
            public static readonly Color32 Divider = new Color32(58, 76, 81, 255);
            public static readonly Color32 Edge = new Color32(133, 155, 159, 255);
            public static readonly Color32 Ink = new Color32(238, 242, 237, 255);
            public static readonly Color32 Quiet = new Color32(164, 181, 183, 255);
            public static readonly Color32 Focus = new Color32(178, 245, 236, 255);
            public static readonly Color32 Action = new Color32(115, 224, 204, 255);
            public static readonly Color32 Selection = new Color32(29, 61, 61, 255);
            public static readonly Color32 Warning = new Color32(255, 208, 137, 255);
            public static readonly Color32 Error = new Color32(255, 170, 162, 255);
            public static readonly Color32 Danger = new Color32(255, 152, 142, 255);

            public const int Grid = 4, Gap = 24, Margin = 96;
            public enum Type { Note = 16, Body = 20, Section = 28, Number = 40, Title = 48 }
            public enum ActionKind { Secondary, Primary, Choice, Destructive }
            public enum State { Default, Hover, Pressed, Focused, Selected, Disabled, Invalid, Pending, Applied, Cancelled, Reverted }

            private static Sprite _face, _edge;
            [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
            private static void Reset() { _face = _edge = null; }
            public static Sprite Face => _face ? _face : (_face = CreateRoundedSprite(24, 5, 0, false));
            public static Sprite Outline => _edge ? _edge : (_edge = CreateRoundedSprite(24, 5, 1, false));

            public static Color Tone(State state)
            {
                switch (state)
                {
                    case State.Disabled: case State.Cancelled: return Quiet;
                    case State.Pending: case State.Reverted: return Warning;
                    case State.Invalid: return Error;
                    case State.Selected: case State.Applied: return Action;
                    case State.Focused: return Focus;
                    default: return Ink;
                }
            }
        }


        private static Sprite _cardSprite;
        private static Sprite _pillSprite;
        private static Sprite _borderSprite;
        private static Sprite _pillBorderSprite;
        private static Sprite _shadowSprite;

        private static Font _displayFont;
        private static Font _semiBoldFont;
        private static Font _bodyFont;
        private static readonly Dictionary<string, Texture2D> _iconCache = new Dictionary<string, Texture2D>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticCache()
        {
            _cardSprite = null;
            _pillSprite = null;
            _borderSprite = null;
            _pillBorderSprite = null;
            _shadowSprite = null;
            _displayFont = null;
            _semiBoldFont = null;
            _bodyFont = null;
            _iconCache.Clear();
        }

        public static bool HasCustomDisplayFont => Resources.Load<Font>("Fonts/Rajdhani-Bold") != null;
        public static bool HasCustomSemiBoldFont => Resources.Load<Font>("Fonts/Barlow-SemiBold") != null;
        public static bool HasCustomBodyFont => Resources.Load<Font>("Fonts/Barlow-Regular") != null;

        public static Font DisplayFont
        {
            get
            {
                if (_displayFont == null)
                    _displayFont = Resources.Load<Font>("Fonts/Rajdhani-Bold")
                                ?? Resources.Load<Font>("Fonts/Barlow-SemiBold")
                                ?? Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial" }, 24)
                                ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                return _displayFont;
            }
        }

        public static Font SemiBoldFont
        {
            get
            {
                if (_semiBoldFont == null)
                    _semiBoldFont = Resources.Load<Font>("Fonts/Barlow-SemiBold")
                                 ?? Resources.Load<Font>("Fonts/Barlow-Regular")
                                 ?? Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial" }, 20)
                                 ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                return _semiBoldFont;
            }
        }

        public static Font BodyFont
        {
            get
            {
                if (_bodyFont == null)
                    _bodyFont = Resources.Load<Font>("Fonts/Barlow-Regular")
                             ?? Resources.Load<Font>("Fonts/Barlow-SemiBold")
                             ?? Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial" }, 20)
                             ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                return _bodyFont;
            }
        }

        public static Sprite CardSprite => _cardSprite ?? (_cardSprite = CreateRoundedSprite(64, 14f, 0f, false));
        public static Sprite PillSprite => _pillSprite ?? (_pillSprite = CreateRoundedSprite(64, 28f, 0f, false));
        public static Sprite BorderSprite => _borderSprite ?? (_borderSprite = CreateRoundedSprite(64, 14f, 1.8f, false));
        public static Sprite PillBorderSprite => _pillBorderSprite ?? (_pillBorderSprite = CreateRoundedSprite(64, 28f, 1.8f, false));
        public static Sprite ShadowSprite => _shadowSprite ?? (_shadowSprite = CreateRoundedSprite(64, 16f, 0f, true));

        public static Texture2D LoadIcon(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_iconCache.TryGetValue(name, out Texture2D cached) && cached != null) return cached;
            Texture2D tex = Resources.Load<Texture2D>("Textures/Icons/" + name);
            if (tex != null) _iconCache[name] = tex;
            return tex;
        }

        public static void ApplyRoundedStyle(Image img, bool pill = false)
        {
            if (img == null) return;
            img.sprite = pill ? PillSprite : CardSprite;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 1f;
        }

        public static Image AddBorderOverlay(Transform parent, Color col, bool pill = false)
        {
            var go = new GameObject("Border");
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            var img = go.AddComponent<Image>();
            img.sprite = pill ? PillBorderSprite : BorderSprite;
            img.type = Image.Type.Sliced;
            img.color = col;
            img.raycastTarget = false;
            return img;
        }

        public static Image AddLeftAccentBar(Transform parent, Color col, float width = 3.5f)
        {
            var go = new GameObject("AccentBar");
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0.24f);
            rt.anchorMax = new Vector2(0f, 0.76f);
            rt.offsetMin = new Vector2(9f, 0f);
            rt.offsetMax = new Vector2(9f + width, 0f);
            var img = go.AddComponent<Image>();
            img.sprite = PillSprite;
            img.type = Image.Type.Sliced;
            img.color = col;
            img.raycastTarget = false;
            return img;
        }

        public static RawImage AddButtonIcon(Transform btnTransform, string iconName, Color tint, float size = 20f, float anchorX = 0.12f)
        {
            Texture2D tex = LoadIcon(iconName);
            if (tex == null) return null;
            var go = new GameObject("Icon_" + iconName);
            go.transform.SetParent(btnTransform, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(anchorX, 0.5f);
            rt.sizeDelta = new Vector2(size, size);
            var raw = go.AddComponent<RawImage>();
            raw.texture = tex;
            raw.color = tint;
            raw.raycastTarget = false;
            return raw;
        }

        private static Sprite CreateRoundedSprite(int size, float radius, float strokeOnlyWidth, bool softShadow)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            var pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            float inset = softShadow ? 6.0f : 1.0f;
            float r = Mathf.Min(radius, half - inset - 1f);
            float boxHalf = half - inset - r;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Max(Mathf.Abs(x - half) - boxHalf, 0f);
                    float dy = Mathf.Max(Mathf.Abs(y - half) - boxHalf, 0f);
                    float sdf = Mathf.Sqrt(dx * dx + dy * dy) - r;

                    float alpha;
                    if (softShadow)
                    {
                        alpha = Mathf.Clamp01(1f - (sdf + 2f) / 7f);
                        alpha = alpha * alpha * 0.48f;
                    }
                    else if (strokeOnlyWidth > 0.01f)
                    {
                        float outer = Mathf.Clamp01(0.7f - sdf);
                        float inner = Mathf.Clamp01(0.7f - (sdf + strokeOnlyWidth));
                        alpha = Mathf.Clamp01(outer - inner);
                    }
                    else
                    {
                        alpha = Mathf.Clamp01(0.75f - sdf);
                    }

                    byte a = (byte)Mathf.RoundToInt(alpha * 255f);
                    pixels[y * size + x] = new Color32(255, 255, 255, a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            int b = Mathf.RoundToInt(radius + inset + 2f);
            b = Mathf.Clamp(b, 8, size / 2 - 2);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(b, b, b, b));
        }
    }
}
