using UnityEngine;

namespace Spectra
{
    /// <summary>The glowing Core that orbits the ring ahead of the cockpit. Angle 0 = bottom, + = right.</summary>
    public class CoreController : MonoBehaviour
    {
        public const float Ahead = 7f;

        public float Angle { get; private set; }
        public float AngularVelocity { get; private set; }
        public int ColorIndex { get; private set; }
        public float S { get; private set; }
        public bool Autopilot { get; set; }
        public float AutopilotTarget { get; set; }
        public float Jitter { get; set; }    // turbulence 0..1
        /// <summary>Steering assist: ring angle of the aperture the core is being guided into.</summary>
        public float AssistAngle { get; set; }
        /// <summary>0 = no help, 1 = the core snaps fully onto <see cref="AssistAngle"/>.</summary>
        public float AssistWeight { get; set; }

        Transform _visual;
        Renderer[] _crystalRenderers;
        Renderer[] _glowRenderers;
        Light _light;
        TrailRenderer _trail;
        MaterialPropertyBlock _mpb;
        Color _shown;
        float _pulse;
        float _noiseT;
        Rider _rider;
        Animation _anim;

        public void Build(SpectraAssets a, Rider rider, Transform worldRoot)
        {
            _rider = rider;
            _mpb = new MaterialPropertyBlock();
            transform.SetParent(worldRoot, false);
            var vis = Instantiate(a.corePrefab, transform, false);
            vis.name = "CoreVisual";
            _visual = vis.transform;
            _visual.localRotation = Quaternion.Euler(0f, 180f, 0f);   // Blender +Y (crystal tip) arrives as Unity -Z
            var crystals = new System.Collections.Generic.List<Renderer>();
            var glows = new System.Collections.Generic.List<Renderer>();
            foreach (var r in vis.GetComponentsInChildren<Renderer>())
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var n = r.sharedMaterial ? r.sharedMaterial.name : "";
                if (n.StartsWith("M_Crystal")) crystals.Add(r);
                else if (n.StartsWith("M_Glow")) glows.Add(r);
            }
            _crystalRenderers = crystals.ToArray();
            _glowRenderers = glows.ToArray();
            _anim = vis.GetComponentInChildren<Animation>();
            if (_anim && _anim.clip) { _anim.clip.wrapMode = WrapMode.Loop; _anim.Play(); }

            var lightGo = new GameObject("CoreLight");
            lightGo.transform.SetParent(transform, false);
            _light = lightGo.AddComponent<Light>();
            _light.type = LightType.Point;
            _light.range = 9f;
            _light.intensity = 6f;
            _light.shadows = LightShadows.None;

            var trailGo = new GameObject("Trail");
            trailGo.transform.SetParent(transform, false);
            _trail = trailGo.AddComponent<TrailRenderer>();
            _trail.time = 0.12f;
            _trail.minVertexDistance = 0.15f;
            _trail.widthCurve = new AnimationCurve(new Keyframe(0, 0.3f), new Keyframe(1, 0f));
            _trail.material = a.trailMaterial;
            _trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _trail.numCapVertices = 2;
            SetColor(0, true);
        }

        public void ResetAngle(float angle)
        {
            Angle = angle;
            AngularVelocity = 0;
            if (_trail) _trail.Clear();
        }

        public void ClearTrail() { if (_trail) _trail.Clear(); }

        public void SetColor(int index, bool instant = false)
        {
            ColorIndex = index;
            _pulse = 1f;
            if (instant) _shown = Spectrum.Get(index);
        }

        public void Tick(float dt, SpectraInput input)
        {
            float target = Angle;
            float maxRate = 420f;
            if (Autopilot)
            {
                target = AutopilotTarget;
                maxRate = 160f;
            }
            else if (input != null)
            {
                if (!float.IsNaN(input.AbsoluteAngle)) target = input.AbsoluteAngle;
                else if (Mathf.Abs(input.Steer) > 0.01f) target = Angle + input.Steer * 230f * dt;
                // v2 steering assist: near a gate the core is pulled into the closest aperture
                if (AssistWeight > 0f) target += Mathf.DeltaAngle(target, AssistAngle) * Mathf.Clamp01(AssistWeight);
            }
            // turbulence pushes the core around a little (v2: much gentler)
            _noiseT += dt * 3.1f;
            target += (Mathf.PerlinNoise(_noiseT, 0.3f) - 0.5f) * 10f * Jitter;

            float delta = Mathf.DeltaAngle(Angle, target);
            float step = Mathf.Clamp(delta, -maxRate * dt, maxRate * dt);
            // ease when close to avoid jitter with absolute devices
            step = Mathf.Lerp(step, delta, 1f - Mathf.Exp(-dt * 14f)) ;
            step = Mathf.Clamp(step, -maxRate * dt, maxRate * dt);
            float prev = Angle;
            Angle = Mathf.DeltaAngle(0f, Angle + step);
            AngularVelocity = Mathf.DeltaAngle(prev, Angle) / Mathf.Max(dt, 1e-4f);

            Place();
            Visuals(dt);
        }

        public void Place()
        {
            if (_rider == null || _rider.Path == null) return;
            S = _rider.S + Ahead;
            var pose = _rider.Path.Pose(S);
            transform.position = TrackPath.OnRing(pose, Angle, GateGenerator.OrbitRadius);
            // crystal points forward, its "up" faces the ring centre
            var up = (pose.position - transform.position).normalized;
            transform.rotation = Quaternion.LookRotation(pose.rotation * Vector3.forward, up);
        }

        void Visuals(float dt)
        {
            var targetColor = Spectrum.Get(ColorIndex);
            _shown = Color.Lerp(_shown, targetColor, 1f - Mathf.Exp(-dt * 12f));
            _pulse = Mathf.MoveTowards(_pulse, 0f, dt * 2.5f);
            float boost = 1f + _pulse * 2.5f;
            _mpb.Clear();
            _mpb.SetColor("_Color", _shown * (3.2f * boost));
            foreach (var r in _glowRenderers) r.SetPropertyBlock(_mpb);
            _mpb.Clear();
            _mpb.SetColor("_Tint", _shown);
            _mpb.SetFloat("_Energy", 1.2f * boost);
            foreach (var r in _crystalRenderers) r.SetPropertyBlock(_mpb);
            _light.color = _shown;
            _light.intensity = 5f * boost;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(_shown * 1.5f, 0f), new GradientColorKey(_shown, 1f) },
                      new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) });
            _trail.colorGradient = g;
            if (_anim) foreach (AnimationState st in _anim) st.speed = 1f + (_rider ? _rider.SpeedFactor : 1f) * 0.6f;
        }
    }
}
