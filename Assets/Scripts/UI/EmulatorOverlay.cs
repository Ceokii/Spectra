using System;
using System.IO.MemoryMappedFiles;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Spectra
{
    /// <summary>
    /// F2 overlay (desktop window / VR mirror): a software emulator of the mechatronics.
    /// Shows the platform pose computed by the game, reads it back from the 2-DOF shared memory
    /// (proves the course plugin really publishes it), the 16 vest motors, hands, wheel input and LEDs.
    /// </summary>
    public class EmulatorOverlay : MonoBehaviour
    {
        Canvas _canvas;
        RectTransform _sidePlatform, _rearPlatform;
        TextMeshProUGUI _text, _loopback, _event;
        readonly Image[] _front = new Image[8];
        readonly Image[] _back = new Image[8];
        readonly Image[] _hands = new Image[2];
        Image _steerBar, _throttleBar, _brakeBar, _gearImg;
        readonly Image[] _leds = new Image[10];
        bool _visible;
        MemoryMappedFile _mmf;
        float _mmfRetry;
        readonly double[] _readBack = new double[6];

        void Start()
        {
            var a = SpectraAssets.I;
            var go = new GameObject("EmulatorCanvas", typeof(RectTransform));
            go.transform.SetParent(transform, false);
            _canvas = go.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 100;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1f;

            var panel = UIKit.Panel("Emu", go.transform, new Vector2(1f, 1f), new Vector2(-330, -440), new Vector2(620, 840), 0f);
            var c = new Vector2(0.5f, 1f);
            Title(panel, "ЭМУЛЯТОР МЕХАТРОНИКИ", new Vector2(0, -36), a);

            // platform side (pitch) and rear (roll) views
            Title(panel, "ПЛАТФОРМА 2-DOF", new Vector2(0, -86), a, 20, UIKit.InkDim);
            _sidePlatform = Seat(panel, new Vector2(-150, -190), "тангаж", a);
            _rearPlatform = Seat(panel, new Vector2(150, -190), "крен", a);
            _text = Txt(panel, new Vector2(0, -300), new Vector2(560, 60), 20, a);
            _loopback = Txt(panel, new Vector2(0, -350), new Vector2(560, 50), 17, a);

            // vest
            Title(panel, "ЖИЛЕТ  /  СИМУЛЯЦИЯ", new Vector2(0, -400), a, 20, UIKit.InkDim);
            Grid(panel, _front, new Vector2(-150, -480));
            Grid(panel, _back, new Vector2(150, -480));
            for (int i = 0; i < 2; i++)
            {
                var h = UIKit.Box("Hand" + i, panel, c, new Vector2(i == 0 ? -270 : 270, -480), new Vector2(40, 70));
                _hands[i] = h.gameObject.AddComponent<Image>();
                _hands[i].sprite = UIKit.Rounded;
                _hands[i].type = Image.Type.Sliced;
            }
            _event = Txt(panel, new Vector2(0, -560), new Vector2(560, 34), 18, a);

            // input
            Title(panel, "РУЛЬ G29  /  ПЕДАЛИ  /  КПП", new Vector2(0, -605), a, 20, UIKit.InkDim);
            _steerBar = Bar(panel, new Vector2(0, -645), new Vector2(520, 16), a);
            _throttleBar = Bar(panel, new Vector2(-135, -680), new Vector2(250, 14), a);
            _brakeBar = Bar(panel, new Vector2(135, -680), new Vector2(250, 14), a);
            var gearBox = UIKit.Box("Gear", panel, c, new Vector2(0, -730), new Vector2(70, 46));
            _gearImg = gearBox.gameObject.AddComponent<Image>();
            _gearImg.sprite = UIKit.Rounded;
            _gearImg.type = Image.Type.Sliced;
            for (int i = 0; i < _leds.Length; i++)
            {
                var l = UIKit.Box("Led" + i, panel, c, new Vector2(-180 + i * 40, -790), new Vector2(26, 26));
                _leds[i] = l.gameObject.AddComponent<Image>();
                _leds[i].sprite = UIKit.Circle;
            }
            Txt(panel, new Vector2(0, -820), new Vector2(560, 28), 15, a).text = "<color=#8A93A6>F2 — скрыть · светодиоды руля = скорость / серия</color>";
            _canvas.enabled = false;
        }

        void Title(RectTransform p, string s, Vector2 pos, SpectraAssets a, float size = 26, Color? col = null)
        {
            var t = Txt(p, pos, new Vector2(580, 40), size, a);
            t.font = a.displayFont;
            t.text = s;
            t.color = col ?? Color.white;
        }

        TextMeshProUGUI Txt(RectTransform p, Vector2 pos, Vector2 size, float fs, SpectraAssets a)
        {
            var box = UIKit.Box("T", p, new Vector2(0.5f, 1f), pos, size);
            return UIKit.Text(box, "", fs, a.bodyFont, UIKit.Ink);
        }

        RectTransform Seat(RectTransform p, Vector2 pos, string label, SpectraAssets a)
        {
            var holder = UIKit.Box("SeatHolder", p, new Vector2(0.5f, 1f), pos, new Vector2(200, 130));
            var ground = UIKit.Box("Ground", holder, new Vector2(0.5f, 0f), new Vector2(0, 8), new Vector2(180, 4));
            ground.gameObject.AddComponent<Image>().color = new Color(1, 1, 1, 0.25f);
            var pivot = UIKit.Box("Pivot", holder, new Vector2(0.5f, 0f), new Vector2(0, 30), new Vector2(160, 70), new Vector2(0.5f, 0f));
            var baseImg = UIKit.Box("Base", pivot, new Vector2(0.5f, 0f), new Vector2(0, 0), new Vector2(160, 14));
            var bi = baseImg.gameObject.AddComponent<Image>();
            bi.sprite = UIKit.Bar; bi.type = Image.Type.Sliced; bi.color = UIKit.Accent;
            var back = UIKit.Box("Back", pivot, new Vector2(0.5f, 0f), new Vector2(-55, 14), new Vector2(16, 60), new Vector2(0.5f, 0f));
            var bk = back.gameObject.AddComponent<Image>();
            bk.sprite = UIKit.Bar; bk.type = Image.Type.Sliced; bk.color = UIKit.Accent;
            var post = UIKit.Box("Post", holder, new Vector2(0.5f, 0f), new Vector2(0, 10), new Vector2(8, 22), new Vector2(0.5f, 0f));
            post.gameObject.AddComponent<Image>().color = new Color(1, 1, 1, 0.4f);
            var lab = UIKit.Box("L", holder, new Vector2(0.5f, 1f), new Vector2(0, 0), new Vector2(200, 24));
            UIKit.Text(lab, label, 16, a.bodyFont, UIKit.InkDim);
            return pivot;
        }

        void Grid(RectTransform p, Image[] cells, Vector2 pos)
        {
            for (int i = 0; i < 8; i++)
            {
                int col = i % 4, row = i / 4;
                var b = UIKit.Box("M" + i, p, new Vector2(0.5f, 1f), pos + new Vector2(-54 + col * 36, 20 - row * 40), new Vector2(30, 34));
                cells[i] = b.gameObject.AddComponent<Image>();
                cells[i].sprite = UIKit.Rounded;
                cells[i].type = Image.Type.Sliced;
            }
        }

        Image Bar(RectTransform p, Vector2 pos, Vector2 size, SpectraAssets a)
        {
            var bg = UIKit.Box("BarBg", p, new Vector2(0.5f, 1f), pos, size);
            var b = bg.gameObject.AddComponent<Image>();
            b.sprite = UIKit.Bar; b.type = Image.Type.Sliced; b.color = new Color(1, 1, 1, 0.12f);
            var fill = UIKit.Stretch("Fill", bg);
            var f = fill.gameObject.AddComponent<Image>();
            f.sprite = UIKit.Circle;
            f.type = Image.Type.Filled;
            f.fillMethod = Image.FillMethod.Horizontal;
            f.color = UIKit.Accent;
            return f;
        }

        void Update()
        {
            var input = SpectraInput.I;
            if (input != null && input.ToggleDebug) { _visible = !_visible; _canvas.enabled = _visible; }
            if (!_visible) return;

            var mp = MotionPlatform.I;
            _sidePlatform.localRotation = Quaternion.Euler(0, 0, mp.Pitch);       // nose down -> front dips
            _rearPlatform.localRotation = Quaternion.Euler(0, 0, -mp.Roll);
            _text.text = $"тангаж <b>{mp.Pitch:+0.0;-0.0;0.0}°</b>   крен <b>{mp.Roll:+0.0;-0.0;0.0}°</b>   v = {mp.SentVelocity.magnitude:0.0} м/с\n<size=80%><color=#8A93A6>{mp.OutputStatus}</color></size>";
            ReadBack();

            var hp = HapticsBridge.I;
            for (int i = 0; i < 8; i++)
            {
                _front[i].color = Color.Lerp(new Color(1, 1, 1, 0.1f), new Color(1f, 0.85f, 0.2f, 1f), hp.vestFront[i]);
                _back[i].color = Color.Lerp(new Color(1, 1, 1, 0.1f), new Color(1f, 0.85f, 0.2f, 1f), hp.vestBack[i]);
            }
            for (int i = 0; i < 2; i++) _hands[i].color = Color.Lerp(new Color(1, 1, 1, 0.1f), new Color(1f, 0.85f, 0.2f, 1f), hp.hands[i]);
            float ago = Time.unscaledTime - hp.LastEventTime;
            _event.text = ago < 2f ? $"событие: <b>{hp.LastEvent}</b>  {hp.Result}   <color=#8A93A6>{hp.Status}</color>" : $"<color=#8A93A6>{hp.Status}</color>";

            _steerBar.fillOrigin = input.WheelRaw >= 0 ? 0 : 1;
            float steer = float.IsNaN(input.AbsoluteAngle) ? input.Steer : input.AbsoluteAngle / 180f;
            _steerBar.fillAmount = 0.5f + steer * 0.5f;
            _throttleBar.fillAmount = input.Throttle;
            _throttleBar.color = new Color(0.4f, 1f, 0.5f);
            _brakeBar.fillAmount = input.Brake;
            _brakeBar.color = new Color(1f, 0.4f, 0.35f);
            _gearImg.color = input.Gear == 0 ? Color.white : Spectrum.Get(input.Gear);
            var gm = GameManager.I;
            float led = gm != null && gm.State == GameState.Playing ? Mathf.InverseLerp(0.45f, 1.75f, gm.rider.SpeedFactor) : 0f;
            for (int i = 0; i < _leds.Length; i++)
            {
                bool on = led * _leds.Length > i;
                var col = i < 5 ? new Color(0.3f, 1f, 0.4f) : i < 8 ? new Color(1f, 0.85f, 0.2f) : new Color(1f, 0.25f, 0.2f);
                _leds[i].color = on ? col : new Color(1, 1, 1, 0.1f);
            }
        }

        void ReadBack()
        {
            try
            {
                if (_mmf == null)
                {
                    _mmfRetry -= Time.unscaledDeltaTime;
                    if (_mmfRetry > 0f) return;
                    _mmfRetry = 1f;
                    _mmf = MemoryMappedFile.OpenExisting("2DOFMemoryDataGrabber");
                }
                using (var acc = _mmf.CreateViewAccessor(0, 48, MemoryMappedFileAccess.Read))
                    acc.ReadArray(0, _readBack, 0, 6);
                _loopback.text = $"<color=#5CFF8A>●</color> 2DOFMemoryDataGrabber: углы ({_readBack[0]:0.0}, {_readBack[1]:0.0}, {_readBack[2]:0.0})  скорость ({_readBack[3]:0.0}, {_readBack[4]:0.0}, {_readBack[5]:0.0})";
            }
            catch (Exception)
            {
                _mmf = null;
                _loopback.text = "<color=#FF5A5A>●</color> общая память 2DOF не найдена (вывод выключен?)";
            }
        }

        void OnDestroy() => _mmf?.Dispose();
    }
}
