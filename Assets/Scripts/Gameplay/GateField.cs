using System;
using System.Collections.Generic;
using UnityEngine;

namespace Spectra
{
    /// <summary>Spawns, animates and judges the gates of the current sector.</summary>
    public class GateField : MonoBehaviour
    {
        const float SpawnAhead = 420f;
        const float DespawnBehind = 25f;

        readonly List<GateSpec> _pending = new List<GateSpec>();
        readonly List<Gate> _active = new List<Gate>();
        readonly Stack<Gate> _pool = new Stack<Gate>();
        readonly Dictionary<Gate, float> _spawnTime = new Dictionary<Gate, float>();
        SpectraAssets _assets;
        SectorDefinition _def;
        Transform _root;
        TrackPath _path;
        float _lastCoreS;

        public int Remaining => _pending.Count + _active.FindAll(g => !g.Resolved).Count;
        public GateSpec NextSpec { get; private set; }
        public Gate NextGate { get; private set; }
        public float LastGateS { get; private set; }

        /// <summary>(gate, outcome, slot) after the core crosses a gate plane.</summary>
        public event Action<Gate, GateOutcome, int> Crossed;

        public void Init(SpectraAssets assets, Transform worldRoot, TrackPath path)
        {
            _assets = assets;
            _root = worldRoot;
            _path = path;
        }

        public void Load(SectorDefinition def, List<GateSpec> specs, float coreS)
        {
            Clear();
            _def = def;
            _pending.AddRange(specs);
            _lastCoreS = coreS;
            LastGateS = specs.Count > 0 ? specs[specs.Count - 1].s : coreS;
        }

        public void Clear()
        {
            foreach (var g in _active) Release(g);
            _active.Clear();
            _pending.Clear();
            NextSpec = null;
            NextGate = null;
        }

        Gate Acquire()
        {
            if (_pool.Count > 0) return _pool.Pop();
            var go = new GameObject("Gate");
            go.transform.SetParent(_root, false);
            var g = go.AddComponent<Gate>();
            g.Build(_assets);
            return g;
        }

        void Release(Gate g)
        {
            g.gameObject.SetActive(false);
            _spawnTime.Remove(g);
            _pool.Push(g);
        }

        /// <summary>Pre-build some gates so the first sector does not hitch.</summary>
        public void Prewarm(int count)
        {
            var tmp = new List<Gate>();
            for (int i = 0; i < count; i++) tmp.Add(Acquire());
            foreach (var g in tmp) Release(g);
        }

        public bool TurbulenceAt(float s)
        {
            foreach (var p in _pending)
                if (p.turbulenceBefore && s > p.s - 70f && s < p.s - 8f) return true;
            foreach (var g in _active)
                if (g.Spec.turbulenceBefore && s > g.Spec.s - 70f && s < g.Spec.s - 8f) return true;
            return false;
        }

        public void Tick(float riderS, CoreController core)
        {
            float now = Time.time;
            // spawn
            while (_pending.Count > 0 && _pending[0].s - riderS < SpawnAhead)
            {
                var spec = _pending[0];
                _pending.RemoveAt(0);
                var g = Acquire();
                g.Configure(spec, _path.Pose(spec.s), _def, _assets);
                _active.Add(g);
                _spawnTime[g] = now;
                g.SpawnTime = now;
            }

            // judge crossings
            float coreS = core.S;
            foreach (var g in _active)
            {
                if (g.Resolved) continue;
                if (_lastCoreS < g.Spec.s && coreS >= g.Spec.s)
                {
                    float t = now - _spawnTime[g];
                    int slot = g.SlotAt(core.Angle, t, out float err);
                    int aperture = g.Spec.slots[slot];
                    GateOutcome outcome;
                    if (aperture == 0 || err > GateGenerator.AngleTolerance) outcome = GateOutcome.Crash;
                    else if (aperture == g.Spec.target && core.ColorIndex == g.Spec.target) outcome = GateOutcome.Clean;
                    else outcome = GateOutcome.WrongColor;

                    if (outcome == GateOutcome.Clean) g.MarkClean(slot);
                    else if (outcome == GateOutcome.WrongColor) g.MarkWrong(slot);
                    else g.MarkCrash(slot);
                    Crossed?.Invoke(g, outcome, slot);
                }
            }
            _lastCoreS = coreS;

            // animate / despawn
            NextGate = null;
            NextSpec = null;
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                var g = _active[i];
                g.Tick(now - _spawnTime[g], g.Spec.s - riderS);
                if (riderS - g.Spec.s > DespawnBehind)
                {
                    Release(g);
                    _active.RemoveAt(i);
                }
            }
            foreach (var g in _active)
                if (!g.Resolved && (NextGate == null || g.Spec.s < NextGate.Spec.s)) NextGate = g;
            NextSpec = NextGate != null ? NextGate.Spec : (_pending.Count > 0 ? _pending[0] : null);
        }

        public void OnOriginShift(Vector3 delta)
        {
            // gates are children of the world root which is shifted as a whole
        }
    }
}
