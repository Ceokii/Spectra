using System.Collections.Generic;
using UnityEngine;

namespace Spectra
{
    /// <summary>
    /// Endless procedural flight path sampled every metre. Gentle yaw / pitch only (no roll) so it stays comfortable in VR.
    /// Distances are absolute (s, metres since the start); positions are shifted by the floating origin.
    /// </summary>
    public class TrackPath
    {
        const float Step = 1f;
        const float MaxYawRate = 1f / 380f;      // rad per metre at curvature 1 (turn radius ~380 m)
        const float MaxPitch = 4.5f;             // degrees

        readonly List<Vector3> _pos = new List<Vector3>(8192);
        readonly List<Quaternion> _rot = new List<Quaternion>(8192);
        readonly float[] _phase = new float[6];
        int _baseIndex;          // samples dropped from the front (keeps memory bounded)
        float _yaw, _pitch;

        public float Curvature = 1f;

        public TrackPath(int seed)
        {
            var rng = new System.Random(seed);
            for (int i = 0; i < _phase.Length; i++) _phase[i] = (float)rng.NextDouble() * 100f;
            _pos.Add(Vector3.zero);
            _rot.Add(Quaternion.identity);
        }

        public float Length => (_baseIndex + _pos.Count - 1) * Step;

        float Noise(float s, int k)
        {
            float a = _phase[k * 2], b = _phase[k * 2 + 1];
            return 0.6f * Mathf.Sin(s * 0.0042f + a) + 0.3f * Mathf.Sin(s * 0.0109f + b) + 0.1f * Mathf.Sin(s * 0.027f + a * 1.7f);
        }

        void Grow()
        {
            float s = Length;
            float yawRate = Curvature * MaxYawRate * Noise(s, 0);
            float pitchTarget = Curvature * MaxPitch * Noise(s, 1);
            _yaw += yawRate * Mathf.Rad2Deg * Step;
            _pitch = Mathf.MoveTowards(_pitch, pitchTarget, 0.04f);
            var rot = Quaternion.Euler(-_pitch, _yaw, 0f);
            _pos.Add(_pos[_pos.Count - 1] + rot * Vector3.forward * Step);
            _rot.Add(rot);
        }

        public void EnsureLength(float s)
        {
            while (Length < s + 2f) Grow();
        }

        /// <summary>Drop samples far behind the rider.</summary>
        public void Trim(float keepFrom)
        {
            int drop = Mathf.FloorToInt(keepFrom / Step) - _baseIndex - 4;
            if (drop > 512)
            {
                _pos.RemoveRange(0, drop);
                _rot.RemoveRange(0, drop);
                _baseIndex += drop;
            }
        }

        public void Shift(Vector3 delta)
        {
            for (int i = 0; i < _pos.Count; i++) _pos[i] -= delta;
        }

        public void Sample(float s, out Vector3 position, out Quaternion rotation)
        {
            EnsureLength(s);
            float f = s / Step - _baseIndex;
            if (f < 0) f = 0;
            int i = Mathf.FloorToInt(f);
            float t = f - i;
            position = Vector3.LerpUnclamped(_pos[i], _pos[i + 1], t);
            rotation = Quaternion.SlerpUnclamped(_rot[i], _rot[i + 1], t);
        }

        public Vector3 Position(float s)
        {
            Sample(s, out var p, out _);
            return p;
        }

        public Pose Pose(float s)
        {
            Sample(s, out var p, out var r);
            return new Pose(p, r);
        }

        /// <summary>Signed yaw rate in deg/m and pitch in degrees at distance s (for motion cues).</summary>
        public void Curvatures(float s, out float yawRateDegPerM, out float pitchDeg)
        {
            Sample(s - 1f, out _, out var r0);
            Sample(s + 1f, out _, out var r1);
            var e0 = r0.eulerAngles;
            var e1 = r1.eulerAngles;
            yawRateDegPerM = Mathf.DeltaAngle(e0.y, e1.y) * 0.5f;
            pitchDeg = -(Mathf.DeltaAngle(0f, e0.x) + Mathf.DeltaAngle(0f, e1.x)) * 0.5f;
        }

        /// <summary>World position on the ring around the path: angle 0 = bottom, positive = towards the right.</summary>
        public static Vector3 OnRing(Pose pose, float angleDeg, float radius)
        {
            float a = angleDeg * Mathf.Deg2Rad;
            var local = new Vector3(Mathf.Sin(a) * radius, -Mathf.Cos(a) * radius, 0f);
            return pose.position + pose.rotation * local;
        }
    }
}
