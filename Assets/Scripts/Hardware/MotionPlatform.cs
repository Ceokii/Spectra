using System;
using _2DOF;
using Futurift;
using Futurift.DataSenders;
using Futurift.Options;
using UnityEngine;

namespace Spectra
{
    /// <summary>
    /// Motion cueing for the 2-DOF platform (course plugin, memory-mapped file "2DOFMemoryDataGrabber")
    /// and, alternatively, the Futurift capsule (course plugin, UDP).
    ///
    /// Cues (all in Unity vehicle convention: +X pitch = nose down, +Z roll = bank left):
    ///   * longitudinal acceleration -> pitch (throttle leans you back, braking forward)
    ///   * centripetal acceleration of the path -> roll towards the outside of the turn (tilt coordination)
    ///   * slope of the path -> pitch
    ///   * movement of the Core around the ring -> gentle sway
    ///   * turbulence -> band-limited noise
    ///   * impacts / gate passes -> damped impulses
    /// </summary>
    public class MotionPlatform : MonoBehaviour
    {
        public static MotionPlatform I { get; private set; }

        public const float Limit2Dof = 15f;

        // live telemetry for the emulator overlay
        public float Pitch { get; private set; }
        public float Roll { get; private set; }
        public Vector3 SentVelocity { get; private set; }
        public string OutputStatus { get; private set; } = "—";
        public bool Active => _mode != MotionOutputMode.Off && _running;

        // inputs written by the gameplay every frame
        [NonSerialized] public float longitudinalAccel;   // m/s^2
        [NonSerialized] public float lateralAccel;        // m/s^2 (+ = pushed to the right)
        [NonSerialized] public float slopeDeg;            // + = climbing
        [NonSerialized] public float swayRate;            // deg/s of the core on the ring
        [NonSerialized] public float turbulence;          // 0..1
        [NonSerialized] public Vector3 velocity;
        [NonSerialized] public bool neutral = true;       // menus / pause: return to level

        SendingData _twoDof;
        FutuRiftController _futurift;
        MotionOutputMode _mode = MotionOutputMode.Off;
        bool _running;
        float _intensity = 1f;
        [NonSerialized] public float bank, pedals;
        Vector2 _command, _rate;
        public Vector2 TestTarget { get; set; }
        public const float MaxTilt = 13.5f, MaxRate = 18f;
        public float PeakPitch { get; private set; }
        public float PeakRoll { get; private set; }
        public float PeakRate { get; private set; }

        Vector2 _impulse, _impulseVel;      // spring-damper for impacts (x = pitch, y = roll)
        Vector2 _smooth, _smoothVel;
        float _noiseT;

        void Awake()
        {
            if (I != null && I != this) { Destroy(gameObject); return; }
            I = this;
        }

        public void Configure(GameSettings settings)
        {
            _intensity = Mathf.Clamp01(settings.motionIntensity);
            if (AutoTest.Enabled) { _mode = MotionOutputMode.TwoDof; OutputStatus = "Симуляция"; return; }
            _settings = settings;
            if (settings.motionOutput != _mode || !_running)
                StartOutput(settings.motionOutput, settings);
        }

        void StartOutput(MotionOutputMode mode, GameSettings settings)
        {
            StopOutput();
            _mode = mode;
            try
            {
                switch (mode)
                {
                    case MotionOutputMode.TwoDof:
                        _twoDof = new SendingData();
                        _twoDof.ObjectTelemetryData.Reset();
                        _twoDof.SendingStart();
                        OutputStatus = "2-DOF: запись в 2DOFMemoryDataGrabber";
                        _running = true;
                        break;
                    case MotionOutputMode.Futurift:
                        var udp = new UdpOptions { ip = settings.futuriftIp, port = settings.futuriftPort };
                        _futurift = new FutuRiftController(new UdpPortSender(udp));
                        _futurift.Start();
                        OutputStatus = $"Futurift: UDP {udp.ip}:{udp.port}";
                        _running = true;
                        break;
                    default:
                        OutputStatus = "Платформа отключена";
                        break;
                }
            }
            catch (Exception e)
            {
                OutputStatus = "Ошибка вывода: " + e.Message;
                Debug.LogWarning("[SPECTRA] motion output failed: " + e);
                _running = false;
            }
        }

        void StopOutput()
        {
            try
            {
                if (_twoDof != null)
                {
                    _twoDof.ObjectTelemetryData.Reset();
                    System.Threading.Thread.Sleep(SendingData.WAIT_TIME * 2);   // let the writer publish the zero pose
                    _twoDof.SendingStop();
                }
            }
            catch (Exception e) { Debug.LogWarning("[SPECTRA] 2DOF stop: " + e.Message); }
            try
            {
                if (_futurift != null)
                {
                    _futurift.Pitch = 0;
                    _futurift.Roll = 0;
                    _futurift.Stop();
                }
            }
            catch (Exception e) { Debug.LogWarning("[SPECTRA] Futurift stop: " + e.Message); }
            _twoDof = null;
            _futurift = null;
            _running = false;
        }

        /// <summary>Kick the platform: pitch/roll in degrees (before intensity scaling).</summary>
        public void Impulse(float pitchDeg, float rollDeg)
        {
            _impulseVel += new Vector2(pitchDeg, rollDeg) * 14f;
        }

        // ---- watchdog: the course plugin writes from its own thread; if that thread dies (e.g. the shared
        // memory could not be opened) nothing would reach x-dof Emulator any more, so it is restarted.
        static readonly System.Reflection.FieldInfo ThreadField =
            typeof(SendingData).GetField("_thread", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        float _watchdog;
        GameSettings _settings;
        public int Restarts { get; private set; }

        void Watchdog(float dt)
        {
            _watchdog -= dt;
            if (_watchdog > 0f || _mode != MotionOutputMode.TwoDof || _twoDof == null || _settings == null) return;
            _watchdog = 2f;
            var th = ThreadField?.GetValue(_twoDof) as System.Threading.Thread;
            if (th != null && th.IsAlive) return;
            Restarts++;
            Debug.LogWarning("[SPECTRA] 2-DOF writer thread is not running, restarting (" + Restarts + ")");
            StartOutput(MotionOutputMode.TwoDof, _settings);
            OutputStatus += $"  (перезапуск {Restarts})";
        }

        void LateUpdate()
        {
            float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
            Watchdog(dt);
            Step(dt);
        }

        void Step(float dt)
        {
            // Limit displacement even after a render hitch.
            dt = Mathf.Min(dt, 1f/24f);
            bool two = _mode == MotionOutputMode.TwoDof;
            Vector2 target = two && neutral ? TestTarget : Vector2.zero;
            if (!neutral)
            {
                float pitch = -longitudinalAccel * 0.9f - slopeDeg * 0.8f;
                float roll = lateralAccel * 0.9f - swayRate * 0.012f;
                if (two)
                {
                    pitch = -longitudinalAccel * 1.6f - slopeDeg * 2.25f - 3.5f * pedals;
                    roll = lateralAccel * 2.8f - 10.5f * bank - swayRate * 0.016f;
                }
                _noiseT += dt * (6f + 10f * turbulence);
                pitch += (Mathf.PerlinNoise(_noiseT, 0.37f) - 0.5f) * 8f * turbulence;
                roll += (Mathf.PerlinNoise(0.71f, _noiseT * 1.13f) - 0.5f) * 9f * turbulence;
                target = new Vector2(pitch, roll);
            }

            // Integrate the spring in bounded steps. No unstable kick after a frame stall.
            int count = Mathf.CeilToInt(dt * 120f);
            float step = dt / count;
            for (int i = 0; i < count; i++)
            {
                _impulseVel += (-140f * _impulse - 12f * _impulseVel) * step;
                _impulse += _impulseVel * step;
            }
            _smooth = Vector2.SmoothDamp(_smooth, target, ref _smoothVel, 0.22f, 120f, dt);
            Vector2 final = (_smooth + _impulse * (two ? 2.8f : 1f)) * _intensity;
            if (two)
            {
                Vector2 prev = _command;
                Vector2 goal = Vector2.ClampMagnitude(final, MaxTilt * _intensity);
                var next = Vector2.SmoothDamp(prev, goal, ref _rate, 0.18f, MaxRate * 1.4f, dt);
                _command = Vector2.ClampMagnitude(Vector2.MoveTowards(prev,next,MaxRate*dt),MaxTilt);
                if (float.IsNaN(_command.sqrMagnitude) || float.IsInfinity(_command.sqrMagnitude))
                {
                    _command = Vector2.MoveTowards(prev,Vector2.zero,MaxRate*dt);
                    _rate = _smooth = _smoothVel = _impulse = _impulseVel = Vector2.zero;
                }
                Pitch = _command.x;
                Roll = _command.y;
                PeakRate = Mathf.Max(PeakRate,(_command-prev).magnitude/dt);
                PeakPitch = Mathf.Max(PeakPitch,Mathf.Abs(Pitch));
                PeakRoll = Mathf.Max(PeakRoll,Mathf.Abs(Roll));
            }
            else
            {
                _command = _rate = Vector2.zero;
                Pitch = SoftClamp(final.x,18f);
                Roll = SoftClamp(final.y,18f);
            }
            SentVelocity = neutral ? Vector3.zero : velocity;

            if (_twoDof != null)
            {
                _twoDof.ObjectTelemetryData.Angles = new Vector3(Pitch, 0f, Roll);
                _twoDof.ObjectTelemetryData.Velocity = SentVelocity;
            }
            if (_futurift != null)
            {
                _futurift.Pitch = Pitch;
                _futurift.Roll = Roll;
            }
        }

        // Same calculation as LateUpdate, with deterministic controller inputs and no output thread.
        internal void CheckMotion()
        {
            if (!AutoTest.Enabled || _twoDof!=null || _futurift!=null) return;
            foreach(int hz in new[]{60,90,120})
            {
                float dt=1f/hz;
                void ResetProbe()
                {
                    _command=_rate=_smooth=_smoothVel=_impulse=_impulseVel=Vector2.zero;
                    longitudinalAccel=lateralAccel=slopeDeg=swayRate=turbulence=bank=pedals=0;
                    Pitch=Roll=PeakPitch=PeakRoll=PeakRate=0;
                    neutral=false;
                }
                void Advance()
                {
                    Step(dt);
                    if(!(Pitch*Pitch+Roll*Roll<=MaxTilt*MaxTilt+0.01f && PeakRate<=MaxRate+0.02f))
                        throw new InvalidOperationException("2DOF limit violation");
                }
                float Pedal(bool throttle)
                {
                    ResetProbe();
                    float speed=15;
                    pedals=throttle ? 1f : -1f;
                    for(int i=0;i<3*hz;i++)
                    {
                        float before=speed;
                        speed=Mathf.MoveTowards(speed,throttle ? 26.25f : 6.75f,(throttle ? 7 : 13)*dt);
                        longitudinalAccel=Mathf.Lerp(longitudinalAccel,(speed-before)/dt,1-Mathf.Exp(-dt*6));
                        Advance();
                    }
                    return PeakPitch;
                }
                float gas=Pedal(true), brake=Pedal(false);
                ResetProbe();
                bank=1f;
                for(int i=0;i<hz*2;i++) Advance();
                float held=Roll;
                bank=-1f;
                for(int i=0;i<hz*2;i++) Advance();
                float opposite=Roll;
                neutral=true;
                for(int i=0;i<hz*3;i++) Advance();
                if(held>-10 || opposite<10 || Mathf.Abs(Roll)>0.01f || gas<10 || brake<7)
                    throw new InvalidOperationException("2DOF response test");
                Debug.Log($"[BENCH] hz={hz} gas={gas:F2} brake={brake:F2} held={held:F2}/{opposite:F2} neutral={Roll:F3} PASS");
                ResetProbe();
                neutral=true;
            }
        }

        /// <summary>tanh-shaped limit: linear around 0, never exceeds the mechanical range.</summary>
        static float SoftClamp(float v, float limit)
        {
            float x = v / limit;
            return limit * (float)Math.Tanh(x);
        }

        void OnApplicationQuit() => StopOutput();
        void OnDestroy() => StopOutput();
    }
}
