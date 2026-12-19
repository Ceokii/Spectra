using System;
using LogitechG29.Sample.Input;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Spectra
{
    public enum InputSource { Keyboard, Gamepad, Wheel }

    /// <summary>
    /// One place that merges Logitech G29 (wheel, pedals, H-shifter), gamepad and keyboard.
    /// G29 values come from the course plugin (InputControllerReader), the rest from the Input System.
    /// </summary>
    public class SpectraInput : MonoBehaviour
    {
        public static SpectraInput I { get; private set; }

        InputControllerReader _wheel;

        // ---- gameplay
        public InputSource Source { get; private set; } = InputSource.Keyboard;
        public bool WheelConnected { get; private set; }
        public bool ShifterUsed { get; private set; }
        /// <summary>Absolute ring angle request in degrees when a wheel or a stick points somewhere, else NaN.</summary>
        public float AbsoluteAngle { get; private set; } = float.NaN;
        /// <summary>Relative steering (-1..1) for keyboard.</summary>
        public float Steer { get; private set; }
        /// <summary>Raw wheel position (-1..1) for the cockpit yoke visual.</summary>
        public float WheelRaw { get; private set; }
        public float Throttle { get; private set; }
        public float Brake { get; private set; }
        public int Gear { get; private set; }
        public event Action<int> GearChanged;

        // ---- buttons (true only in the frame they went down)
        public bool Confirm { get; private set; }
        public bool Back { get; private set; }
        public bool Pause { get; private set; }
        public bool Recenter { get; private set; }
        public bool ToggleDebug { get; private set; }
        public int NavY { get; private set; }   // +1 up, -1 down
        public int NavX { get; private set; }   // +1 right, -1 left
        public bool AnyActivity { get; private set; }

        /// <summary>Ring degrees covered by a full lock of the wheel: ±0.5 steering (= ±225° of the G29) reaches the top.</summary>
        public const float WheelRingScale = 360f;

        static readonly Key[] DigitKeys = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7 };
        static readonly Key[] NumpadKeys = { Key.Numpad1, Key.Numpad2, Key.Numpad3, Key.Numpad4, Key.Numpad5, Key.Numpad6, Key.Numpad7 };

        bool _pedalSigned;   // G29 pedals report -1 (released) .. 1 (pressed) through the course layout
        float _navRepeat;
        int _lastNavX, _lastNavY;
        bool _prevConfirm, _prevBack, _prevPause, _prevRecenter, _prevGearUp, _prevGearDown;
        int _lastShifter;

        void Awake()
        {
            if (I != null && I != this) { Destroy(gameObject); return; }
            I = this;
            var assets = SpectraAssets.I;
            _wheel = assets ? assets.g29Reader as InputControllerReader : null;
        }

        void Update()
        {
            if (AutoTest.Enabled) return;
            var kb = Keyboard.current;
            var gp = Gamepad.current;
            WheelConnected = LogitechG29.Runtime.LogitechG29.Current != null || LogitechG29.Runtime.LogitechG29.All.Count > 0;

            bool confirm = false, back = false, pause = false, recenter = false, gearUp = false, gearDown = false;
            int navX = 0, navY = 0;
            float steer = 0f, throttle = 0f, brake = 0f;
            float absAngle = float.NaN;
            bool activity = false;

            // ---------------- keyboard
            if (kb != null)
            {
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) steer -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) steer += 1f;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) throttle = 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) brake = 1f;
                confirm |= kb.enterKey.isPressed || kb.spaceKey.isPressed || kb.numpadEnterKey.isPressed;
                back |= kb.backspaceKey.isPressed;
                pause |= kb.escapeKey.isPressed;
                recenter |= kb.rKey.isPressed;
                gearUp |= kb.eKey.isPressed;
                gearDown |= kb.qKey.isPressed;
                if (kb.upArrowKey.isPressed || kb.wKey.isPressed) navY = 1;
                if (kb.downArrowKey.isPressed || kb.sKey.isPressed) navY = -1;
                if (kb.leftArrowKey.isPressed || kb.aKey.isPressed) navX = -1;
                if (kb.rightArrowKey.isPressed || kb.dKey.isPressed) navX = 1;
                for (int g = 1; g <= 7; g++)
                {
                    if (kb[DigitKeys[g - 1]].wasPressedThisFrame || kb[NumpadKeys[g - 1]].wasPressedThisFrame)
                        SetGear(g, InputSource.Keyboard);
                }
                if (kb.digit0Key.wasPressedThisFrame || kb.backquoteKey.wasPressedThisFrame) SetGear(0, InputSource.Keyboard);
                if (kb.f2Key.wasPressedThisFrame) ToggleDebug = true; else ToggleDebug = false;
                if (kb.anyKey.isPressed) { activity = true; Source = InputSource.Keyboard; }
            }

            // ---------------- gamepad
            if (gp != null)
            {
                var stick = gp.leftStick.ReadValue();
                if (stick.magnitude > 0.6f)
                {
                    absAngle = Mathf.Atan2(stick.x, -stick.y) * Mathf.Rad2Deg;
                    activity = true;
                    Source = InputSource.Gamepad;
                }
                throttle = Mathf.Max(throttle, gp.rightTrigger.ReadValue());
                brake = Mathf.Max(brake, gp.leftTrigger.ReadValue());
                confirm |= gp.buttonSouth.isPressed;
                back |= gp.buttonEast.isPressed;
                pause |= gp.startButton.isPressed;
                recenter |= gp.selectButton.isPressed;
                gearUp |= gp.rightShoulder.isPressed;
                gearDown |= gp.leftShoulder.isPressed;
                var dpad = gp.dpad.ReadValue();
                if (dpad.y > 0.5f || stick.y > 0.7f) navY = 1;
                if (dpad.y < -0.5f || stick.y < -0.7f) navY = -1;
                if (dpad.x > 0.5f || stick.x > 0.7f) navX = 1;
                if (dpad.x < -0.5f || stick.x < -0.7f) navX = -1;
                if (gp.wasUpdatedThisFrame && (gp.buttonSouth.isPressed || gp.rightTrigger.ReadValue() > 0.2f))
                {
                    activity = true;
                    Source = InputSource.Gamepad;
                }
            }

            // ---------------- Logitech G29 (course plugin)
            if (_wheel != null && WheelConnected)
            {
                float rawSteer = Mathf.Clamp(_wheel.Steering, -1f, 1f);
                WheelRaw = rawSteer;
                float t = _wheel.Throttle, b = _wheel.Brake;
                if (t < -0.05f || b < -0.05f) _pedalSigned = true;
                if (_pedalSigned) { t = (t + 1f) * 0.5f; b = (b + 1f) * 0.5f; }
                t = Mathf.Clamp01(t);
                b = Mathf.Clamp01(b);
                if (t > 0.04f) throttle = Mathf.Max(throttle, Mathf.InverseLerp(0.04f, 0.95f, t));
                if (b > 0.04f) brake = Mathf.Max(brake, Mathf.InverseLerp(0.04f, 0.95f, b));

                if (Source == InputSource.Wheel || Mathf.Abs(rawSteer) > 0.03f || t > 0.1f)
                {
                    Source = InputSource.Wheel;
                    absAngle = Mathf.Clamp(rawSteer * WheelRingScale, -180f, 180f);
                }

                confirm |= _wheel.SouthButton || _wheel.Return;
                back |= _wheel.EastButton;
                pause |= _wheel.Options || _wheel.Home;
                recenter |= _wheel.Share;
                gearUp |= _wheel.RightShift;
                gearDown |= _wheel.LeftShift;
                var hat = _wheel.HatSwitch;
                if (hat.y > 0.5f) navY = 1;
                if (hat.y < -0.5f) navY = -1;
                if (hat.x > 0.5f) navX = 1;
                if (hat.x < -0.5f) navX = -1;
                if (Mathf.Abs(rawSteer) > 0.12f && navX == 0) navX = rawSteer > 0 ? 1 : -1;

                int shifter = _wheel.Shifter1 ? 1 : _wheel.Shifter2 ? 2 : _wheel.Shifter3 ? 3 : _wheel.Shifter4 ? 4 :
                    _wheel.Shifter5 ? 5 : _wheel.Shifter6 ? 6 : _wheel.Shifter7 ? 7 : 0;
                if (shifter != 0) ShifterUsed = true;
                if (ShifterUsed && shifter != _lastShifter)
                    SetGear(shifter, InputSource.Wheel);
                _lastShifter = shifter;
                if (confirm || Mathf.Abs(rawSteer) > 0.03f) activity = true;
            }

            // ---------------- gear cycling (paddles / Q E / shoulders)
            if (gearUp && !_prevGearUp) SetGear(Gear >= 7 ? 1 : Gear + 1, Source);
            if (gearDown && !_prevGearDown) SetGear(Gear <= 1 ? 7 : Gear - 1, Source);

            Steer = Mathf.Clamp(steer, -1f, 1f);
            AbsoluteAngle = absAngle;
            Throttle = throttle;
            Brake = brake;

            Confirm = confirm && !_prevConfirm;
            Back = back && !_prevBack;
            Pause = pause && !_prevPause;
            Recenter = recenter && !_prevRecenter;
            _prevConfirm = confirm; _prevBack = back; _prevPause = pause; _prevRecenter = recenter;
            _prevGearUp = gearUp; _prevGearDown = gearDown;

            // menu navigation with auto-repeat
            NavX = NavY = 0;
            if (navX != _lastNavX || navY != _lastNavY)
            {
                NavX = navX; NavY = navY;
                _navRepeat = 0.38f;
            }
            else if (navX != 0 || navY != 0)
            {
                _navRepeat -= Time.unscaledDeltaTime;
                if (_navRepeat <= 0f)
                {
                    NavX = navX; NavY = navY;
                    _navRepeat = 0.14f;
                }
            }
            _lastNavX = navX; _lastNavY = navY;
            AnyActivity = activity;
        }

        public void SetGear(int gear, InputSource source)
        {
            gear = Mathf.Clamp(gear, 0, 7);
            if (gear == Gear) return;
            Gear = gear;
            GearChanged?.Invoke(gear);
        }
    }
}
