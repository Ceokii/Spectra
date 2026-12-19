using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Spectra
{
    /// <summary>
    /// One ring-shaped gate: 12 slots (wall or coloured aperture) on a rotor, a hub with the hint hologram and an outer rim.
    /// Built from the Blender kit, pooled and re-configured by <see cref="GateField"/>.
    /// </summary>
    public class Gate : MonoBehaviour
    {
        class Piece
        {
            public Transform t;
            public MeshRenderer renderer;
            public int glowIndex = -1;
            public int bodyIndex = -1;
            public bool aperture;
            public int color;
            public Material[] mats;
        }

        public GateSpec Spec { get; private set; }
        public bool Resolved { get; private set; }
        public float SpawnTime { get; set; }
        /// <summary>v2 help: the correct aperture pulses brightly while true.</summary>
        public bool Assist { get; set; }
        bool _assistShown;

        readonly Piece[] _slots = new Piece[GateGenerator.Slots];
        readonly Piece[] _apertureSlots = new Piece[GateGenerator.Slots];
        Piece _hub, _rim;
        Transform _rotor, _hint, _pulse;
        MeshRenderer _pulseRenderer;
        MaterialPropertyBlock _mpb;
        readonly List<MeshRenderer> _hintRenderers = new List<MeshRenderer>();
        TextMeshPro _hintText;
        float _flash, _pulseT = -1f, _crashT = -1f, _wrongT = -1f;
        int _flashSlot = -1;
        Material _body;
        Color _neutralGlow = new Color(1f, 0.9f, 0.75f) * 2f;
        float _hintFade = 1f;

        public float RotationAt(float time) => Spec == null ? 0f : Spec.rotation0 + Spec.rotationSpeed * time;

        // ------------------------------------------------------------------ build (once per pooled instance)
        public void Build(SpectraAssets a)
        {
            _mpb = new MaterialPropertyBlock();
            _rotor = new GameObject("Rotor").transform;
            _rotor.SetParent(transform, false);
            for (int k = 0; k < GateGenerator.Slots; k++)
            {
                _slots[k] = MakePiece(a.gateSectorPrefab, _rotor, k, false);
                _apertureSlots[k] = MakePiece(a.gateAperturePrefab, _rotor, k, true);
            }
            _hub = MakePiece(a.gateHubPrefab, transform, 0, false);
            _rim = MakePiece(a.gateRimPrefab, transform, 0, false);

            _hint = new GameObject("Hint").transform;
            _hint.SetParent(transform, false);
            _hint.localPosition = new Vector3(0, 0, -0.62f);

            _pulse = new GameObject("Pulse").transform;
            _pulse.SetParent(_rotor, false);
            var pf = _pulse.gameObject.AddComponent<MeshFilter>();
            pf.sharedMesh = MeshFactory.Ring(0.85f, 1.0f, 64);
            _pulseRenderer = _pulse.gameObject.AddComponent<MeshRenderer>();
            _pulseRenderer.sharedMaterial = a.hologramMaterial;
            _pulseRenderer.enabled = false;
            _pulseRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        Piece MakePiece(GameObject prefab, Transform parent, int slot, bool aperture)
        {
            var go = Instantiate(prefab, parent, false);
            go.name = prefab.name + (parent == _rotor ? "_" + slot : "");
            go.transform.localRotation = Quaternion.Euler(0f, 0f, slot * GateGenerator.SlotAngle);
            var p = new Piece { t = go.transform, renderer = go.GetComponentInChildren<MeshRenderer>(), aperture = aperture };
            p.mats = p.renderer.sharedMaterials;
            for (int i = 0; i < p.mats.Length; i++)
            {
                var n = p.mats[i] ? p.mats[i].name : "";
                if (n.StartsWith("M_Glow")) p.glowIndex = i;
                if (n.StartsWith("M_Body")) p.bodyIndex = i;
            }
            foreach (var c in go.GetComponentsInChildren<Collider>()) Destroy(c);
            p.renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return p;
        }

        // ------------------------------------------------------------------ configure
        public void Configure(GateSpec spec, Pose pose, SectorDefinition def, SpectraAssets a)
        {
            Spec = spec;
            Resolved = false;
            _flash = 0f;
            _pulseT = _crashT = _wrongT = -1f;
            _flashSlot = -1;
            _hintFade = 1f;
            Assist = _assistShown = false;
            transform.SetPositionAndRotation(pose.position, pose.rotation);
            _body = def.bodyMaterial;
            _neutralGlow = def.architectureGlow * 1.6f;
            _rotor.localRotation = Quaternion.Euler(0, 0, spec.rotation0);
            _pulseRenderer.enabled = false;

            for (int k = 0; k < GateGenerator.Slots; k++)
            {
                bool ap = spec.slots[k] != 0;
                _slots[k].t.gameObject.SetActive(!ap);
                _apertureSlots[k].t.gameObject.SetActive(ap);
                var piece = ap ? _apertureSlots[k] : _slots[k];
                piece.color = spec.slots[k];
                ApplyBody(piece);
                SetGlow(piece, ap ? Spectrum.Glow(spec.slots[k], 5f) : _neutralGlow * 0.6f);
            }
            ApplyBody(_hub);
            ApplyBody(_rim);
            SetGlow(_hub, _neutralGlow);
            SetGlow(_rim, _neutralGlow * 0.8f);
            BuildHint(spec, a);
            gameObject.SetActive(true);
        }

        void ApplyBody(Piece p)
        {
            if (p.bodyIndex < 0 || _body == null) return;
            var mats = (Material[])p.mats.Clone();
            mats[p.bodyIndex] = _body;
            p.renderer.sharedMaterials = mats;
        }

        void SetGlow(Piece p, Color c)
        {
            if (p.glowIndex < 0) return;
            _mpb.Clear();
            _mpb.SetColor("_Color", c);
            p.renderer.SetPropertyBlock(_mpb, p.glowIndex);
        }

        // ------------------------------------------------------------------ hint hologram
        void BuildHint(GateSpec spec, SpectraAssets a)
        {
            foreach (Transform c in _hint) Destroy(c.gameObject);
            _hintRenderers.Clear();
            _hintText = null;
            switch (spec.protocol)
            {
                case GateProtocol.Blend:
                    HintMesh(MeshFactory.Sector(0f, 0.62f, 180f, 360f), spec.hint[0], Vector3.zero, a);
                    HintMesh(MeshFactory.Sector(0f, 0.62f, 0f, 180f), spec.hint[1], Vector3.zero, a);
                    HintMesh(MeshFactory.Ring(0.74f, 0.8f), 0, Vector3.zero, a, 1.4f);
                    break;
                case GateProtocol.Sequence:
                    for (int i = 0; i < 3; i++)
                        HintMesh(MeshFactory.Disc(0.19f), spec.hint[i], new Vector3(-0.56f + i * 0.56f, 0.2f, 0), a);
                    HintMesh(MeshFactory.Chevron(0.3f), 0, new Vector3(0.0f, -0.36f, 0), a, 1.6f);
                    HintMesh(MeshFactory.Chevron(0.3f), 0, new Vector3(0.28f, -0.36f, 0), a, 0.8f);
                    break;
                case GateProtocol.Inversion:
                    HintMesh(MeshFactory.Ring(0.42f, 0.66f), spec.hint[0], Vector3.zero, a);
                    HintMesh(MeshFactory.Disc(0.42f), -1, new Vector3(0, 0, 0.01f), a);
                    var l = HintMesh(MeshFactory.Chevron(0.22f), 0, new Vector3(-0.17f, 0, -0.01f), a, 1.4f);
                    l.localRotation = Quaternion.Euler(0, 0, 180f);
                    HintMesh(MeshFactory.Chevron(0.22f), 0, new Vector3(0.17f, 0, -0.01f), a, 1.4f);
                    break;
                case GateProtocol.Echo:
                    HintMesh(MeshFactory.Ring(0.68f, 0.76f), 0, Vector3.zero, a, 1.6f);
                    var go = new GameObject("Q");
                    go.transform.SetParent(_hint, false);
                    _hintText = go.AddComponent<TextMeshPro>();
                    _hintText.font = a.displayFont;
                    _hintText.text = "?";
                    _hintText.fontSize = 9f;
                    _hintText.alignment = TextAlignmentOptions.Center;
                    _hintText.color = new Color(1.8f, 1.8f, 2f);
                    _hintText.rectTransform.sizeDelta = new Vector2(1.4f, 1.4f);
                    _hintText.transform.localRotation = Quaternion.identity;
                    break;
                default:
                    HintMesh(MeshFactory.Disc(0.55f), spec.target, Vector3.zero, a);
                    HintMesh(MeshFactory.Ring(0.7f, 0.76f), 0, Vector3.zero, a, 1.4f);
                    break;
            }
        }

        Transform HintMesh(Mesh mesh, int color, Vector3 pos, SpectraAssets a, float intensity = 4f)
        {
            var go = new GameObject("H");
            go.transform.SetParent(_hint, false);
            go.transform.localPosition = pos;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = a.glowMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _mpb.Clear();
            var c = color < 0 ? new Color(0.005f, 0.005f, 0.008f) : Spectrum.Glow(color, intensity);
            _mpb.SetColor("_Color", c);
            r.SetPropertyBlock(_mpb);
            _hintRenderers.Add(r);
            return go.transform;
        }

        // ------------------------------------------------------------------ resolution
        /// <summary>Which slot the core is in (or -1 when it straddles a wall) given its ring angle at crossing time.</summary>
        public int SlotAt(float coreAngle, float time, out float error)
        {
            float local = Mathf.DeltaAngle(0f, coreAngle - RotationAt(time));
            int slot = Mathf.RoundToInt(local / GateGenerator.SlotAngle);
            slot = ((slot % GateGenerator.Slots) + GateGenerator.Slots) % GateGenerator.Slots;
            error = Mathf.Abs(Mathf.DeltaAngle(local, GateGenerator.SlotCenter(slot)));
            return slot;
        }

        public void MarkClean(int slot)
        {
            Resolved = true;
            _flashSlot = slot;
            _flash = 1f;
            _pulseT = 0f;
            _pulse.localRotation = Quaternion.Euler(0, 0, slot * GateGenerator.SlotAngle);
            _pulse.localPosition = _pulse.localRotation * new Vector3(0, -GateGenerator.OrbitRadius, -0.4f);
            _pulse.localRotation = Quaternion.identity;
            _pulseRenderer.enabled = true;
        }

        public void MarkWrong(int slot)
        {
            Resolved = true;
            _flashSlot = slot;
            _wrongT = 0f;
        }

        public void MarkCrash(int slot)
        {
            Resolved = true;
            _flashSlot = slot;
            _crashT = 0f;
        }

        public void MarkSkipped() => Resolved = true;

        /// <summary>Called every frame by the field with the rider distance to fade the hint when flying through.</summary>
        public void Tick(float time, float riderDistance)
        {
            if (Spec == null) return;
            _rotor.localRotation = Quaternion.Euler(0, 0, RotationAt(time));
            float dt = Time.deltaTime;

            float fade = Mathf.Clamp01((riderDistance - 4f) / 10f);
            if (Mathf.Abs(fade - _hintFade) > 0.01f)
            {
                _hintFade = fade;
                _hint.gameObject.SetActive(fade > 0.02f);
                _hint.localScale = Vector3.one * Mathf.Lerp(0.6f, 1f, fade);
            }

            if (!Resolved && (Assist || _assistShown))
            {
                var tp = _apertureSlots[Spec.targetSlot];
                float k = Assist ? 0.5f + 0.5f * Mathf.Sin(Time.time * 12f) : 0f;
                SetGlow(tp, Spectrum.Glow(Spec.target, 5f + 14f * k));
                _assistShown = Assist;
            }

            if (_flashSlot >= 0)
            {
                var piece = Spec.slots[_flashSlot] != 0 ? _apertureSlots[_flashSlot] : _slots[_flashSlot];
                if (_flash > 0f)
                {
                    _flash = Mathf.MoveTowards(_flash, 0f, dt * 1.6f);
                    var c = Spectrum.Glow(piece.color, 5f + 25f * _flash);
                    SetGlow(piece, Color.Lerp(c, new Color(12, 12, 12), _flash * 0.5f));
                }
                if (_wrongT >= 0f)
                {
                    _wrongT += dt;
                    bool on = Mathf.Repeat(_wrongT * 9f, 1f) > 0.5f && _wrongT < 0.8f;
                    SetGlow(piece, on ? new Color(6f, 0.2f, 0.2f) : new Color(0.15f, 0.15f, 0.15f));
                    if (_wrongT > 0.8f) _wrongT = -1f;
                }
                if (_crashT >= 0f)
                {
                    _crashT += dt;
                    float k = Mathf.Clamp01(1f - _crashT / 1.2f);
                    SetGlow(piece, new Color(10f, 0.6f, 0.3f) * k + _neutralGlow * 0.3f * (1 - k));
                    piece.t.localPosition = new Vector3(0, 0, Mathf.Sin(_crashT * 40f) * 0.08f * k);
                    if (_crashT > 1.2f) { _crashT = -1f; piece.t.localPosition = Vector3.zero; }
                }
            }
            if (_pulseT >= 0f)
            {
                _pulseT += dt;
                float k = _pulseT / 0.7f;
                _pulse.localScale = Vector3.one * (1f + k * 3.2f);
                _mpb.Clear();
                _mpb.SetColor("_Color", Spectrum.Glow(Spec.target, 6f) * (1f - k));
                _pulseRenderer.SetPropertyBlock(_mpb);
                if (k >= 1f) { _pulseT = -1f; _pulseRenderer.enabled = false; }
            }
        }

        public Vector3 SlotWorldPosition(int slot, float time)
        {
            float ang = slot * GateGenerator.SlotAngle + RotationAt(time);
            return TrackPath.OnRing(new Pose(transform.position, transform.rotation), ang, GateGenerator.OrbitRadius);
        }
    }
}
