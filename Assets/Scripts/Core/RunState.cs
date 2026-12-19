using System;
using System.Collections.Generic;
using UnityEngine;

namespace Spectra
{
    public enum GateOutcome { Clean, WrongColor, Crash }

    [Serializable]
    public class SectorStats
    {
        public string title;
        public int gates, clean, wrong, crashes, restarts;
        public float time;
        public int score;
        public float Accuracy => gates == 0 ? 0f : (float)clean / gates;
    }

    /// <summary>Score, integrity and statistics of one run (a pass through all sectors).</summary>
    public class RunState
    {
        public int seed;
        public Difficulty difficulty;
        public int sectorIndex;
        public int score;
        public int integrity;
        public int maxIntegrity;
        public int streak;
        public int bestStreak;
        public int resonances;
        public float speedSum;
        public int speedSamples;
        public float totalTime;
        public readonly List<SectorStats> sectors = new List<SectorStats>();

        public SectorStats Current => sectors.Count > 0 ? sectors[sectors.Count - 1] : null;

        public const int ResonanceStreak = 4;   // v2: easier - heals more often

        public event Action<GateOutcome, int> GateResolved;   // outcome, points
        public event Action Resonance;
        public event Action<int> IntegrityChanged;

        public RunState(int seed, Difficulty difficulty)
        {
            this.seed = seed;
            this.difficulty = difficulty;
            maxIntegrity = difficulty == Difficulty.Easy ? 10 : 8;
            integrity = maxIntegrity;
        }

        public void BeginSector(string title)
        {
            sectors.Add(new SectorStats { title = title });
        }

        public void RestartSector()
        {
            var s = Current;
            if (s == null) return;
            s.restarts++;
            score -= s.score;
            s.score = 0;
            s.gates = s.clean = s.wrong = s.crashes = 0;
            integrity = maxIntegrity;
            streak = 0;
            IntegrityChanged?.Invoke(integrity);
        }

        /// <summary>Registers a gate result. Returns points earned.</summary>
        public int Resolve(GateOutcome outcome, float speedFactor, bool forgiving)
        {
            var s = Current;
            s.gates++;
            int points = 0;
            if (outcome == GateOutcome.Clean)
            {
                s.clean++;
                streak++;
                bestStreak = Mathf.Max(bestStreak, streak);
                float combo = 1f + Mathf.Min(streak - 1, 20) * 0.1f;
                points = Mathf.RoundToInt(100f * Mathf.Clamp(speedFactor, 0.6f, 1.8f) * combo);
                if (streak % ResonanceStreak == 0)
                {
                    resonances++;
                    points += 500;
                    if (integrity < maxIntegrity)
                    {
                        integrity++;
                        IntegrityChanged?.Invoke(integrity);
                    }
                    Resonance?.Invoke();
                }
            }
            else
            {
                if (outcome == GateOutcome.WrongColor) s.wrong++; else s.crashes++;
                streak = 0;
                if (!forgiving)
                {
                    integrity = Mathf.Max(0, integrity - 1);
                    IntegrityChanged?.Invoke(integrity);
                }
            }
            s.score += points;
            score += points;
            GateResolved?.Invoke(outcome, points);
            return points;
        }

        public float Accuracy
        {
            get
            {
                int g = 0, c = 0;
                foreach (var s in sectors) { g += s.gates; c += s.clean; }
                return g == 0 ? 0 : (float)c / g;
            }
        }

        public string Grade
        {
            get
            {
                float a = Accuracy;
                if (a >= 0.95f) return "S";
                if (a >= 0.85f) return "A";
                if (a >= 0.70f) return "B";
                return "C";
            }
        }

        public float AverageSpeed => speedSamples == 0 ? 0 : speedSum / speedSamples;
    }
}
