using System;
using System.Collections.Generic;
using UnityEngine;

namespace Spectra
{
    /// <summary>Local top-10 table (PlayerPrefs).</summary>
    [Serializable]
    public class Leaderboard
    {
        [Serializable]
        public class Entry
        {
            public int score;
            public string grade;
            public float accuracy;
            public int bestStreak;
            public string date;
            public bool easy;
        }

        public List<Entry> entries = new List<Entry>();
        const string Key = "spectra.board.v1";

        public static Leaderboard Load()
        {
            try
            {
                var json = PlayerPrefs.GetString(Key, "");
                if (!string.IsNullOrEmpty(json)) return JsonUtility.FromJson<Leaderboard>(json) ?? new Leaderboard();
            }
            catch { }
            return new Leaderboard();
        }

        /// <summary>Adds the run, returns its 1-based rank (0 if it did not make the table).</summary>
        public int Submit(RunState run)
        {
            var e = new Entry
            {
                score = run.score,
                grade = run.Grade,
                accuracy = run.Accuracy,
                bestStreak = run.bestStreak,
                date = DateTime.Now.ToString("dd.MM HH:mm"),
                easy = run.difficulty == Difficulty.Easy,
            };
            entries.Add(e);
            entries.Sort((a, b) => b.score.CompareTo(a.score));
            if (entries.Count > 10) entries.RemoveRange(10, entries.Count - 10);
            if (!AutoTest.Enabled)   // self-playing test runs never pollute the real table
            {
                PlayerPrefs.SetString(Key, JsonUtility.ToJson(this));
                PlayerPrefs.Save();
            }
            int idx = entries.IndexOf(e);
            return idx < 0 ? 0 : idx + 1;
        }
    }
}
