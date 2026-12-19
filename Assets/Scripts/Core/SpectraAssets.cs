using TMPro;
using UnityEngine;

namespace Spectra
{
    /// <summary>Single asset registry (Resources/SpectraAssets). Populated by Tools > SPECTRA > Build Everything.</summary>
    [CreateAssetMenu(menuName = "SPECTRA/Asset Registry", fileName = "SpectraAssets")]
    public class SpectraAssets : ScriptableObject
    {
        static SpectraAssets _instance;
        public static SpectraAssets I => _instance ? _instance : (_instance = Resources.Load<SpectraAssets>("SpectraAssets"));

        [Header("Gate kit")]
        public GameObject gateSectorPrefab;
        public GameObject gateAperturePrefab;
        public GameObject gateHubPrefab;
        public GameObject gateRimPrefab;
        public Material trimMaterial;
        public Material glowMaterial;
        public Material hologramMaterial;
        public Material shardMaterial;

        [Header("Player")]
        public GameObject corePrefab;
        public GameObject cockpitPrefab;
        public Material coreCrystalMaterial;
        public Material trailMaterial;
        public Material particleMaterial;

        [Header("World")]
        public SectorDefinition menuSector;
        public SectorDefinition[] sectors;
        public Material skyMaterial;
        public GameObject veilPrefab;
        public GameObject lightBeamPrefab;
        public Material beamMaterial;

        [Header("Audio")]
        public AudioClip menuBase, menuDrive, resultsBase, resultsDrive;
        public AudioClip[] chimes = new AudioClip[7];
        public AudioClip gatePassWhoosh, crash, wrongColor, gearShift, resonance, integrityWarning;
        public AudioClip engineLoop, windLoop, turbulenceLoop;
        public AudioClip uiMove, uiSelect, uiBack, uiStart, countdownTick, countdownGo, hintAppear;
        public AudioClip stingerSectorStart, stingerSectorClear, stingerFailure, stingerRunComplete;

        [Header("UI")]
        public TMP_FontAsset displayFont;
        public TMP_FontAsset bodyFont;
        public Sprite panelSprite;
        public Sprite glowSprite;
        public Sprite circleSprite;
        public Sprite ringSprite;

        [Header("Hardware")]
        public ScriptableObject g29Reader;   // LogitechG29.Sample.Input.InputControllerReader asset
    }
}
