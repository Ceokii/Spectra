using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace Spectra
{
    /// <summary>
    /// Self-playing smoke test for the built game (no headset / wheel needed):
    ///   SPECTRA.exe -spectra-autotest [-spectra-sector 2] [-spectra-timescale 2] [-spectra-shots D:/path]
    /// An AI steers the Core to the right aperture with the right colour (and makes deliberate mistakes),
    /// screenshots are taken along the way, the log records every gate. The app quits after the results screen.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class AutoTest : MonoBehaviour
    {
        public static bool Enabled { get; private set; }
        public static int StartSector { get; private set; }

        string _shots;
        float _timeScale = 1f;
        int _gateCounter;
        int _shotIndex;
        float _fpsAccum;
        int _fpsFrames;
        float _minFps = 999f;
        GameState _lastState = GameState.Boot;

        void Awake()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "-spectra-autotest") Enabled = true;
                if (args[i] == "-spectra-sector" && i + 1 < args.Length) StartSector = int.Parse(args[i + 1]);
                if (args[i] == "-spectra-timescale" && i + 1 < args.Length) _timeScale = float.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture);
                if (args[i] == "-spectra-shots" && i + 1 < args.Length) _shots = args[i + 1];
            }
            if (!Enabled) { enabled = false; return; }
            if (string.IsNullOrEmpty(_shots)) _shots = Path.Combine(Application.dataPath, "..", "AutoTestShots");
            Directory.CreateDirectory(_shots);
            Debug.Log($"[AUTOTEST] enabled, sector {StartSector}, timescale {_timeScale}, shots {_shots}");
        }

        IEnumerator Start()
        {
            var gm = GameManager.I;
            while (gm == null || gm.State != GameState.Menu) { gm = GameManager.I; yield return null; }
            MotionPlatform.I.CheckMotion();
            ValidateVest();
            yield return new WaitForSecondsRealtime(1.6f);
            Shot("menu");
            yield return null;
            yield return null;
            for(int panel=1;panel<=4;panel++)
            {
                gm.ui.PreviewScreen(panel);
                yield return new WaitForSecondsRealtime(0.65f);
                Shot("panel"+panel);
                yield return null;
            }
            gm.ui.PreviewScreen(0);
            if (Array.IndexOf(Environment.GetCommandLineArgs(),"-spectra-menu-only")>=0)
            {
                yield return new WaitForSecondsRealtime(0.8f);
                Application.Quit();
                yield break;
            }
            gm.StartRun(StartSector);
            gm.gates.Crossed += (g, o, slot) =>
            {
                _gateCounter++;
                var hp=HapticsBridge.I;
                string expected=o==GateOutcome.Crash ? "collision" : o==GateOutcome.WrongColor ? "low_integrity" :
                    gm.Run.streak%4==0 ? "resonance" : "gate_pass";
                if(hp.LastEvent!=expected) Debug.LogError("[AUTOTEST] wrong vest route "+hp.LastEvent);
                Debug.Log($"[AUTOTEST] gate {g.Spec.index} {g.Spec.protocol} target {g.Spec.target} -> {o}  score {gm.Run?.score} integrity {gm.Run?.integrity}");
            };
            float nextShot = Time.unscaledTime + 6f;
            float resultsAt = -1f;
            bool pausedOnce=false;
            while (true)
            {
                if(!pausedOnce && gm.State==GameState.Playing && _gateCounter==1)
                {
                    pausedOnce=true;
                    gm.Pause();
                    yield return new WaitForSecondsRealtime(0.6f);
                    Shot("pause");
                    yield return null;
                    gm.Resume();
                }
                if (gm.State != _lastState)
                {
                    Debug.Log($"[AUTOTEST] state {_lastState} -> {gm.State}  sector {gm.SectorIndex}");
                    if (gm.State == GameState.Intro || gm.State == GameState.SectorClear || gm.State == GameState.Failure)
                        StartCoroutine(DelayedShot(gm.State.ToString().ToLower() + "_s" + gm.SectorIndex, 1.2f));
                    if (gm.State == GameState.Intro)
                    {
                        // the veil / world-rebuild transition happens around here
                        StartCoroutine(DelayedShot("transition_a_s" + gm.SectorIndex, 2.4f));
                        StartCoroutine(DelayedShot("transition_b_s" + gm.SectorIndex, 3.6f));
                        StartCoroutine(DelayedShot("transition_c_s" + gm.SectorIndex, 5.2f));
                    }
                    _lastState = gm.State;
                }
                if (gm.State == GameState.Playing)
                {
                    Time.timeScale = _timeScale;
                    if (Time.unscaledTime > nextShot) { Shot("play_s" + gm.SectorIndex); nextShot = Time.unscaledTime + 9f; }
                }
                if (gm.State == GameState.Results)
                {
                    Time.timeScale = 1f;
                    if (resultsAt < 0) { resultsAt = Time.unscaledTime; StartCoroutine(DelayedShot("results", 2.5f)); }
                    if (Time.unscaledTime - resultsAt > 6f) break;
                }
                yield return null;
            }
            Debug.Log($"[AUTOTEST] done. gates {_gateCounter}, avg fps {(_fpsFrames > 0 ? _fpsFrames / _fpsAccum : 0):0}, min fps {_minFps:0}, grade {gm.Run?.Grade}, score {gm.Run?.score}");
            var m = MotionPlatform.I;
            Debug.Log($"[AUTOTEST] pitch={m.PeakPitch:F3} roll={m.PeakRoll:F3} rate={m.PeakRate:F3} events={HapticsBridge.I.Sequence}");
            Application.Quit();
        }

        void ValidateVest()
        {
            var ids=new System.Collections.Generic.HashSet<string>();
            var shapes=new System.Collections.Generic.HashSet<string>();
            var motors=new int[32];
            foreach(var cue in HapticEvent.All)
            {
                ids.Add(cue.id);
                string pattern="";
                for(int step=0;step<HapticsBridge.Steps(cue.id);step++)
                {
                    int ms=HapticsBridge.MotorFrame(cue.id,step,motors,1f);
                    if (ms<100 || Array.Exists(motors,x=>x<0 || x>100))
                        throw new InvalidOperationException("Vest limits "+cue.id);
                    pattern+=ms+"-"+string.Join(",",motors)+"/";
                    HapticsBridge.MotorFrame(cue.id,step,motors,0);
                    if(Array.Exists(motors,x=>x!=0)) throw new InvalidOperationException("Vest mute "+cue.id);
                }
                if (!pattern.Contains("100")) throw new InvalidOperationException("No peak "+cue.id);
                shapes.Add(pattern);
            }
            if(ids.Count!=7 || shapes.Count!=7 || HapticEvent.All.Length!=7)
                throw new InvalidOperationException("Expected seven distinct vest cues");
            Debug.Log("[BENCH] 7 unique vest IDs, 7 distinct motor patterns, max and mute PASS");
        }

        IEnumerator DelayedShot(string name, float delay)
        {
            yield return new WaitForSecondsRealtime(delay);
            Shot(name);
        }

        void Shot(string name)
        {
            var path = Path.Combine(_shots, $"{_shotIndex++:00}_{name}.png");
            ScreenCapture.CaptureScreenshot(path);
            Debug.Log("[AUTOTEST] screenshot " + path);
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (Time.frameCount > 30)
            {
                _fpsAccum += dt;
                _fpsFrames++;
                _minFps = Mathf.Min(_minFps, 1f / Mathf.Max(dt, 1e-4f));
                if (dt > 0.05f && Time.frameCount > 120)
                    Debug.Log($"[AUTOTEST] hitch {dt * 1000f:0} ms in {GameManager.I?.State} at t={Time.unscaledTime:0.0}");
            }

            var gm = GameManager.I;
            if (gm == null || gm.Core == null) return;
            if (gm.State != GameState.Playing && gm.State != GameState.Intro) return;
            var gate = gm.gates.NextGate;
            if (gate == null) return;
            var spec = gate.Spec;
            bool mistake = spec.index == 1 || spec.index == 2;   // deliberately fail some gates to exercise crash / wrong colour flows
            float eta = Mathf.Max(0f, (spec.s - gm.Core.S) / Mathf.Max(1f, gm.rider.Speed));
            float rot = gate.RotationAt(Time.time - gate.SpawnTime + eta);
            int slot = spec.targetSlot;
            if (spec.index == 2)
                while (spec.slots[slot] != 0) slot = (slot + 1) % GateGenerator.Slots;
            gm.Core.Autopilot = true;
            gm.Core.AutopilotTarget = Mathf.DeltaAngle(0f, slot * GateGenerator.SlotAngle + rot);
            int colour = mistake && spec.index % 2 == 1 ? spec.target % 7 + 1 : spec.target;
            if (SpectraInput.I.Gear != colour && eta < 3.5f) SpectraInput.I.SetGear(colour, InputSource.Keyboard);
        }
    }
}
