using System;
using UnityEngine;
#if SPECTRA_BHAPTICS
using Bhaptics.SDK2;
#endif

namespace Spectra
{
    // Seven existing SPECTRA vest clips. The portal ID of the double pulse is historical.
    public static class HapticEvent
    {
        public const string GatePass="gate_pass", WrongColor="low_integrity", Collision="collision",
            Resonance="resonance", Turbulence="turbulence", SectorClear="sector_clear", RunComplete="run_complete";

        public sealed class Cue
        {
            public readonly string id, name, rule;
            public readonly float gain, duration;
            // The baked-in vest tracks have very different peaks (11..100).
            public Cue(string id, string name, string rule, int peak, float duration=1f)
            {
                this.id=id; this.name=name; this.rule=rule;
                gain=100f/peak; this.duration=duration;
            }
        }
        public static readonly Cue[] All = {
            new Cue(GatePass,"Чистый проход","Верный проём и цвет. На каждом четвёртом подряд — резонанс.",100),
            new Cue(WrongColor,"Ошибка цвета","Ядро в проёме, но цвет Ядра или проёма неверен. Двойной пульс.",30,1.8f),
            new Cue(Collision,"Удар о стену","Ядро вне проёма или отклонение от центра больше 13,5°. Удар спереди.",100),
            new Cue(Resonance,"Резонанс","Каждый четвёртый чистый проход подряд. Волна снизу вверх.",96,0.85f),
            new Cue(Turbulence,"Турбулентность","Один раз за 70 м до шестых Врат каждого сектора. Дрожь.",11),
            new Cue(SectorClear,"Сектор пройден","После последних Врат секторов 1–4. Короткая волна.",31),
            new Cue(RunComplete,"Финиш","После последних Врат пятого сектора. Длинная волна слева направо.",45)
        };
        public static string Gate(GateOutcome outcome,int streak) =>
            outcome==GateOutcome.Crash ? Collision : outcome==GateOutcome.WrongColor ? WrongColor :
            streak>0 && streak%RunState.ResonanceStreak==0 ? Resonance : GatePass;
    }

    public class HapticsBridge : MonoBehaviour
    {
        public static HapticsBridge I { get; private set; }
        public readonly float[] vestFront=new float[8], vestBack=new float[8], hands=new float[2];
        public string LastEvent {get; private set;}="—";
        public float LastEventTime {get; private set;}=-10;
        public string Status {get; private set;}="Проверка жилета";
        public string Result {get; private set;}="Выберите эффект";
        public bool VestAvailable {get; private set;}
        public int Sequence {get; private set;}
        bool _haptics=true, _ffb=true, _bumpy;
        float _poll, _power=1f;
        int _request=-1;
        bool _confirmed, _local;
        Coroutine _pattern;
        readonly int[] _motors = new int[32];

        void Awake()
        {
            if (I!=null && I!=this) { Destroy(gameObject); return; }
            I=this;
        }
        public void Configure(GameSettings s)
        {
            if (_local!=s.localVest || !Mathf.Approximately(_power,s.vestPower)) StopRequest();
            _local=s.localVest;
            _haptics=s.haptics;
            _power=Mathf.Clamp01(s.vestPower);
            _ffb=s.wheelForceFeedback;
            if (!_haptics || _power<=0) StopAll();
            CheckVest();
        }

        void CheckVest()
        {
            VestAvailable=false;
            if (AutoTest.Enabled) { Status="Симуляция"; return; }
#if SPECTRA_BHAPTICS
            try
            {
                VestAvailable=BhapticsLibrary.IsConnect(PositionType.Vest);
                Status=VestAvailable ? "Жилет подключён" : "Жилет не найден";
            }
            catch(Exception e) { Status="Ошибка SDK · "+e.GetType().Name; }
#else
            Status="SDK отсутствует";
#endif
            if (!_haptics || _power<=0) Status="Вибрация выключена";
        }

        public void Play(string id)
        {
            var cue=System.Array.Find(HapticEvent.All,x=>x.id==id);
            if(cue==null) { Debug.LogError("[Vest] Unknown cue "+id); return; }
            LastEvent=id;
            LastEventTime=Time.unscaledTime;
            Sequence++;
            _confirmed=false;
            Visualize(id,_haptics ? _power : 0f);
            if (AutoTest.Enabled) Result="Симуляция";
            else if (!_haptics || _power<=0) Result="Вибрация выключена";
            else
            {
#if SPECTRA_BHAPTICS
                try
                {
                    // Do not block on a stale device list. Previous commands never stack.
                    StopRequest();
                    if (!_local) _request=BhapticsLibrary.Play(id,0,cue.gain*_power,cue.duration,0f,0f);
                    if (_request<0)
                    {
                        if (!_local) Debug.LogWarning("[Vest] SDK rejected "+id+"; trying vest motors");
                        _pattern=StartCoroutine(LocalPattern(id));
                    }
                    else Result="Запрос SDK "+_request;
                }
                catch(Exception e) { Result="Ошибка SDK · "+e.GetType().Name; Debug.LogWarning("[Vest] "+e); }
#else
                Result="SDK отсутствует";
#endif
            }
            Debug.Log($"[Vest] seq={Sequence} id={id} power={_power:F2} gain={cue.gain:F2} local={_local} vest={VestAvailable} result={Result}");
        }
        // Each pose uses the 32-index SDK vest grid. Paired rows also work on X16.
        public static int Steps(string id) => id==HapticEvent.RunComplete ? 8 :
            id==HapticEvent.Turbulence ? 6 : id==HapticEvent.Resonance ? 4 :
            id==HapticEvent.WrongColor ? 3 : id==HapticEvent.Collision ? 1 : 2;

        public static int MotorFrame(string id,int step,int[] motors,float power)
        {
            int level=Mathf.RoundToInt(Mathf.Clamp01(power)*100);
            for(int i=0;i<32;i++)
            {
                int col=i%4, row=(i%16)/4;
                bool front=i<16, on;
                switch(id)
                {
                    case HapticEvent.GatePass: on=front==(step==0); break;
                    case HapticEvent.WrongColor: on=step!=1 && front && row<2; break;
                    case HapticEvent.Collision: on=front; break;
                    case HapticEvent.Resonance: on=row==3-step; break;
                    case HapticEvent.Turbulence: on=(col+row/2+step)%2==0; break;
                    case HapticEvent.SectorClear: on=(col==1 || col==2)==(step==0); break;
                    case HapticEvent.RunComplete: on=col==step%4; break;
                    default: on=false; break;
                }
                motors[i]=on ? level : 0;
            }
            return id==HapticEvent.Collision ? 600 : id==HapticEvent.WrongColor ? 190 :
                id==HapticEvent.Turbulence ? 155 : id==HapticEvent.SectorClear ? 340 :
                id==HapticEvent.Resonance ? 300 : id==HapticEvent.RunComplete ? 285 : 215;
        }

#if SPECTRA_BHAPTICS
        System.Collections.IEnumerator LocalPattern(string id)
        {
            for(int frame=0;frame<Steps(id);frame++)
            {
                int ms=MotorFrame(id,frame,_motors,_power);
                if (id!=HapticEvent.WrongColor || frame!=1)
                {
                    try
                    {
                        _confirmed=false;
                        _request=BhapticsLibrary.PlayMotors((int)PositionType.Vest,_motors,ms);
                        Result=_request<0 ? "SDK отклонил запрос" : "Моторы · запрос "+_request;
                    }
                    catch(Exception e)
                    {
                        _request=-1;
                        Result="Ошибка моторов";
                        Debug.LogWarning("[Vest] motors "+e.Message);
                    }
                    if (_request<0) { Debug.LogWarning("[Vest] motor command failed "+id); yield break; }
                }
                yield return new WaitForSecondsRealtime(ms/1000f);
            }
            _pattern=null;
        }
#endif
        void StopRequest()
        {
            if (_pattern!=null) { StopCoroutine(_pattern); _pattern=null; }
#if SPECTRA_BHAPTICS
            if(_request>=0 && !AutoTest.Enabled)
                try { BhapticsLibrary.StopInt(_request); } catch(Exception e) { Debug.LogWarning("[Vest] Stop "+e.Message); }
#endif
            _request=-1;
        }

        public void SetTurbulence(bool on)
        {
            if (_bumpy==on) return;
            _bumpy=on;
            if (AutoTest.Enabled) return;
            var w=Wheel;
            if(w!=null && _ffb)
                try { if(on) w.PlayBumpyRoadEffect(35); else w.StopBumpyRoadEffect(); } catch {}
        }
        public void StopAll()
        {
            StopRequest();
            SetTurbulence(false);
            var w=Wheel;
            if(w!=null) try { w.StopBumpyRoadEffect(); w.StopConstantForce(); } catch {}
        }

        // ------------------------------------------------------------------ wheel
        static LogitechG29.Runtime.LogitechG29 Wheel
        {
            get
            {
                if(AutoTest.Enabled) return null;
                try { return LogitechG29.Runtime.LogitechG29.Current; } catch { return null; }
            }
        }

        /// <summary>Centring spring; stronger in menus.</summary>
        public void WheelSpring(int strength)
        {
            var w = Wheel;
            if (w == null || !_ffb) return;
            try { w.PlaySpringForce(0, Mathf.Clamp(strength, 0, 100), Mathf.Clamp(strength, 0, 100)); } catch { }
        }

        public void WheelCollision(float side)
        {
            var w = Wheel;
            if (w == null || !_ffb) return;
            try
            {
                w.PlayFontalCollisionForce(70);
                if (Mathf.Abs(side) > 0.1f) w.PlaySideCollisionForce(Mathf.RoundToInt(Mathf.Clamp(side, -1f, 1f) * 60f));
            }
            catch { }
        }

        /// <summary>Rev-LEDs on the G29 rim show the speed / resonance streak.</summary>
        public void WheelLeds(float value01)
        {
            var w = Wheel;
            if (w == null) return;
            try { w.PlayLeds(value01 * 100f, 10f, 95f); } catch { }
        }


        void Update()
        {
            float dt=Time.unscaledDeltaTime;
            if((_poll-=dt)<=0) { _poll=0.6f; CheckVest(); }
#if SPECTRA_BHAPTICS
            if(_request>=0 && !_confirmed && Time.unscaledTime-LastEventTime<0.55f)
            {
                try
                {
                    if(BhapticsLibrary.IsPlayingByRequestId(_request))
                    {
                        _confirmed=true;
                        Result="SDK воспроизводит · "+_request;
                        Debug.Log($"[Vest] playback={_request} id={LastEvent} vest={VestAvailable}");
                    }
                }
                catch(Exception e) { _confirmed=true; Debug.LogWarning("[Vest] query "+e.Message); }
            }
#endif
            for(int i=0;i<8;i++)
            {
                vestFront[i]=Mathf.MoveTowards(vestFront[i],0f,dt*1.6f);
                vestBack[i]=Mathf.MoveTowards(vestBack[i],0f,dt*1.6f);
            }
        }
        // Schematic cue preview only. Never use this as hardware telemetry.
        void Visualize(string id,float k)
        {
            for(int i=0;i<8;i++)
            {
                vestFront[i]=id==HapticEvent.WrongColor && i!=0 && i!=1 && i!=5 ? 0f : k;
                vestBack[i]=id==HapticEvent.WrongColor || id==HapticEvent.Collision ? 0f : k;
            }
        }
        void OnApplicationQuit()=>StopAll();
    }
}
