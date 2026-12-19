using System.Collections.Generic;
using UnityEngine;

namespace Spectra
{
    /// <summary>
    /// Streams the world along the path (pooled): dense near props, big skyline landmarks, floating islands,
    /// light shafts and the occasional arch spanning the path. Keeps the ground plane under the rider.
    /// v2: when a sector changes the old world sinks into the ground and the new one rises out of it.
    /// </summary>
    public class EnvironmentDirector : MonoBehaviour
    {
        const float Ahead = 720f;
        const float Behind = 70f;
        const float GroundDepth = 38f;

        enum Anim { None, Grow, Sink }

        class Prop
        {
            public GameObject go;
            public GameObject prefab;
            public float s;
            public Vector3 basePos;
            public Vector3 baseScale;
            public Anim anim;
            public float t, delay, depth;
            public bool floating;
            public float phase;
        }

        readonly List<Prop> _live = new List<Prop>();
        readonly Dictionary<GameObject, Stack<GameObject>> _pool = new Dictionary<GameObject, Stack<GameObject>>();
        TrackPath _path;
        Transform _root;
        Transform _ground;
        Renderer _groundRenderer;
        SectorDefinition _def;
        System.Random _rng;
        float _nextS;
        float _groundY;
        bool _groundInit;
        float _growUntil = -1f;
        float _riderS;
        MaterialPropertyBlock _mpb;
        GameObject _beamPrefab;

        float Rand => (float)_rng.NextDouble();
        float Range(float a, float b) => Mathf.Lerp(a, b, Rand);

        public void Init(TrackPath path, Transform worldRoot, int seed, Material groundMaterial)
        {
            _path = path;
            _root = worldRoot;
            _rng = new System.Random(seed * 7 + 3);
            _mpb = new MaterialPropertyBlock();
            var g = GameObject.CreatePrimitive(PrimitiveType.Plane);
            g.name = "Ground";
            Destroy(g.GetComponent<Collider>());
            g.transform.SetParent(transform, false);
            g.transform.localScale = new Vector3(400f, 1f, 400f);   // 4 km
            _ground = g.transform;
            _groundRenderer = g.GetComponent<Renderer>();
            _groundRenderer.sharedMaterial = groundMaterial;
            _groundRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _beamPrefab = SpectraAssets.I ? SpectraAssets.I.lightBeamPrefab : null;
        }

        public void SetSector(SectorDefinition def, float fromS)
        {
            _def = def;
            _nextS = Mathf.Max(_nextS, fromS);
            if (def.groundMaterial) _groundRenderer.sharedMaterial = def.groundMaterial;
        }

        /// <summary>Recolour the props that are already standing (used for the menu / results).</summary>
        public void RestyleAll(SectorDefinition def)
        {
            foreach (var p in _live) Style(p.go, def);
        }

        /// <summary>
        /// The "world rebuild" moment at a sector border: everything standing sinks into the ground (closest first)
        /// and the new sector's architecture rises in a wave that runs away from the player.
        /// </summary>
        public void Transition(SectorDefinition def, float riderS)
        {
            _def = def;
            if (def.groundMaterial) _groundRenderer.sharedMaterial = def.groundMaterial;
            foreach (var p in _live)
            {
                if (p.anim == Anim.Sink) continue;
                p.anim = Anim.Sink;
                p.t = 0f;
                p.delay = Mathf.Clamp01((p.s - riderS) / 600f) * 1.2f + Rand * 0.2f;
                p.depth = Mathf.Max(30f, p.go.transform.localScale.y * 60f);
            }
            _nextS = riderS + 30f;
            _growUntil = Time.time + 2.5f;
        }

        float GroundAt(float s)
        {
            // altitude of the ground: path height smoothed over +-250 m
            float y = 0f;
            for (int i = -2; i <= 2; i++) y += _path.Position(Mathf.Max(0f, s + i * 125f)).y;
            return y / 5f - GroundDepth;
        }

        public void Tick(float riderS, Vector3 riderPos)
        {
            if (_path == null || _def == null) return;
            _riderS = riderS;
            float gy = GroundAt(riderS);
            if (!_groundInit) { _groundY = gy; _groundInit = true; }
            _groundY = Mathf.Lerp(_groundY, gy, 1f - Mathf.Exp(-Time.deltaTime * 0.5f));
            _ground.position = new Vector3(riderPos.x, _groundY, riderPos.z);

            int guard = 0;
            while (_nextS < riderS + Ahead && guard++ < 200) SpawnRow(_nextS);

            float dt = Time.deltaTime;
            float time = Time.time;
            for (int i = _live.Count - 1; i >= 0; i--)
            {
                var p = _live[i];
                if (p.s < riderS - Behind) { Recycle(p); _live.RemoveAt(i); continue; }
                if (p.anim == Anim.Grow)
                {
                    p.t += dt;
                    float k = Mathf.Clamp01((p.t - p.delay) / 1.3f);
                    float e = EaseOutBack(k);
                    p.go.transform.position = p.basePos + Vector3.down * (1f - e) * p.depth;
                    p.go.transform.localScale = p.baseScale * Mathf.Lerp(0.35f, 1f, e);
                    if (k >= 1f) { p.anim = Anim.None; p.go.transform.localScale = p.baseScale; }
                }
                else if (p.anim == Anim.Sink)
                {
                    p.t += dt;
                    float k = Mathf.Clamp01((p.t - p.delay) / 1.4f);
                    p.go.transform.position = p.basePos + Vector3.down * k * k * p.depth;
                    if (k >= 1f) { Recycle(p); _live.RemoveAt(i); continue; }
                }
                else if (p.floating)
                {
                    p.go.transform.position = p.basePos + Vector3.up * Mathf.Sin(time * 0.35f + p.phase) * 1.6f;
                }
            }
        }

        static float EaseOutBack(float x)
        {
            const float c1 = 1.4f, c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
        }

        // ------------------------------------------------------------------ spawning
        GameObject Pick(GameObject[] arr) => arr != null && arr.Length > 0 ? arr[_rng.Next(arr.Length)] : null;

        void SpawnRow(float s)
        {
            float dens = Mathf.Clamp(_def.density, 0.3f, 1.5f);
            _nextS = s + Range(13f, 22f) / dens;

            // occasional arch spanning the path
            if (_def.heroProps != null && _def.heroProps.Length > 0 && Rand < 0.035f)
            {
                var hero = Pick(_def.heroProps);
                bool spanning = hero.name.Contains("Arch");
                float side = spanning ? 0f : (Rand < 0.5f ? -1f : 1f) * Range(90f, 170f);
                Place(hero, s, side, spanning ? 1.6f : Range(0.9f, 1.4f), spanning, 0f);
            }

            // near: both sides, the biome kit mixed with the classic monoliths
            bool hasNear = _def.nearProps != null && _def.nearProps.Length > 0;
            for (int side = -1; side <= 1; side += 2)
            {
                if (Rand > 0.85f) continue;
                var prefab = hasNear && Rand < 0.8f ? Pick(_def.nearProps) : Pick(_def.props);
                if (prefab == null) continue;
                float dist = Mathf.Lerp(21f, 72f, Mathf.Pow(Rand, 1.4f));
                Place(prefab, s + Rand * 8f, side * dist, Range(0.75f, 1.35f), false, 0f);
            }

            // far skyline landmarks
            if (_def.farProps != null && _def.farProps.Length > 0 && Rand < 0.75f)
            {
                float side = Rand < 0.5f ? -1f : 1f;
                Place(Pick(_def.farProps), s + Rand * 10f, side * Range(80f, 240f), Range(1.2f, 2.4f), false, 0f);
            }

            // floating islands / shards
            if (_def.floatProps != null && _def.floatProps.Length > 0 && Rand < 0.3f)
            {
                float side = Rand < 0.5f ? -1f : 1f;
                Place(Pick(_def.floatProps), s, side * Range(28f, 130f), Range(0.7f, 1.5f), false, Range(18f, 70f));
            }

            // free-standing shafts of light on the horizon
            if (_beamPrefab != null && Rand < 0.12f)
            {
                float side = Rand < 0.5f ? -1f : 1f;
                Place(_beamPrefab, s, side * Range(120f, 320f), Range(1f, 2.2f), false, 0f);
            }
        }

        void Place(GameObject prefab, float s, float lateral, float scale, bool spanning, float hover)
        {
            if (prefab == null) return;
            var pose = _path.Pose(s);
            var right = pose.rotation * Vector3.right;
            var fwd = pose.rotation * Vector3.forward;
            fwd.y = 0;
            fwd.Normalize();
            var pos = pose.position + right * lateral;
            float ground = GroundAt(s) - 4f;
            bool floating = hover > 0f;
            pos.y = floating ? pose.position.y + hover : ground;
            var go = Get(prefab);
            go.transform.SetPositionAndRotation(pos,
                spanning ? Quaternion.LookRotation(fwd, Vector3.up) : Quaternion.Euler(0f, Rand * 360f, 0f));
            Vector3 sc;
            if (spanning)
            {
                float h = Mathf.Max(scale, (pose.position.y - ground + 14f) / 24f);   // 26 m opening clears the ring
                float w = Mathf.Max(scale, h * 0.8f);
                sc = new Vector3(w, h, w);
            }
            else sc = Vector3.one * scale;
            go.transform.localScale = sc;
            Style(go, _def);
            var p = new Prop
            {
                go = go, prefab = prefab, s = s, basePos = pos, baseScale = sc, floating = floating,
                phase = Rand * 6.28f, depth = Mathf.Max(30f, scale * 50f),
            };
            if (Time.time < _growUntil && s - _riderS < 650f)
            {
                p.anim = Anim.Grow;
                p.delay = Mathf.Clamp01((s - _riderS) / 650f) * 1.6f + Rand * 0.25f;
                go.transform.position = pos + Vector3.down * p.depth;
            }
            _live.Add(p);
        }

        void Style(GameObject go, SectorDefinition def)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                var mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    var n = mats[i] ? mats[i].name : "";
                    Material want = null;
                    if (n.StartsWith("M_Body") || n.StartsWith("Body_")) want = def.bodyMaterial;
                    else if (n.StartsWith("M_Rock") || n.StartsWith("Rock_")) want = def.rockMaterial;
                    else if (n.StartsWith("M_Leaf") || n.StartsWith("Leaf_")) want = def.leafMaterial;
                    if (want != null && mats[i] != want) { mats[i] = want; changed = true; }
                    if (n.StartsWith("M_Glow"))
                    {
                        _mpb.Clear();
                        _mpb.SetColor("_Color", def.architectureGlow * 3f);
                        r.SetPropertyBlock(_mpb, i);
                    }
                    else if (n.StartsWith("M_Beam"))
                    {
                        _mpb.Clear();
                        _mpb.SetColor("_Color", def.beamColor);
                        r.SetPropertyBlock(_mpb, i);
                    }
                }
                if (changed) r.sharedMaterials = mats;
            }
        }

        GameObject Get(GameObject prefab)
        {
            if (_pool.TryGetValue(prefab, out var st) && st.Count > 0)
            {
                var g = st.Pop();
                g.SetActive(true);
                return g;
            }
            return Create(prefab);
        }

        GameObject Create(GameObject prefab)
        {
            var go = Instantiate(prefab, _root, false);
            foreach (var c in go.GetComponentsInChildren<Collider>()) Destroy(c);
            var anim = go.GetComponentInChildren<Animation>();
            if (anim && anim.clip) { anim.clip.wrapMode = WrapMode.Loop; anim.Play(); }
            Spinner.AttachByName(go.transform);
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                // light shafts and emissive bits never cast shadows; small props skip shadows too (VR budget)
                bool beam = false;
                foreach (var m in r.sharedMaterials) if (m && (m.name.StartsWith("M_Beam") || m.name.StartsWith("FX_"))) beam = true;
                if (beam) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            }
            return go;
        }

        void Recycle(Prop p)
        {
            p.go.SetActive(false);
            if (!_pool.TryGetValue(p.prefab, out var st)) _pool[p.prefab] = st = new Stack<GameObject>();
            st.Push(p.go);
        }

        /// <summary>
        /// Instantiate every prop of every world up front (inactive, in the pools), so a sector change never
        /// hitches in VR because of a first-time Instantiate.
        /// </summary>
        public void Prewarm(IEnumerable<SectorDefinition> worlds, int perPrefab = 3)
        {
            var seen = new HashSet<GameObject>();
            void Add(GameObject[] arr)
            {
                if (arr == null) return;
                foreach (var p in arr) if (p != null) seen.Add(p);
            }
            foreach (var w in worlds)
            {
                if (w == null) continue;
                Add(w.props); Add(w.heroProps); Add(w.nearProps); Add(w.farProps); Add(w.floatProps);
            }
            if (_beamPrefab) seen.Add(_beamPrefab);
            foreach (var prefab in seen)
            {
                if (!_pool.TryGetValue(prefab, out var st)) _pool[prefab] = st = new Stack<GameObject>();
                while (st.Count < perPrefab)
                {
                    var go = Create(prefab);
                    go.SetActive(false);
                    st.Push(go);
                }
            }
        }

        public void ClearAll()
        {
            foreach (var p in _live) Recycle(p);
            _live.Clear();
        }

        public void ResetCursor(float s)
        {
            _nextS = s;
        }
    }
}
