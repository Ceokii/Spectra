using System.Collections.Generic;
using UnityEngine;

namespace Spectra
{
    /// <summary>
    /// Adaptive music (two synchronous stems per track, cross-faded between sectors) + pooled SFX + engine/wind loops.
    /// </summary>
    public class AudioDirector : MonoBehaviour
    {
        public static AudioDirector I { get; private set; }

        class Deck
        {
            public AudioSource baseSrc, driveSrc;
            public float volume, targetVolume;
        }

        Deck _a, _b, _current;
        readonly List<AudioSource> _sfx = new List<AudioSource>();
        int _sfxIndex;
        AudioSource _engine, _wind, _turbulence, _warning;
        SpectraAssets _assets;
        float _music = 0.8f, _fx = 0.9f;
        float _drive, _driveTarget;
        int _key;

        public float Intensity { set => _driveTarget = Mathf.Clamp01(value); }
        public int KeySemitones { set => _key = value; }

        void Awake()
        {
            if (I != null && I != this) { Destroy(gameObject); return; }
            I = this;
            _assets = SpectraAssets.I;
            _a = MakeDeck("DeckA");
            _b = MakeDeck("DeckB");
            for (int i = 0; i < 16; i++)
            {
                var s = gameObject.AddComponent<AudioSource>();
                s.playOnAwake = false;
                _sfx.Add(s);
            }
            _engine = Loop(_assets.engineLoop);
            _wind = Loop(_assets.windLoop);
            _turbulence = Loop(_assets.turbulenceLoop);
            _warning = Loop(_assets.integrityWarning);
        }

        Deck MakeDeck(string n)
        {
            var go = new GameObject(n);
            go.transform.SetParent(transform, false);
            var d = new Deck { baseSrc = go.AddComponent<AudioSource>(), driveSrc = go.AddComponent<AudioSource>() };
            foreach (var s in new[] { d.baseSrc, d.driveSrc })
            {
                s.loop = true;
                s.playOnAwake = false;
                s.spatialBlend = 0f;
                s.priority = 0;
            }
            return d;
        }

        AudioSource Loop(AudioClip clip)
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.clip = clip;
            s.loop = true;
            s.volume = 0f;
            s.playOnAwake = false;
            if (clip) s.Play();
            return s;
        }

        public void Configure(GameSettings settings)
        {
            _music = settings.musicVolume;
            _fx = settings.sfxVolume;
        }

        /// <summary>Cross-fade to a new track (base + drive stems start sample-synchronously).</summary>
        public void PlayMusic(AudioClip baseClip, AudioClip driveClip, float fade = 2.5f)
        {
            if (_current != null && _current.baseSrc.clip == baseClip) return;
            var next = _current == _a ? _b : _a;
            next.baseSrc.clip = baseClip;
            next.driveSrc.clip = driveClip;
            double t = AudioSettings.dspTime + 0.08;
            if (baseClip) next.baseSrc.PlayScheduled(t);
            if (driveClip) next.driveSrc.PlayScheduled(t);
            next.volume = 0f;
            next.targetVolume = 1f;
            if (_current != null) _current.targetVolume = 0f;
            _current = next;
            _fadeRate = 1f / Mathf.Max(0.05f, fade);
        }

        float _fadeRate = 0.4f;

        public void StopMusic(float fade = 1.5f)
        {
            if (_current != null) _current.targetVolume = 0f;
            _fadeRate = 1f / Mathf.Max(0.05f, fade);
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            _drive = Mathf.MoveTowards(_drive, _driveTarget, dt * 0.6f);
            foreach (var d in new[] { _a, _b })
            {
                d.volume = Mathf.MoveTowards(d.volume, d.targetVolume, dt * _fadeRate);
                d.baseSrc.volume = d.volume * _music * 0.9f;
                d.driveSrc.volume = d.volume * _music * Mathf.Lerp(0.15f, 1f, _drive);
                if (d.volume <= 0.001f && d.targetVolume <= 0f && d.baseSrc.isPlaying)
                {
                    d.baseSrc.Stop();
                    d.driveSrc.Stop();
                }
            }
        }

        // ------------------------------------------------------------------ loops
        public void SetEngine(float speedFactor, bool active)
        {
            float k = active ? 1f : 0f;
            _engine.pitch = Mathf.Lerp(0.6f, 1.55f, Mathf.InverseLerp(0.4f, 1.8f, speedFactor));
            _engine.volume = Mathf.MoveTowards(_engine.volume, 0.22f * k * _fx, Time.unscaledDeltaTime);
            _wind.pitch = Mathf.Lerp(0.8f, 1.3f, Mathf.InverseLerp(0.4f, 1.8f, speedFactor));
            _wind.volume = Mathf.MoveTowards(_wind.volume, Mathf.Lerp(0.05f, 0.35f, Mathf.InverseLerp(0.4f, 1.8f, speedFactor)) * k * _fx, Time.unscaledDeltaTime);
        }

        public void SetTurbulence(float amount) =>
            _turbulence.volume = Mathf.MoveTowards(_turbulence.volume, amount * 0.6f * _fx, Time.unscaledDeltaTime * 2f);

        public void SetWarning(bool on) =>
            _warning.volume = on ? 0.18f * _fx : 0f;

        public void SilenceLoops()
        {
            _engine.volume = _wind.volume = _turbulence.volume = _warning.volume = 0f;
        }

        // ------------------------------------------------------------------ one shots
        public AudioSource Play(AudioClip clip, float volume = 1f, float pitch = 1f)
        {
            if (!clip) return null;
            var s = _sfx[_sfxIndex];
            _sfxIndex = (_sfxIndex + 1) % _sfx.Count;
            s.transform.localPosition = Vector3.zero;
            s.spatialBlend = 0f;
            s.pitch = pitch;
            s.PlayOneShot(clip, volume * _fx);
            return s;
        }

        /// <summary>Gate chime for a colour, transposed to the key of the current sector.</summary>
        public void Chime(int color, float volume = 0.8f)
        {
            if (!Spectrum.IsValid(color)) return;
            var clip = _assets.chimes[color - 1];
            Play(clip, volume, Mathf.Pow(2f, _key / 12f));
        }

        public void Ui(AudioClip clip, float volume = 0.7f) => Play(clip, volume);
    }
}
