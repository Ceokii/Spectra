using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Spectra
{
    /// <summary>
    /// Blends everything that defines the mood of a sector: fog, sky (gradient, mountains, stars, planet), sun,
    /// ambient light and the post-processing grade (bloom, exposure, contrast, saturation, filter, split toning,
    /// white balance). Also drives the hit flash and the bright "world shift" flash at sector borders.
    /// </summary>
    public class ThemeController : MonoBehaviour
    {
        public Light sun;
        public Volume volume;
        public ReflectionProbe probe;
        public Material sky;
        public ParticleSystem motes;

        struct Look
        {
            public Color fog, top, horizon, bottom, sunColor, ambient, mountain, planet, filter, splitS, splitH, motes;
            public float fogDensity, sunIntensity, exposure, mountains, mountainStyle, stars, clouds, aurora, planetSize;
            public float bloom, saturation, contrast, temperature, motesRise;
            public Vector2 sunAngles;
            public Vector3 planetDir;
        }

        Look _from, _to, _now;
        float _t = 1f, _duration = 1f;
        ColorAdjustments _color;
        Vignette _vignette;
        Bloom _bloom;
        ChromaticAberration _chroma;
        SplitToning _split;
        WhiteBalance _white;
        float _hitFlash, _shift;
        float _probeTimer = -1f;
        bool _lowQuality;

        static readonly int TopId = Shader.PropertyToID("_TopColor");
        static readonly int HorizonId = Shader.PropertyToID("_HorizonColor");
        static readonly int BottomId = Shader.PropertyToID("_BottomColor");
        static readonly int SunDirId = Shader.PropertyToID("_SunDirection");
        static readonly int SunColorId = Shader.PropertyToID("_SunColor");
        static readonly int MountainColorId = Shader.PropertyToID("_MountainColor");
        static readonly int MountainsId = Shader.PropertyToID("_Mountains");
        static readonly int MountainStyleId = Shader.PropertyToID("_MountainStyle");
        static readonly int StarsId = Shader.PropertyToID("_Stars");
        static readonly int CloudsId = Shader.PropertyToID("_Clouds");
        static readonly int AuroraId = Shader.PropertyToID("_Aurora");
        static readonly int PlanetSizeId = Shader.PropertyToID("_PlanetSize");
        static readonly int PlanetColorId = Shader.PropertyToID("_PlanetColor");
        static readonly int PlanetDirId = Shader.PropertyToID("_PlanetDirection");

        public void Init()
        {
            if (volume && volume.profile)
            {
                volume.profile.TryGet(out _color);
                volume.profile.TryGet(out _vignette);
                volume.profile.TryGet(out _bloom);
                volume.profile.TryGet(out _chroma);
                volume.profile.TryGet(out _split);
                volume.profile.TryGet(out _white);
            }
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            if (sky)
            {
                sky = new Material(sky);   // runtime copy, the asset stays untouched
                RenderSettings.skybox = sky;
            }
        }

        /// <summary>Low graphics preset: cheaper bloom.</summary>
        public void SetLowQuality(bool low)
        {
            _lowQuality = low;
            if (_bloom != null) _bloom.highQualityFiltering.value = false;
        }

        static Look From(SectorDefinition d) => new Look
        {
            fog = d.fogColor, top = d.skyTop, horizon = d.skyHorizon, bottom = d.skyBottom, sunColor = d.sunColor,
            ambient = d.ambientColor, fogDensity = d.fogDensity, sunIntensity = d.sunIntensity, exposure = d.exposure,
            sunAngles = d.sunAngles, mountain = d.mountainColor, mountains = d.mountains, mountainStyle = d.mountainStyle,
            stars = d.stars, clouds = d.clouds, aurora = d.aurora, planetSize = d.planetSize, planet = d.planetColor,
            planetDir = d.planetDirection, bloom = d.bloom, saturation = d.saturation, contrast = d.contrast,
            filter = d.colorFilter, splitS = d.splitShadows, splitH = d.splitHighlights, temperature = d.temperature,
            motes = d.motesColor, motesRise = d.motesRise,
        };

        public void Apply(SectorDefinition def, float seconds)
        {
            _from = _now;
            _to = From(def);
            if (seconds <= 0f)
            {
                _from = _to;
                _now = _to;
                _t = 1f;
                Push();
                ApplyMotes();
            }
            else
            {
                _t = 0f;
                _duration = seconds;
            }
            _probeTimer = Mathf.Max(0f, seconds) + 0.1f;
        }

        public void Hit(float strength) => _hitFlash = Mathf.Max(_hitFlash, strength);

        /// <summary>Bright spectral flash when crossing into a new world.</summary>
        public void WorldShift(float strength = 1f) => _shift = Mathf.Max(_shift, strength);

        void Update()
        {
            float dt = Time.deltaTime;
            if (_t < 1f)
            {
                _t = Mathf.Min(1f, _t + dt / _duration);
                float k = Mathf.SmoothStep(0f, 1f, _t);
                _now = Lerp(_from, _to, k);
                Push();
                if (_t >= 1f || Mathf.Abs(_t - 0.5f) < dt / _duration) ApplyMotes();
            }

            if (_probeTimer > 0f)
            {
                _probeTimer -= dt;
                if (_probeTimer <= 0f && probe) probe.RenderProbe();
            }

            _hitFlash = Mathf.MoveTowards(_hitFlash, 0f, dt * 2.2f);
            _shift = Mathf.MoveTowards(_shift, 0f, dt * 0.7f);
            float sh = _shift * _shift;
            if (_vignette != null)
            {
                _vignette.color.value = Color.Lerp(Color.black, new Color(0.75f, 0.12f, 0.08f), _hitFlash);
                _vignette.intensity.value = 0.24f + 0.18f * _hitFlash;
            }
            if (_chroma != null) _chroma.intensity.value = Mathf.Max(_hitFlash * 0.35f, sh * 0.8f);
            if (_bloom != null) _bloom.intensity.value = _now.bloom * (_lowQuality ? 0.8f : 1f) + sh * 6f;
            if (_color != null)
            {
                _color.postExposure.value = _now.exposure + sh * 1.6f;
                _color.saturation.value = _now.saturation + sh * 40f;
            }
        }

        static Look Lerp(Look a, Look b, float k) => new Look
        {
            fog = Color.Lerp(a.fog, b.fog, k), top = Color.Lerp(a.top, b.top, k), horizon = Color.Lerp(a.horizon, b.horizon, k),
            bottom = Color.Lerp(a.bottom, b.bottom, k), sunColor = Color.Lerp(a.sunColor, b.sunColor, k),
            ambient = Color.Lerp(a.ambient, b.ambient, k), mountain = Color.Lerp(a.mountain, b.mountain, k),
            planet = Color.Lerp(a.planet, b.planet, k), filter = Color.Lerp(a.filter, b.filter, k),
            splitS = Color.Lerp(a.splitS, b.splitS, k), splitH = Color.Lerp(a.splitH, b.splitH, k), motes = Color.Lerp(a.motes, b.motes, k),
            fogDensity = Mathf.Lerp(a.fogDensity, b.fogDensity, k), sunIntensity = Mathf.Lerp(a.sunIntensity, b.sunIntensity, k),
            exposure = Mathf.Lerp(a.exposure, b.exposure, k), mountains = Mathf.Lerp(a.mountains, b.mountains, k),
            // style is a shape blend: morph through the sky's own ridges
            mountainStyle = Mathf.Lerp(a.mountainStyle, b.mountainStyle, k), stars = Mathf.Lerp(a.stars, b.stars, k),
            clouds = Mathf.Lerp(a.clouds, b.clouds, k), aurora = Mathf.Lerp(a.aurora, b.aurora, k),
            planetSize = Mathf.Lerp(a.planetSize, b.planetSize, k), bloom = Mathf.Lerp(a.bloom, b.bloom, k),
            saturation = Mathf.Lerp(a.saturation, b.saturation, k), contrast = Mathf.Lerp(a.contrast, b.contrast, k),
            temperature = Mathf.Lerp(a.temperature, b.temperature, k), motesRise = Mathf.Lerp(a.motesRise, b.motesRise, k),
            sunAngles = Vector2.Lerp(a.sunAngles, b.sunAngles, k),
            planetDir = Vector3.Slerp(a.planetDir.sqrMagnitude > 0 ? a.planetDir : b.planetDir, b.planetDir, k),
        };

        void Push()
        {
            RenderSettings.fogColor = _now.fog;
            RenderSettings.fogDensity = _now.fogDensity;
            RenderSettings.ambientSkyColor = _now.ambient * 1.2f;
            RenderSettings.ambientEquatorColor = _now.ambient;
            RenderSettings.ambientGroundColor = _now.ambient * 0.45f;
            if (sun)
            {
                sun.color = _now.sunColor;
                sun.intensity = _now.sunIntensity;
                sun.transform.rotation = Quaternion.Euler(_now.sunAngles.x, _now.sunAngles.y, 0f);
            }
            if (sky)
            {
                sky.SetColor(TopId, _now.top);
                sky.SetColor(HorizonId, _now.horizon);
                sky.SetColor(BottomId, _now.bottom);
                sky.SetColor(SunColorId, _now.sunColor * Mathf.Max(1f, _now.sunIntensity));
                if (sun) sky.SetVector(SunDirId, -sun.transform.forward);
                sky.SetColor(MountainColorId, _now.mountain);
                sky.SetFloat(MountainsId, _now.mountains);
                sky.SetFloat(MountainStyleId, _now.mountainStyle);
                sky.SetFloat(StarsId, _now.stars);
                sky.SetFloat(CloudsId, _now.clouds);
                sky.SetFloat(AuroraId, _now.aurora);
                sky.SetFloat(PlanetSizeId, _now.planetSize);
                sky.SetColor(PlanetColorId, _now.planet);
                sky.SetVector(PlanetDirId, _now.planetDir.normalized);
            }
            if (_color != null)
            {
                _color.contrast.value = _now.contrast;
                _color.colorFilter.value = _now.filter;
            }
            if (_split != null)
            {
                _split.shadows.value = _now.splitS;
                _split.highlights.value = _now.splitH;
            }
            if (_white != null) _white.temperature.value = _now.temperature;
        }

        void ApplyMotes()
        {
            if (!motes) return;
            var main = motes.main;
            var c = _now.motes;
            main.startColor = new ParticleSystem.MinMaxGradient(c, new Color(c.r, c.g, c.b, c.a * 0.4f));
            var vel = motes.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-0.4f, 0.4f);
            vel.y = new ParticleSystem.MinMaxCurve(_now.motesRise * 0.6f, _now.motesRise * 1.4f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.4f, 0.4f);
        }
    }
}
