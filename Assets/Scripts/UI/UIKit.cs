using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Spectra
{
    /// <summary>Helpers to build the holographic glass UI in code (world-space canvases for VR and desktop).</summary>
    public static class UIKit
    {
        public static readonly Color Ink = new Color(0.93f, 0.95f, 1f, 1f);
        public static readonly Color InkDim = new Color(0.77f, 0.81f, 0.9f, 1f);
        public static readonly Color Glass = new Color(0.038f, 0.049f, 0.105f, 1f);
        public static readonly Color GlassLight = new Color(0.12f, 0.15f, 0.22f, 0.55f);
        public static readonly Color Edge = new Color(0.57f, 0.70f, 1f, 0.28f);
        public static readonly Color Accent = new Color(1f, 0.69f, 0.34f, 1f);

        static Sprite _rounded, _outline, _circle, _ring, _glow, _bar;

        public static Sprite Rounded => _rounded ? _rounded : (_rounded = MakeRounded(64, 9, false));
        public static Sprite Outline => _outline ? _outline : (_outline = MakeRounded(64, 9, true));
        public static Sprite Circle => _circle ? _circle : (_circle = MakeCircle(128, 0f));
        public static Sprite RingSprite => _ring ? _ring : (_ring = MakeCircle(128, 0.78f));
        public static Sprite Glow => _glow ? _glow : (_glow = MakeGlow(128));
        public static Sprite Bar => _bar ? _bar : (_bar = MakeRounded(32, 8, false));

        // ------------------------------------------------------------------ sprite generation
        static Sprite MakeRounded(int size, int radius, bool outlineOnly)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(0, Mathf.Max(radius - x - 0.5f, x + 0.5f - (size - radius)));
                float dy = Mathf.Max(0, Mathf.Max(radius - y - 0.5f, y + 0.5f - (size - radius)));
                float d = Mathf.Sqrt(dx * dx + dy * dy) - radius;          // <0 inside
                float a = Mathf.Clamp01(0.5f - d);
                if (outlineOnly) a *= Mathf.Clamp01(d + 2.5f);             // 2 px border
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                new Vector4(radius + 2, radius + 2, radius + 2, radius + 2));
        }

        static Sprite MakeCircle(int size, float inner)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[size * size];
            float r = size * 0.5f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                float a = Mathf.Clamp01(r - 1f - d);
                if (inner > 0) a *= Mathf.Clamp01(d - r * inner);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        static Sprite MakeGlow(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[size * size];
            float r = size * 0.5f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r)) / r;
                float a = Mathf.Pow(Mathf.Clamp01(1f - d), 2.2f);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        // ------------------------------------------------------------------ builders
        public static Canvas WorldCanvas(string name, Transform parent, Vector2 size, float metresPerPixel = 0.001f)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var c = go.AddComponent<Canvas>();
            c.renderMode = RenderMode.WorldSpace;
            c.sortingOrder = name=="MainScreen" ? 50 : name=="HUD" ? 40 : 60;
            go.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 4f;
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = size;
            rt.localScale = Vector3.one * metresPerPixel;
            return c;
        }

        public static RectTransform Rect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
            return rt;
        }

        /// <summary>Rect anchored at a point (pivot centre) with a fixed size.</summary>
        public static RectTransform Box(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, Vector2? pivot = null)
        {
            var rt = Rect(name, parent, anchor, anchor, Vector2.zero, Vector2.zero);
            rt.pivot = pivot ?? new Vector2(0.5f, 0.5f);
            rt.sizeDelta = size;
            rt.anchoredPosition = pos;
            return rt;
        }

        public static RectTransform Stretch(string name, Transform parent, float inset = 0f) =>
            Rect(name, parent, Vector2.zero, Vector2.one, new Vector2(inset, inset), new Vector2(-inset, -inset));

        public static Image Image(Transform parent, Sprite sprite, Color color, string name = "Img")
        {
            var rt = Stretch(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.type = sprite && sprite.border != Vector4.zero ? UnityEngine.UI.Image.Type.Sliced : UnityEngine.UI.Image.Type.Simple;
            img.raycastTarget = false;
            return img;
        }

        /// <summary>Glass panel: dark translucent fill, thin bright outline, soft outer glow.</summary>
        public static RectTransform Panel(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, float glow = 0.25f)
        {
            var rt = Box(name, parent, anchor, pos, size);
            Image(rt, Rounded, Glass, "Fill");
            Image(rt, Outline, Edge, "Edge");
            if (size.x >= 800 && size.y >= 400)
            {
                var edge = Box("Marker",rt,new Vector2(0,1),new Vector2(84,-3),new Vector2(110,6));
                Image(edge,null,Accent);
                for(int k=0;k<7;k++)
                {
                    var dash=Box("Band",rt,Vector2.one,new Vector2(-48-22*(6-k),-44),new Vector2(13,30));
                    dash.localRotation=Quaternion.Euler(0,0,-23);
                    Image(dash,null,Spectrum.Get(k+1));
                }
            }
            return rt;
        }

        public static TextMeshProUGUI Text(Transform parent, string text, float size, TMP_FontAsset font, Color color,
            TextAlignmentOptions align = TextAlignmentOptions.Center, string name = "Text")
        {
            var rt = Stretch(name, parent);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            t.font = font;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.raycastTarget = false;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.richText = true;
            return t;
        }

        /// <summary>Seven-segment spectral strip used as decoration and gear indicator.</summary>
        public static Image[] SpectrumStrip(Transform parent, float gap = 6f)
        {
            var row = Stretch("Spectrum", parent);
            var cells = new Image[Spectrum.Count];
            for (int i = 0; i < Spectrum.Count; i++)
            {
                float a0 = i / (float)Spectrum.Count, a1 = (i + 1) / (float)Spectrum.Count;
                var cell = Rect("C" + (i + 1), row, new Vector2(a0, 0), new Vector2(a1, 1), new Vector2(gap * 0.5f, 0), new Vector2(-gap * 0.5f, 0));
                var img = cell.gameObject.AddComponent<Image>();
                img.sprite = Bar;
                img.type = UnityEngine.UI.Image.Type.Sliced;
                img.color = Spectrum.Get(i + 1);
                img.raycastTarget = false;
                cells[i] = img;
            }
            return cells;
        }

        public static string Dot(int color, string glyph = "") =>
            color < 1 ? $"<color=#FFFFFF>{glyph}</color>" : $"<color=#{Spectrum.Hex(color)}>{(glyph.Length==0 ? color.ToString() : glyph)}</color>";
    }

    // A continuous bundle of spectral filaments, generated once for the world-space canvas.
    public sealed class SpectralOrbit : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            const int steps=224, strands=40;
            for(int j=0;j<strands;j++)
            {
                float v=j/(float)(strands-1);
                for(int i=0;i<=steps;i++)
                {
                    float a=i*2f*Mathf.PI/steps;
                    Vector2 p=Curve(a,v);
                    Vector2 d=(Curve(a+0.001f,v)-p).normalized;
                    var side=new Vector2(-d.y,d.x)*(j%6==0 ? 2.8f : 1.65f);
                    float l=0.5f+0.5f*Mathf.Sin(a*3.0f+v*2f);
                    var c=Color.HSVToRGB(Mathf.Repeat(0.99f+v*0.64f+0.14f*Mathf.Sin(a+1.3f),1f),0.79f-0.29f*l,1f);
                    c.a=0.51f+0.48f*l;
                    int k=vh.currentVertCount;
                    vh.AddVert(p-side,c,Vector2.zero);
                    vh.AddVert(p+side,c,Vector2.zero);
                    if(i==0) continue;
                    vh.AddTriangle(k-2,k-1,k);
                    vh.AddTriangle(k,k-1,k+1);
                }
            }
        }
        static Vector2 Curve(float a,float v)
        {
            float b=a*3f+v*3.5f, r=214f+74f*Mathf.Cos(b)+24f*v;
            float x=r*Mathf.Cos(a*2f), y=r*Mathf.Sin(a*2f);
            return new Vector2(x+0.18f*y,0.73f*y-0.22f*x+88f*Mathf.Sin(b));
        }
    }
}
