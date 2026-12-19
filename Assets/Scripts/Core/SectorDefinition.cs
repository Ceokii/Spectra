using System;
using UnityEngine;

namespace Spectra
{
    [Flags]
    public enum GateProtocol
    {
        None = 0,
        Direct = 1,      // hint shows the colour itself
        Blend = 2,       // two colours -> the one exactly between them
        Sequence = 4,    // three colours stepping evenly -> the next step
        Inversion = 8,   // dark frame + colour -> opposite colour (8 - n)
        Echo = 16,       // "?" -> the colour used at the previous gate
    }

    /// <summary>Everything that makes a sector feel and play differently. Filled by the editor builder.</summary>
    [Serializable]
    public class SectorDefinition
    {
        [Header("Identity")]
        public string id = "S1";
        public string title = "КАЛИБРОВКА";
        [TextArea] public string ruleText = "";
        public GateProtocol protocols = GateProtocol.Direct;
        public GateProtocol introduced = GateProtocol.Direct;

        [Header("Pacing")]
        public int gateCount = 14;
        public float gateInterval = 6.5f;     // seconds between gates at base speed
        public float baseSpeed = 18f;         // m/s
        public Vector2Int apertures = new Vector2Int(2, 3);
        [Range(0, 1)] public float rotatingChance;
        public float rotationSpeed = 14f;     // deg/s
        [Range(0, 1)] public float turbulenceChance;
        public float pathCurvature = 1f;      // 0 = straight

        [Header("Look")]
        public Material bodyMaterial;
        public Material groundMaterial;
        public Color fogColor = new Color(0.62f, 0.6f, 0.58f);
        public float fogDensity = 0.006f;
        public Color skyTop = new Color(0.32f, 0.42f, 0.6f);
        public Color skyHorizon = new Color(0.9f, 0.82f, 0.7f);
        public Color skyBottom = new Color(0.25f, 0.22f, 0.2f);
        public Color sunColor = new Color(1f, 0.9f, 0.75f);
        public float sunIntensity = 1.6f;
        public Vector2 sunAngles = new Vector2(28f, 35f);
        public Color ambientColor = new Color(0.45f, 0.45f, 0.5f);
        public Color architectureGlow = new Color(1f, 0.85f, 0.6f);
        public float exposure = 0f;
        public GameObject[] props;
        public GameObject[] heroProps;   // rare, large set pieces

        [Header("Look v2: biome")]
        public Material rockMaterial;        // replaces M_Rock slots (Poly Haven cliff rock, tinted)
        public Material leafMaterial;        // replaces M_Leaf slots
        public GameObject[] nearProps;       // 14-60 m from the path, dense
        public GameObject[] farProps;        // 70-240 m, big landmarks / skyline
        public GameObject[] floatProps;      // hovering above and beside the path
        public Color beamColor = new Color(1.4f, 1.1f, 0.8f);
        [Range(0, 1)] public float density = 1f;

        [Header("Look v2: sky")]
        public Color mountainColor = new Color(0.3f, 0.28f, 0.3f);
        public float mountains = 1f;
        public float mountainStyle;          // 0 hills, 1 peaks, 2 mesas, 3 spires
        public float stars;
        public float clouds = 0.35f;
        public float aurora = 0.2f;
        public float planetSize;
        public Color planetColor = new Color(0.8f, 0.7f, 1f);
        public Vector3 planetDirection = new Vector3(-0.5f, 0.35f, 0.8f);

        [Header("Look v2: grading & air")]
        public float bloom = 0.9f;
        public float saturation = 8f;
        public float contrast = 12f;
        public Color colorFilter = Color.white;
        public Color splitShadows = new Color(0.5f, 0.5f, 0.5f);
        public Color splitHighlights = new Color(0.5f, 0.5f, 0.5f);
        public float temperature;
        public Color motesColor = new Color(1f, 0.9f, 0.7f, 0.6f);
        public float motesRise = 0.3f;       // m/s upwards (embers) or negative (snow)

        [Header("Sound")]
        public AudioClip musicBase;
        public AudioClip musicDrive;
        public int keySemitones;         // chime transposition relative to C
    }
}
