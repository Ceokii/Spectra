using System;
using UnityEngine;

namespace Spectra
{
    /// <summary>
    /// The player's cockpit travelling along the path. Owns speed, distance and the physical cues
    /// that feed the motion platform. Implements a floating origin to keep VR precision.
    /// </summary>
    public class Rider : MonoBehaviour
    {
        public TrackPath Path { get; private set; }
        public float S { get; private set; }
        public float Speed { get; private set; }
        public float BaseSpeed { get; set; } = 18f;
        public float LongitudinalAccel { get; private set; }
        public float LateralAccel { get; private set; }
        public float Slope { get; private set; }
        public Vector3 Velocity { get; private set; }
        public bool PlayerControl { get; set; }
        public float SpeedFactor => BaseSpeed <= 0 ? 1 : Speed / BaseSpeed;

        public event Action<Vector3> OriginShifted;

        const float MaxBoost = 1.75f;     // throttle -> 175% of base speed
        const float MinBrake = 0.45f;     // brake -> 45% of base speed
        const float ShiftDistance = 1200f;

        float _accelSmooth;
        float _slowdown;   // temporary speed penalty after a crash (0..1)

        public void Init(TrackPath path, float startS)
        {
            Path = path;
            S = startS;
            Speed = BaseSpeed;
            Place();
        }

        public void Penalize(float amount) => _slowdown = Mathf.Max(_slowdown, amount);

        /// <summary>Instant speed set (sector intros).</summary>
        public void SetSpeed(float v) => Speed = v;

        public void Tick(float dt, float throttle, float brake, float autoTarget = -1f)
        {
            if (Path == null) return;
            float target;
            if (PlayerControl)
            {
                target = BaseSpeed;
                target += throttle * (MaxBoost - 1f) * BaseSpeed;
                target -= brake * (1f - MinBrake) * BaseSpeed;
            }
            else target = autoTarget >= 0 ? autoTarget : BaseSpeed * 0.5f;

            _slowdown = Mathf.MoveTowards(_slowdown, 0f, dt * 0.35f);
            target *= 1f - _slowdown;
            float rate = target > Speed ? 7f : 13f;   // m/s^2
            float prev = Speed;
            Speed = Mathf.MoveTowards(Speed, target, rate * dt);
            float a = (Speed - prev) / Mathf.Max(dt, 1e-4f);
            _accelSmooth = Mathf.Lerp(_accelSmooth, a, 1f - Mathf.Exp(-dt * 6f));
            LongitudinalAccel = _accelSmooth;

            S += Speed * dt;
            Path.EnsureLength(S + 800f);
            Path.Trim(S - 400f);
            Path.Curvatures(S, out float yawRate, out float pitch);
            // centripetal acceleration v^2 * k  (k = yaw rate in rad/m); + = pushed to the left in a right turn -> lateral +right
            LateralAccel = -Speed * Speed * yawRate * Mathf.Deg2Rad;
            Slope = pitch;
            Place();

            if (transform.position.sqrMagnitude > ShiftDistance * ShiftDistance)
            {
                var delta = transform.position;
                Path.Shift(delta);
                Place();
                OriginShifted?.Invoke(delta);
            }
        }

        void Place()
        {
            var pose = Path.Pose(S);
            Velocity = pose.rotation * Vector3.forward * Speed;
            transform.SetPositionAndRotation(pose.position, pose.rotation);
        }
    }
}
