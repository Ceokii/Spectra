using System;
using UnityEngine;

namespace Spectra
{
    public enum MotionOutputMode { TwoDof = 0, Futurift = 1, Off = 2 }
    public enum Difficulty { Normal = 0, Easy = 1 }
    public enum QualityLevel { Low = 0, Medium = 1, High = 2 }

    /// <summary>Player options, persisted in PlayerPrefs.</summary>
    [Serializable]
    public class GameSettings
    {
        public float musicVolume = 0.8f;
        public float sfxVolume = 0.9f;
        public float motionIntensity = 1f;
        public float vestPower = 1f;
        public MotionOutputMode motionOutput = MotionOutputMode.TwoDof;
        public bool haptics = true;
        public bool localVest;
        public bool wheelForceFeedback = true;
        public QualityLevel quality = QualityLevel.High;
        public Difficulty difficulty = Difficulty.Normal;
        public bool comfortVignette = true;
        public bool vrEnabled = true;
        public string futuriftIp = "127.0.0.1";
        public int futuriftPort = 6065;

        const string Key = "spectra.defense.v1";

        public static GameSettings Load()
        {
            try
            {
                var json = PlayerPrefs.GetString(Key, "");
                if (!string.IsNullOrEmpty(json))
                    return JsonUtility.FromJson<GameSettings>(json);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SPECTRA] settings reset: " + e.Message);
            }
            return new GameSettings();
        }

        public void Save()
        {
            if (AutoTest.Enabled) return;
            PlayerPrefs.SetString(Key, JsonUtility.ToJson(this));
            PlayerPrefs.Save();
        }

        public event Action Changed;
        public void NotifyChanged()
        {
            Save();
            Changed?.Invoke();
        }
    }
}
