using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Spectra
{
    public enum GameState { Boot, Menu, Intro, Playing, SectorClear, Failure, Results, Paused }

    /// <summary>Owns the run: sector flow, scoring, feedback to sound / platform / haptics / UI.</summary>
    public class GameManager : MonoBehaviour
    {
        public static GameManager I { get; private set; }

        [Header("Scene references (wired by the builder)")]
        public Transform worldRoot;
        public Rider rider;
        public ThemeController theme;
        public EnvironmentDirector environment;
        public GateField gates;
        public UIManager ui;
        public XRRig rig;
        public Transform cockpitWheel;
        public ParticleSystem speedDust;
        public ParticleSystem impactSparks;

        public GameState State { get; private set; } = GameState.Boot;
        public RunState Run { get; private set; }
        public GameSettings Settings { get; private set; }
        public CoreController Core { get; private set; }
        public SectorDefinition CurrentSector { get; private set; }
        public int SectorIndex => Run?.sectorIndex ?? 0;
        public int SectorCount => _assets.sectors.Length;
        public string TutorialText { get; private set; }
        public float Countdown { get; private set; }
        public bool InTurbulence { get; private set; }
        public float SectorTime { get; private set; }
        public Leaderboard Board { get; private set; }
        public string SectorIndexTitle(int i) => _assets.sectors[Mathf.Clamp(i, 0, _assets.sectors.Length - 1)].title;

        SpectraAssets _assets;
        SpectraInput _input;
        TrackPath _path;
        GameState _beforePause;
        int _lastTarget;
        float _gateSpacing;
        Coroutine _flow;
        Transform _veil;
        float _veilS = -1f;
        bool _veilCrossed;
        float _lastCrossTime;
        int _nextSeed;
        Quaternion _wheelBase = Quaternion.identity;

        // ------------------------------------------------------------------ boot
        void Awake()
        {
            I = this;
            _assets = SpectraAssets.I;
            Settings = AutoTest.Enabled ? new GameSettings() : GameSettings.Load();
            Board = Leaderboard.Load();
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
        }

        IEnumerator Start()
        {
            _input = SpectraInput.I;
            if (cockpitWheel) _wheelBase = cockpitWheel.localRotation;
            ApplySettings();
            Settings.Changed += ApplySettings;

            _path = new TrackPath(Random.Range(1, 99999));
            rider.Init(_path, 0f);
            rider.OriginShifted += OnOriginShift;

            var coreGo = new GameObject("Core");
            Core = coreGo.AddComponent<CoreController>();
            Core.Build(_assets, rider, worldRoot);
            _input.GearChanged += OnGearChanged;

            gates.Init(_assets, worldRoot, _path);
            gates.Crossed += OnGateCrossed;
            gates.Prewarm(4);
            environment.Init(_path, worldRoot, Random.Range(0, 9999), _assets.menuSector.groundMaterial);
            var worlds = new List<SectorDefinition>(_assets.sectors) { _assets.menuSector };
            environment.Prewarm(worlds);
            theme.Init();
            BuildVeil();
            BuildTunnel();
            ui.Init(this);
            yield return null;
            EnterMenu(true);
        }

        void ApplySettings()
        {
            if (MotionPlatform.I) MotionPlatform.I.Configure(Settings);
            if (HapticsBridge.I) HapticsBridge.I.Configure(Settings);
            if (AudioDirector.I) AudioDirector.I.Configure(Settings);
            QualityTuner.Apply(Settings.quality);
        }

        // ------------------------------------------------------------------ menu
        public void EnterMenu(bool instant = false)
        {
            StopFlow();
            Time.timeScale = 1f;
            State = GameState.Menu;
            Run = null;
            gates.Clear();
            CurrentSector = _assets.menuSector;
            theme.Apply(CurrentSector, instant ? 0f : 3f);
            environment.SetSector(CurrentSector, rider.S);
            environment.RestyleAll(CurrentSector);
            rider.PlayerControl = false;
            rider.BaseSpeed = 9f;
            Core.Autopilot = true;
            TutorialText = null;
            AudioDirector.I.PlayMusic(_assets.menuBase, _assets.menuDrive, instant ? 1f : 3f);
            AudioDirector.I.KeySemitones = CurrentSector.keySemitones;
            HapticsBridge.I.StopAll();
            HapticsBridge.I.WheelSpring(60);
            ui.ShowMenu();
        }

        public void StartRun(int startSector = 0)
        {
            StopFlow();
            HapticsBridge.I.StopAll();
            int seed = Random.Range(1, int.MaxValue);
            Run = new RunState(seed, Settings.difficulty);
            Run.IntegrityChanged += i => ui.OnIntegrity(i);
            _nextSeed = seed;
            _lastTarget = 0;
            AudioDirector.I.Ui(_assets.uiStart, 0.9f);
            rig.Recenter();
            _flow = StartCoroutine(SectorFlow(Mathf.Clamp(startSector, 0, _assets.sectors.Length - 1), false));
        }

        void StopFlow()
        {
            if (_flow != null) StopCoroutine(_flow);
            _flow = null;
        }

        // ------------------------------------------------------------------ sector flow
        IEnumerator SectorFlow(int index, bool restart)
        {
            Run.sectorIndex = index;
            var def = _assets.sectors[index];
            bool newSector = CurrentSector != def;
            CurrentSector = def;
            if (!restart) Run.BeginSector(def.title);
            SectorTime = 0f;

            float speedScale = Settings.difficulty == Difficulty.Easy ? 0.85f : 1f;
            rider.BaseSpeed = def.baseSpeed * speedScale;
            rider.PlayerControl = false;
            Core.Autopilot = false;
            _path.Curvature = def.pathCurvature;

            if (newSector)
            {
                // the spectral veil marks the border: everything changes as we fly through it
                // the world itself is rebuilt when the veil is crossed (placed early by SectorClearFlow when possible)
                if (_veilTheme != def || _veilS < rider.S) PlaceVeil(rider.S + 110f, def);
                AudioDirector.I.PlayMusic(def.musicBase, def.musicDrive, 4f);
                AudioDirector.I.KeySemitones = def.keySemitones;
            }
            else
            {
                theme.Apply(def, 0.5f);
            }

            // gates start after the intro run-up
            float intro = 8.5f;
            float startS = rider.S + CoreController.Ahead + rider.BaseSpeed * intro + 30f;
            _gateSpacing = rider.BaseSpeed * def.gateInterval;
            var gen = new GateGenerator(_nextSeed + index * 7919 + (restart ? Random.Range(1, 9999) : 0));
            bool tutorial = index == 0 && !restart;
            var specs = gen.Generate(def, index, startS, _gateSpacing, 0, tutorial);
            gates.Load(def, specs, Core.S);
            _lastTarget = 0;

            State = GameState.Intro;
            AudioDirector.I.Play(_assets.stingerSectorStart, 0.8f);
            ui.ShowIntro(def, index, _assets.sectors.Length, restart);
            HapticsBridge.I.WheelSpring(35);

            float t = 0f;
            while (t < intro - 3.2f)
            {
                t += Time.deltaTime;
                yield return null;
            }
            for (int c = 3; c >= 1; c--)
            {
                Countdown = c;
                ui.SetCountdown(c.ToString());
                AudioDirector.I.Play(_assets.countdownTick, 0.8f);
                yield return new WaitForSeconds(0.9f);
            }
            ui.SetCountdown("ВПЕРЁД");
            AudioDirector.I.Play(_assets.countdownGo, 0.9f);
            Countdown = 0;
            State = GameState.Playing;
            rider.PlayerControl = true;
            ui.ShowHud();
            yield return new WaitForSeconds(0.8f);
            ui.SetCountdown("");
        }

        IEnumerator SectorClearFlow()
        {
            State = GameState.SectorClear;
            var stats = Run.Current;
            stats.time = SectorTime;
            AudioDirector.I.Play(_assets.stingerSectorClear, 0.9f);
            HapticsBridge.I.Play(Run.sectorIndex + 1 == SectorCount ? HapticEvent.RunComplete : HapticEvent.SectorClear);
            MotionPlatform.I.Impulse(-3f, 0f);
            rider.PlayerControl = false;
            ui.ShowSectorClear(stats, Run.sectorIndex, _assets.sectors.Length);
            // the spectral tunnel to the next world appears ahead while the results are shown
            if (Run.sectorIndex + 1 < _assets.sectors.Length)
                PlaceVeil(rider.S + rider.Speed * 4.5f + 90f, _assets.sectors[Run.sectorIndex + 1]);
            yield return new WaitForSeconds(4.5f);
            if (Run.sectorIndex + 1 < _assets.sectors.Length)
                _flow = StartCoroutine(SectorFlow(Run.sectorIndex + 1, false));
            else
                _flow = StartCoroutine(ResultsFlow());
        }

        IEnumerator FailureFlow()
        {
            State = GameState.Failure;
            // Clear after GateField.Tick has finished enumerating its list.
            rider.PlayerControl = false;
            AudioDirector.I.Play(_assets.stingerFailure, 1f);
            ui.ShowFailure();
            yield return new WaitForSeconds(3.5f);
            Run.RestartSector();
            _flow = StartCoroutine(SectorFlow(Run.sectorIndex, true));
        }

        IEnumerator ResultsFlow()
        {
            State = GameState.Results;
            rider.PlayerControl = false;
            rider.BaseSpeed = 10f;
            Core.Autopilot = true;
            gates.Clear();
            HapticsBridge.I.SetTurbulence(false);
            AudioDirector.I.Play(_assets.stingerRunComplete, 1f);
            AudioDirector.I.PlayMusic(_assets.resultsBase, _assets.resultsDrive, 3f);
            CurrentSector = _assets.menuSector;
            PlaceVeil(rider.S + 60f, _assets.menuSector);
            int rank = Board.Submit(Run);
            ui.ShowResults(Run, rank);
            HapticsBridge.I.WheelSpring(60);
            yield break;
        }

        // ------------------------------------------------------------------ per frame
        void Update()
        {
            float dt = Time.deltaTime;
            QualityTuner.Tick(Time.unscaledDeltaTime);
            if (_input == null) return;

            if (_input.Recenter) rig.Recenter();
            if (_input.Pause)
            {
                if (State == GameState.Paused) Resume();
                else if (State == GameState.Playing || State == GameState.Intro) Pause();
            }
            if (State == GameState.Paused) { UpdateCockpit(); return; }

            // rider & core
            bool flying = State == GameState.Playing || State == GameState.Intro;
            rider.Tick(dt, flying ? _input.Throttle : 0f, flying ? _input.Brake : 0f, State == GameState.Menu || State == GameState.Results ? 9f : rider.BaseSpeed);
            if (Core.Autopilot && (State == GameState.Menu || State == GameState.Results))
                Core.AutopilotTarget = Mathf.Sin(Time.time * 0.23f) * 120f + Mathf.Sin(Time.time * 0.61f) * 40f;
            UpdateAssist();
            Core.Tick(dt, _input);
            if (State == GameState.Playing)
            {
                SectorTime += dt;
                Run.totalTime += dt;
                Run.speedSum += rider.Speed;
                Run.speedSamples++;
            }

            gates.Tick(rider.S, Core);
            if (State == GameState.Failure) gates.Clear();
            environment.Tick(rider.S, rider.transform.position);
            UpdateVeil();

            // turbulence
            bool wasTurbulent = InTurbulence;
            InTurbulence = State == GameState.Playing && gates.TurbulenceAt(Core.S);
            if (InTurbulence && !wasTurbulent) HapticsBridge.I.Play(HapticEvent.Turbulence);
            Core.Jitter = Mathf.MoveTowards(Core.Jitter, InTurbulence ? 1f : 0f, dt * 2f);
            HapticsBridge.I.SetTurbulence(InTurbulence);
            AudioDirector.I.SetTurbulence(Core.Jitter);

            // tutorial prompt from the next gate; v2: if the player still holds the wrong colour shortly
            // before the gate, the answer is shown (and the right aperture pulses) so nobody gets stuck
            var next = gates.NextSpec;
            TutorialText = State == GameState.Playing && next != null ? next.tutorial : null;
            if (gates.NextGate != null) gates.NextGate.Assist = AnswerAssist;
            if (TutorialText == null && AnswerAssist && next != null)
                TutorialText = $"Подсказка: нужен <color=#{Spectrum.Hex(next.target)}>{next.target} · {Spectrum.Name(next.target)}</color>";

            // sector complete?
            if (State == GameState.Playing && gates.Remaining == 0 && rider.S > gates.LastGateS + 15f && Time.unscaledTime - _lastCrossTime >= 1.6f)
            {
                StopFlow();
                _flow = StartCoroutine(SectorClearFlow());
            }

            Feedback(dt);
            UpdateCockpit();
        }

        /// <summary>True while the answer of the next gate is being revealed.</summary>
        public bool AnswerAssist { get; private set; }

        void UpdateAssist()
        {
            Core.AssistWeight = 0f;
            AnswerAssist = false;
            var g = gates.NextGate;
            if (State != GameState.Playing || g == null || g.Resolved) return;
            float dist = g.Spec.s - Core.S;
            // answer: ~2.6 s before the gate with the wrong gear engaged
            float secs = dist / Mathf.Max(1f, rider.Speed);
            AnswerAssist = secs < 2.6f && dist > 0f && Core.ColorIndex != g.Spec.target;

            if (dist > 32f || dist < -0.5f) return;
            float t = Time.time - g.SpawnTime;
            float best = 999f, bestAngle = 0f;
            for (int k = 0; k < GateGenerator.Slots; k++)
            {
                int c = g.Spec.slots[k];
                if (c == 0) continue;
                float ang = Mathf.DeltaAngle(0f, k * GateGenerator.SlotAngle + g.RotationAt(t));
                float d = Mathf.Abs(Mathf.DeltaAngle(Core.Angle, ang));
                // apertures of the colour the core already has are preferred (they "attract" from further away)
                float score = c == Core.ColorIndex ? d * 0.6f : d;
                float reach = c == Core.ColorIndex ? 40f : 22f;
                if (d < reach && score < best) { best = score; bestAngle = ang; }
            }
            if (best > 900f) return;
            Core.AssistAngle = bestAngle;
            Core.AssistWeight = Mathf.Lerp(0.8f, 0f, Mathf.InverseLerp(6f, 32f, dist));
        }

        void Feedback(float dt)
        {
            var mp = MotionPlatform.I;
            bool live = State == GameState.Playing || State == GameState.Intro || State == GameState.SectorClear;
            mp.neutral = !live;
            mp.longitudinalAccel = rider.LongitudinalAccel;
            mp.lateralAccel = rider.LateralAccel;
            mp.slopeDeg = rider.Slope;
            mp.swayRate = Core.AngularVelocity;
            mp.bank = State == GameState.Playing ? Mathf.Sin(Core.Angle * Mathf.Deg2Rad) : 0f;
            mp.pedals = State == GameState.Playing ? _input.Throttle - _input.Brake : 0f;
            mp.turbulence = Core.Jitter;
            mp.velocity = rider.Velocity;

            float speed01 = Mathf.InverseLerp(0.45f, 1.75f, rider.SpeedFactor);
            AudioDirector.I.SetEngine(rider.SpeedFactor, State != GameState.Paused);
            float streak01 = Run != null ? Mathf.Clamp01(Run.streak / (float)RunState.ResonanceStreak) : 0f;
            AudioDirector.I.Intensity = State == GameState.Playing ? Mathf.Max(0.35f + 0.5f * speed01, streak01) : 0.25f;
            bool danger = Run != null && State == GameState.Playing && Run.integrity <= 1;
            AudioDirector.I.SetWarning(danger);
            HapticsBridge.I.WheelLeds(State == GameState.Playing ? Mathf.Max(speed01, streak01) : 0f);

            if (speedDust)
            {
                var em = speedDust.emission;
                em.rateOverTime = Mathf.Lerp(20f, 160f, speed01);
                var main = speedDust.main;
                main.simulationSpeed = 1f;
            }
        }

        void UpdateCockpit()
        {
            if (cockpitWheel)
                cockpitWheel.localRotation = _wheelBase * Quaternion.Euler(0f, 0f, -_input.WheelRaw * 450f);
        }

        // ------------------------------------------------------------------ events
        void OnGearChanged(int gear)
        {
            Core.SetColor(gear);
            if (State == GameState.Menu || State == GameState.Results) return;
            AudioDirector.I.Play(_assets.gearShift, 0.7f, Mathf.Pow(2f, (gear - 4) / 12f));
        }

        void OnGateCrossed(Gate gate, GateOutcome outcome, int slot)
        {
            if (Run == null || State != GameState.Playing) return;
            int points = Run.Resolve(outcome, rider.SpeedFactor, gate.Spec.forgiving);
            _lastCrossTime = Time.unscaledTime;
            HapticsBridge.I.Play(HapticEvent.Gate(outcome, Run.streak));
            switch (outcome)
            {
                case GateOutcome.Clean:
                    AudioDirector.I.Chime(gate.Spec.target, 0.9f);
                    AudioDirector.I.Play(_assets.gatePassWhoosh, 0.6f, Random.Range(0.92f, 1.08f));
                    MotionPlatform.I.Impulse(-0.6f, 0f);
                    if (Run.streak % RunState.ResonanceStreak != 0) ui.Toast($"+{points}", Spectrum.Get(gate.Spec.target));
                    if (Run.streak > 0 && Run.streak % RunState.ResonanceStreak == 0)
                    {
                        AudioDirector.I.Play(_assets.resonance, 0.9f);
                        ui.Toast($"РЕЗОНАНС  +{points}", Color.white, true);
                    }
                    break;
                case GateOutcome.WrongColor:
                    AudioDirector.I.Play(_assets.wrongColor, 0.6f);
                    MotionPlatform.I.Impulse(2.5f, Random.Range(-2f, 2f));
                    theme.Hit(0.6f);
                    ui.Toast(gate.Spec.forgiving ? "НЕ ТОТ ЦВЕТ — попробуйте ещё" : "НЕ ТОТ ЦВЕТ", new Color(1f, 0.35f, 0.3f));
                    rider.Penalize(0.15f);
                    break;
                case GateOutcome.Crash:
                    AudioDirector.I.Play(_assets.crash, 0.6f);
                    float side = Mathf.Sin(Core.Angle * Mathf.Deg2Rad);
                    HapticsBridge.I.WheelCollision(side);
                    MotionPlatform.I.Impulse(5f, side * 4f);
                    theme.Hit(1f);
                    rig.Shake(0.5f);
                    rider.Penalize(0.35f);
                    if (impactSparks)
                    {
                        impactSparks.transform.position = Core.transform.position;
                        impactSparks.Emit(60);
                    }
                    ui.Toast(gate.Spec.forgiving ? "СТЕНА — ищите цветной проём" : "СТОЛКНОВЕНИЕ", new Color(1f, 0.25f, 0.2f));
                    break;
            }
            _lastTarget = gate.Spec.target;
            if (Run.integrity <= 0 && State == GameState.Playing)
            {
                StopFlow();
                _flow = StartCoroutine(FailureFlow());
            }
        }

        // ------------------------------------------------------------------ pause
        public void Pause()
        {
            _beforePause = State;
            State = GameState.Paused;
            Time.timeScale = 0f;
            MotionPlatform.I.neutral = true;
            HapticsBridge.I.StopAll();
            AudioDirector.I.SilenceLoops();
            AudioListener.pause = false;
            ui.ShowPause();
        }

        public void Resume()
        {
            State = _beforePause;
            Time.timeScale = 1f;
            ui.HidePause();
        }

        public void QuitToMenu()
        {
            Time.timeScale = 1f;
            EnterMenu();
        }

        public void QuitGame()
        {
            Settings.Save();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // ------------------------------------------------------------------ veil between sectors
        void BuildVeil()
        {
            _veil = new GameObject("SpectralVeil").transform;
            _veil.SetParent(worldRoot, false);
            for (int i = 0; i < Spectrum.Count; i++)
            {
                var ring = new GameObject("Band" + i);
                ring.transform.SetParent(_veil, false);
                ring.transform.localPosition = new Vector3(0, 0, i * 1.2f);
                ring.AddComponent<MeshFilter>().sharedMesh = MeshFactory.Ring(7.5f + i * 0.35f, 7.75f + i * 0.35f, 96);
                var r = ring.AddComponent<MeshRenderer>();
                r.sharedMaterial = _assets.glowMaterial;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var mpb = new MaterialPropertyBlock();
                mpb.SetColor("_Color", Spectrum.Glow(i + 1, 2.6f));
                r.SetPropertyBlock(mpb);
            }
            var sheet = new GameObject("Sheet");
            sheet.transform.SetParent(_veil, false);
            sheet.AddComponent<MeshFilter>().sharedMesh = MeshFactory.Disc(7.5f, 96);
            _veilSheet = sheet.AddComponent<MeshRenderer>();
            _veilSheet.sharedMaterial = _assets.hologramMaterial;
            _veilSheet.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _veil.gameObject.SetActive(false);
        }

        SectorDefinition _veilTheme;
        MeshRenderer _veilSheet;

        void PlaceVeil(float s, SectorDefinition def)
        {
            _veilS = s;
            _veilCrossed = false;
            _veilTheme = def;
            var pose = _path.Pose(s);
            _veil.SetPositionAndRotation(pose.position, pose.rotation);
            PlaceTunnel();
            // faint tinted membrane: the coloured rings carry the light, the sheet only hints at the new world
            var mpb = new MaterialPropertyBlock();
            mpb.SetColor("_Color", def.architectureGlow * 0.12f);
            _veilSheet.SetPropertyBlock(mpb);
            _veil.gameObject.SetActive(true);
        }

        void UpdateVeil()
        {
            if (_veilS < 0f) return;
            if (!_veilCrossed && rider.S > _veilS - 5f)
            {
                _veilCrossed = true;
                theme.Apply(_veilTheme, 3.5f);
                theme.WorldShift(1f);
                environment.Transition(_veilTheme, rider.S);
                WarpBurst();
                AudioDirector.I.Play(_assets.gatePassWhoosh, 1f, 0.7f);
                MotionPlatform.I.Impulse(-2f, 0f);
            }
            AnimateTunnel();
            if (rider.S > _veilS + 30f)
            {
                _veil.gameObject.SetActive(false);
                foreach (var r in _tunnel) r.gameObject.SetActive(false);
                _veilS = -1f;
            }
        }

        // ---- v2: a tunnel of spectral rings leads into the veil, spinning and breathing
        readonly List<Transform> _tunnel = new List<Transform>();
        const int TunnelRings = 16;
        const float TunnelStep = 9f;

        void BuildTunnel()
        {
            var mesh = MeshFactory.Ring(9.2f, 9.75f, 96);
            var tick = MeshFactory.Ring(10.3f, 10.45f, 12);
            for (int i = 0; i < TunnelRings; i++)
            {
                var go = new GameObject("TunnelRing" + i);
                go.transform.SetParent(worldRoot, false);
                go.AddComponent<MeshFilter>().sharedMesh = i % 2 == 0 ? mesh : tick;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = _assets.glowMaterial;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var mpb = new MaterialPropertyBlock();
                mpb.SetColor("_Color", Spectrum.Glow(1 + i % Spectrum.Count, 3.2f));
                r.SetPropertyBlock(mpb);
                go.SetActive(false);
                _tunnel.Add(go.transform);
            }
        }

        void PlaceTunnel()
        {
            for (int i = 0; i < _tunnel.Count; i++)
            {
                var pose = _path.Pose(_veilS - (TunnelRings - i) * TunnelStep);
                _tunnel[i].SetPositionAndRotation(pose.position, pose.rotation);
                _tunnel[i].gameObject.SetActive(true);
            }
        }

        void AnimateTunnel()
        {
            float t = Time.time;
            for (int i = 0; i < _tunnel.Count; i++)
            {
                var tr = _tunnel[i];
                if (!tr.gameObject.activeSelf) continue;
                var pose = _path.Pose(_veilS - (TunnelRings - i) * TunnelStep);
                float spin = t * (i % 2 == 0 ? 25f : -40f) + i * 11f;
                tr.rotation = pose.rotation * Quaternion.Euler(0, 0, spin);
                // rings ahead of the rider breathe; those just passed swell and fade away behind
                float d = _veilS - (TunnelRings - i) * TunnelStep - rider.S;
                float s = 1f + 0.06f * Mathf.Sin(t * 3f + i * 0.7f) + (d < 0f ? -d * 0.04f : 0f);
                tr.localScale = Vector3.one * s;
            }
            if (_veil.gameObject.activeSelf)
            {
                for (int i = 0; i < _veil.childCount; i++)
                    _veil.GetChild(i).localRotation = Quaternion.Euler(0, 0, t * (12f + i * 4f) * (i % 2 == 0 ? 1 : -1));
            }
        }

        void WarpBurst()
        {
            if (!speedDust) return;
            var ep = new ParticleSystem.EmitParams();
            for (int i = 0; i < 260; i++)
            {
                var dir = Random.onUnitSphere;
                ep.position = rider.transform.position + rider.transform.forward * Random.Range(10f, 60f) + dir * Random.Range(4f, 14f);
                ep.velocity = rider.transform.forward * Random.Range(-30f, -10f) + dir * 3f;
                ep.startColor = Spectrum.Get(1 + i % Spectrum.Count) * 1.6f;
                ep.startSize = Random.Range(0.08f, 0.25f);
                ep.startLifetime = Random.Range(0.8f, 1.8f);
                speedDust.Emit(ep, 1);
            }
        }

        void OnOriginShift(Vector3 delta)
        {
            worldRoot.position -= delta;
            Core.ClearTrail();
        }

        void OnApplicationQuit() => Settings.Save();
    }
}
