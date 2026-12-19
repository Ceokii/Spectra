using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.XR.Management;

namespace Spectra.EditorTools
{
    /// <summary>
    /// Builds everything that is not hand-written code: materials, model import, fonts, post-processing,
    /// sector themes, XR + player settings, the Main scene and the Windows build.
    /// Menu: Tools/SPECTRA. Batch: -executeMethod Spectra.EditorTools.SpectraBuilder.BuildEverything
    /// </summary>
    public static class SpectraBuilder
    {
        const string Art = "Assets/Art";
        const string Tex = Art + "/Textures";
        const string Mats = Art + "/Materials";
        const string Models = Art + "/Models";
        const string Fonts = Art + "/Fonts";
        const string Audio = "Assets/Audio";
        const string ScenePath = "Assets/Scenes/Main.unity";
        /// <summary>Next to the project folder: &lt;parent&gt;/SPECTRA Build/SPECTRA.exe (works from any disk / flash drive).</summary>
        public static string BuildPath => Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "SPECTRA Build", "SPECTRA.exe")).Replace('\\', '/');

        static readonly string[] TextureSets = { "Limestone", "Basalt", "Bronze", "FrostGlass", "Obsidian", "Titanium", "Carbon", "Panel" };

        // ==========================================================================================
        [MenuItem("Tools/SPECTRA/1. Import TMP Essentials")]
        public static void ImportTmpEssentials()
        {
            if (AssetDatabase.FindAssets("t:TMP_Settings").Length > 0) { Debug.Log("[Builder] TMP essentials present"); return; }
            var pkg = Path.GetFullPath("Packages/com.unity.ugui/Package Resources/TMP Essential Resources.unitypackage");
            Debug.Log("[Builder] importing " + pkg);
            AssetDatabase.ImportPackage(pkg, false);
        }

        [MenuItem("Tools/SPECTRA/2. Build Everything")]
        public static void BuildEverything()
        {
            ProjectSetup();
            ConfigureTextures();
            ConfigureAudio();
            var mats = BuildMaterials();
            ConfigureModels();
            var fonts = BuildFonts();
            var profile = BuildVolumeProfile();
            var assets = BuildRegistry(mats, fonts);
            BuildScene(assets, profile, mats);
            ConfigureXR();
            AssetDatabase.SaveAssets();
            Debug.Log("[Builder] BuildEverything done");
        }

        [MenuItem("Tools/SPECTRA/3. Build Windows Player")]
        public static void BuildPlayer()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(BuildPath));
            var opts = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = BuildPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(opts);
            Debug.Log($"[Builder] build {report.summary.result}  size {report.summary.totalSize / (1024 * 1024)} MB  errors {report.summary.totalErrors}");
            if (Application.isBatchMode && report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                EditorApplication.Exit(1);
        }

        public static void BuildEverythingAndPlayer()
        {
            BuildEverything();
            BuildPlayer();
        }

        // ==========================================================================================
        static void ProjectSetup()
        {
            PlayerSettings.companyName = "SpectraLab";
            PlayerSettings.productName = "SPECTRA";
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.defaultIsNativeResolution = true;
            PlayerSettings.runInBackground = true;
            PlayerSettings.visibleInBackground = true;
            PlayerSettings.usePlayerLog = true;
            PlayerSettings.SplashScreen.show = false;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
            PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetApiCompatibilityLevel(UnityEditor.Build.NamedBuildTarget.Standalone, ApiCompatibilityLevel.NET_Unity_4_8);

            // define SPECTRA_BHAPTICS when the bHaptics SDK2 plugin is present
            var defines = PlayerSettings.GetScriptingDefineSymbols(UnityEditor.Build.NamedBuildTarget.Standalone).Split(';').Where(s => s.Length > 0).ToList();
            bool hasBh = System.AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetType("Bhaptics.SDK2.BhapticsLibrary") != null);
            defines.Remove("SPECTRA_BHAPTICS");
            if (hasBh) defines.Add("SPECTRA_BHAPTICS");
            PlayerSettings.SetScriptingDefineSymbols(UnityEditor.Build.NamedBuildTarget.Standalone, string.Join(";", defines));

            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            GraphicsSettings.defaultRenderPipeline = urp;
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = urp;
            }
            QualitySettings.SetQualityLevel(QualitySettings.names.Length - 1, false);
            QualitySettings.vSyncCount = 0;
            QualitySettings.antiAliasing = 4;
            Debug.Log("[Builder] project setup ok, bhaptics=" + hasBh);
        }

        // ==========================================================================================
        static void ConfigureTextures()
        {
            foreach (var path in Directory.GetFiles(Tex, "*.png"))
            {
                var p = path.Replace('\\', '/');
                var ti = (TextureImporter)AssetImporter.GetAtPath(p);
                if (ti == null) continue;
                bool normal = p.EndsWith("_Normal.png");
                bool mask = p.EndsWith("_MaskMap.png");
                ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                ti.sRGBTexture = !normal && !mask;
                ti.mipmapEnabled = true;
                ti.anisoLevel = 8;
                ti.maxTextureSize = 1024;
                ti.textureCompression = TextureImporterCompression.CompressedHQ;
                ti.SaveAndReimport();
            }
        }

        static void ConfigureAudio()
        {
            foreach (var path in Directory.GetFiles(Audio, "*.*", SearchOption.AllDirectories))
            {
                var p = path.Replace('\\', '/');
                if (!(p.EndsWith(".ogg") || p.EndsWith(".wav"))) continue;
                var ai = (AudioImporter)AssetImporter.GetAtPath(p);
                bool music = p.Contains("/Music/");
                var s = ai.defaultSampleSettings;
                s.loadType = music ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad;
                s.compressionFormat = music ? AudioCompressionFormat.Vorbis : AudioCompressionFormat.ADPCM;
                s.quality = 0.7f;
                s.preloadAudioData = !music;
                ai.defaultSampleSettings = s;
                ai.loadInBackground = music;
                ai.SaveAndReimport();
            }
        }

        // ==========================================================================================
        class MaterialSet
        {
            public readonly Dictionary<string, Material> body = new Dictionary<string, Material>();
            public readonly Dictionary<string, Material> ground = new Dictionary<string, Material>();
            public readonly Dictionary<string, Material> rock = new Dictionary<string, Material>();
            public Material glow, trim, carbon, screen, crystal, hologram, trail, particle, sky, veil, leaf, beam, spectrum;
        }

        static Material SaveMat(Material m, string name)
        {
            Directory.CreateDirectory(Mats);
            var path = $"{Mats}/{name}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                existing.shader = m.shader;
                existing.CopyPropertiesFromMaterial(m);
                existing.shaderKeywords = m.shaderKeywords;
                EditorUtility.SetDirty(existing);
                return existing;
            }
            m.name = name;
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        static Material Lit(string set, Color tint, float smoothMul, Vector2 tiling, string name)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            var baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Tex}/{set}_BaseColor.png");
            var nrm = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Tex}/{set}_Normal.png");
            var mask = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Tex}/{set}_MaskMap.png");
            m.SetTexture("_BaseMap", baseTex);
            m.SetColor("_BaseColor", tint);
            m.SetTexture("_BumpMap", nrm);
            m.SetFloat("_BumpScale", 1f);
            m.EnableKeyword("_NORMALMAP");
            m.SetTexture("_MetallicGlossMap", mask);
            m.EnableKeyword("_METALLICSPECGLOSSMAP");
            m.SetFloat("_Metallic", 1f);
            m.SetFloat("_Smoothness", smoothMul);
            m.SetFloat("_SmoothnessTextureChannel", 0f);   // metallic alpha
            m.SetTexture("_OcclusionMap", mask);
            m.EnableKeyword("_OCCLUSIONMAP");
            m.SetFloat("_OcclusionStrength", 1f);
            m.SetTextureScale("_BaseMap", tiling);
            m.enableInstancing = true;
            return SaveMat(m, name);
        }

        static Material Custom(string shader, string name, System.Action<Material> setup = null)
        {
            var m = new Material(Shader.Find(shader));
            setup?.Invoke(m);
            m.enableInstancing = true;
            return SaveMat(m, name);
        }

        static MaterialSet BuildMaterials()
        {
            var ms = new MaterialSet();
            ms.body["Limestone"] = Lit("Limestone", new Color(1f, 0.98f, 0.95f), 0.9f, Vector2.one, "Body_Limestone");
            ms.body["Basalt"] = Lit("Basalt", Color.white, 1f, Vector2.one, "Body_Basalt");
            ms.body["Bronze"] = Lit("Bronze", Color.white, 1f, Vector2.one, "Body_Bronze");
            ms.body["FrostGlass"] = Lit("FrostGlass", Color.white, 1f, Vector2.one, "Body_FrostGlass");
            ms.body["Obsidian"] = Lit("Obsidian", Color.white, 1f, Vector2.one, "Body_Obsidian");
            // ground: same surfaces, 8 m per tile (plane 4000 m -> tiling 500), darker and glossier = wet stone floor
            ms.ground["Limestone"] = Lit("Limestone", new Color(0.78f, 0.75f, 0.7f), 1f, new Vector2(500, 500), "Ground_Limestone");
            ms.ground["Basalt"] = Lit("Basalt", new Color(0.8f, 0.85f, 0.95f), 1f, new Vector2(500, 500), "Ground_Basalt");
            ms.ground["Bronze"] = Lit("Panel", new Color(0.35f, 0.24f, 0.16f), 1f, new Vector2(500, 500), "Ground_Bronze");
            ms.ground["FrostGlass"] = Lit("FrostGlass", new Color(0.36f, 0.5f, 0.56f), 1f, new Vector2(500, 500), "Ground_FrostGlass");
            ms.ground["Obsidian"] = Lit("Obsidian", Color.white, 1f, new Vector2(500, 500), "Ground_Obsidian");

            // slot materials referenced by the Blender kit (names must match the FBX material slots)
            Lit("Panel", new Color(0.8f, 0.8f, 0.82f), 1f, Vector2.one, "M_Body");
            ms.trim = Lit("Titanium", Color.white, 1f, Vector2.one, "M_Trim");
            ms.carbon = Lit("Carbon", Color.white, 1f, new Vector2(3, 3), "M_Carbon");
            ms.screen = Custom("Universal Render Pipeline/Lit", "M_Screen", m =>
            {
                m.SetColor("_BaseColor", new Color(0.01f, 0.012f, 0.016f));
                m.SetFloat("_Smoothness", 0.95f);
                m.SetFloat("_Metallic", 0.2f);
            });
            ms.glow = Custom("Spectra/Glow", "M_Glow", m => m.SetColor("_Color", new Color(2.2f, 2.6f, 3f)));
            ms.crystal = Custom("Spectra/Crystal", "M_Crystal");
            ms.hologram = Custom("Spectra/Hologram", "FX_Hologram", m => m.SetColor("_Color", new Color(0.5f, 0.75f, 1.2f)));
            ms.trail = Custom("Spectra/Additive", "FX_Trail", m => { m.SetFloat("_Boost", 2.2f); m.SetFloat("_Soft", 0.35f); });
            ms.particle = Custom("Spectra/Additive", "FX_Particle", m => { m.SetFloat("_Boost", 1.6f); m.SetFloat("_Soft", 1f); });
            ms.sky = Custom("Spectra/Sky", "Sky_Spectra");

            // ---- v2 biome kit: Poly Haven cliff rock (marble_cliff_03, CC0) tinted per world, foliage, light shafts, rainbow
            ms.rock["Limestone"] = Lit("Rock", new Color(1.0f, 0.88f, 0.72f), 0.8f, Vector2.one, "Rock_Limestone");
            ms.rock["Basalt"] = Lit("Rock", new Color(0.36f, 0.42f, 0.52f), 1f, Vector2.one, "Rock_Basalt");
            ms.rock["Bronze"] = Lit("Rock", new Color(0.7f, 0.45f, 0.3f), 0.9f, Vector2.one, "Rock_Bronze");
            ms.rock["FrostGlass"] = Lit("Rock", new Color(0.78f, 0.9f, 0.98f), 1f, Vector2.one, "Rock_FrostGlass");
            ms.rock["Obsidian"] = Lit("Rock", new Color(0.2f, 0.16f, 0.26f), 1f, Vector2.one, "Rock_Obsidian");
            Lit("Rock", new Color(0.8f, 0.75f, 0.7f), 1f, Vector2.one, "M_Rock");
            ms.leaf = Custom("Universal Render Pipeline/Lit", "Leaf_Cypress", m =>
            {
                m.SetColor("_BaseColor", new Color(0.11f, 0.2f, 0.1f));
                m.SetFloat("_Smoothness", 0.25f);
                m.SetFloat("_Metallic", 0f);
            });
            Custom("Universal Render Pipeline/Lit", "M_Leaf", m => m.SetColor("_BaseColor", new Color(0.11f, 0.2f, 0.1f)));
            ms.beam = Custom("Spectra/Beam", "M_Beam", m => { m.SetColor("_Color", new Color(1.4f, 1.1f, 0.8f)); m.renderQueue = 3010; });
            ms.spectrum = Custom("Spectra/Spectrum", "M_Spectrum");
            AssetDatabase.SaveAssets();
            Debug.Log("[Builder] materials ok");
            return ms;
        }

        // ==========================================================================================
        static void ConfigureModels()
        {
            foreach (var path in Directory.GetFiles(Models, "*.fbx", SearchOption.AllDirectories))
            {
                var p = path.Replace('\\', '/');
                var mi = (ModelImporter)AssetImporter.GetAtPath(p);
                if (mi == null) continue;
                bool anim = p.Contains("SpectraCore") || p.Contains("GearRing");
                mi.globalScale = 1f;
                mi.useFileScale = true;
                mi.importCameras = false;
                mi.importLights = false;
                mi.isReadable = false;
                mi.importNormals = ModelImporterNormals.Import;
                mi.importTangents = ModelImporterTangents.CalculateMikk;
                mi.meshCompression = ModelImporterMeshCompression.Off;
                mi.addCollider = false;
                mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
                mi.animationType = anim ? ModelImporterAnimationType.Legacy : ModelImporterAnimationType.None;
                mi.importAnimation = anim;
                if (anim)
                {
                    var clips = mi.defaultClipAnimations;
                    foreach (var c in clips) { c.loopTime = true; c.wrapMode = WrapMode.Loop; }
                    mi.clipAnimations = clips;
                }
                mi.SaveAndReimport();
                mi.SearchAndRemapMaterials(ModelImporterMaterialName.BasedOnMaterialName, ModelImporterMaterialSearch.Everywhere);
                mi.SaveAndReimport();
            }
            Debug.Log("[Builder] models ok");
        }

        // ==========================================================================================
        const string Charset =
            " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~" +
            "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя" +
            "«»—–…·•№°×→←↔‹›●○◆◇▲▼★✓";

        static TMP_FontAsset MakeFont(string ttf, string name)
        {
            var path = $"{Fonts}/{name}.asset";
            var existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
            if (existing != null) AssetDatabase.DeleteAsset(path);
            var font = AssetDatabase.LoadAssetAtPath<Font>($"{Fonts}/{ttf}");
            var fa = TMP_FontAsset.CreateFontAsset(font, 90, 9, GlyphRenderMode.SDFAA, 2048, 2048, AtlasPopulationMode.Dynamic, true);
            fa.name = name;
            AssetDatabase.CreateAsset(fa, path);
            fa.atlasTextures[0].name = name + " Atlas";
            AssetDatabase.AddObjectToAsset(fa.atlasTextures[0], fa);
            fa.material.name = name + " Material";
            AssetDatabase.AddObjectToAsset(fa.material, fa);
            fa.TryAddCharacters(Charset, out var missing);
            if (!string.IsNullOrEmpty(missing)) Debug.Log($"[Builder] {name} missing glyphs: {missing}");
            EditorUtility.SetDirty(fa);
            return fa;
        }

        static (TMP_FontAsset display, TMP_FontAsset body) BuildFonts()
        {
            var display = MakeFont("Unbounded-Bold.ttf", "SDF_Unbounded");
            var body = MakeFont("Manrope-Medium.ttf", "SDF_Manrope");
            body.fallbackFontAssetTable = new List<TMP_FontAsset> { display };
            EditorUtility.SetDirty(body);
            AssetDatabase.SaveAssets();
            Debug.Log("[Builder] fonts ok");
            return (display, body);
        }

        // ==========================================================================================
        static VolumeProfile BuildVolumeProfile()
        {
            const string path = "Assets/Settings/SpectraVolume.asset";
            AssetDatabase.DeleteAsset(path);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, path);
            var bloom = profile.Add<Bloom>(true);
            bloom.intensity.Override(0.85f);
            bloom.threshold.Override(0.95f);
            bloom.scatter.Override(0.7f);
            bloom.highQualityFiltering.Override(false);
            var tone = profile.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.ACES);
            var ca = profile.Add<ColorAdjustments>(true);
            ca.postExposure.Override(0f);
            ca.contrast.Override(10f);
            ca.saturation.Override(6f);
            var vig = profile.Add<Vignette>(true);
            vig.intensity.Override(0.22f);
            vig.smoothness.Override(0.5f);
            var chroma = profile.Add<ChromaticAberration>(true);
            chroma.intensity.Override(0f);
            // v2 grading: per-world split toning + white balance (driven by ThemeController), filmic look
            var split = profile.Add<SplitToning>(true);
            split.shadows.Override(new Color(0.5f, 0.5f, 0.5f));
            split.highlights.Override(new Color(0.5f, 0.5f, 0.5f));
            split.balance.Override(-10f);
            var wb = profile.Add<WhiteBalance>(true);
            wb.temperature.Override(0f);
            ca.colorFilter.Override(Color.white);
            bloom.tint.Override(new Color(1f, 0.97f, 0.94f));
            bloom.dirtIntensity.Override(0f);
            vig.color.Override(Color.black);
            foreach (var c in profile.components) AssetDatabase.AddObjectToAsset(c, profile);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }

        // ==========================================================================================
        static GameObject Model(string name) => AssetDatabase.LoadAssetAtPath<GameObject>($"{Models}/{name}.fbx");
        static AudioClip Clip(string rel) => AssetDatabase.LoadAssetAtPath<AudioClip>($"{Audio}/{rel}");

        static SpectraAssets BuildRegistry(MaterialSet ms, (TMP_FontAsset display, TMP_FontAsset body) fonts)
        {
            Directory.CreateDirectory("Assets/Resources");
            const string path = "Assets/Resources/SpectraAssets.asset";
            var a = AssetDatabase.LoadAssetAtPath<SpectraAssets>(path);
            if (a == null)
            {
                a = ScriptableObject.CreateInstance<SpectraAssets>();
                AssetDatabase.CreateAsset(a, path);
            }
            a.gateSectorPrefab = Model("Gate_Sector");
            a.gateAperturePrefab = Model("Gate_Aperture");
            a.gateHubPrefab = Model("Gate_Hub");
            a.gateRimPrefab = Model("Gate_Rim");
            a.corePrefab = Model("SpectraCore");
            a.cockpitPrefab = Model("Cockpit");
            a.trimMaterial = ms.trim;
            a.glowMaterial = ms.glow;
            a.hologramMaterial = ms.hologram;
            a.coreCrystalMaterial = ms.crystal;
            a.trailMaterial = ms.trail;
            a.particleMaterial = ms.particle;
            a.skyMaterial = ms.sky;
            a.displayFont = fonts.display;
            a.bodyFont = fonts.body;
            a.g29Reader = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Plugins/LogitechG29/Sample/Input/InputControllerReader.asset");

            a.menuBase = Clip("Music/Menu_Base.ogg"); a.menuDrive = Clip("Music/Menu_Drive.ogg");
            a.resultsBase = Clip("Music/Results_Base.ogg"); a.resultsDrive = Clip("Music/Results_Drive.ogg");
            a.chimes = Enumerable.Range(1, 7).Select(i => Clip($"SFX/Chime_{i}.wav")).ToArray();
            a.gatePassWhoosh = Clip("SFX/GatePass_Whoosh.wav");
            a.crash = Clip("SFX/Crash.wav");
            a.wrongColor = Clip("SFX/WrongColor.wav");
            a.gearShift = Clip("SFX/GearShift.wav");
            a.resonance = Clip("SFX/Resonance.wav");
            a.integrityWarning = Clip("SFX/IntegrityWarning.wav");
            a.engineLoop = Clip("SFX/EngineLoop.wav");
            a.windLoop = Clip("SFX/WindLoop.wav");
            a.turbulenceLoop = Clip("SFX/TurbulenceLoop.wav");
            a.uiMove = Clip("SFX/UI_Move.wav");
            a.uiSelect = Clip("SFX/UI_Select.wav");
            a.uiBack = Clip("SFX/UI_Back.wav");
            a.uiStart = Clip("SFX/UI_Start.wav");
            a.countdownTick = Clip("SFX/Countdown_Tick.wav");
            a.countdownGo = Clip("SFX/Countdown_Go.wav");
            a.hintAppear = Clip("SFX/HintAppear.wav");
            a.stingerSectorStart = Clip("SFX/Stinger_SectorStart.wav");
            a.stingerSectorClear = Clip("SFX/Stinger_SectorClear.wav");
            a.stingerFailure = Clip("SFX/Stinger_Failure.wav");
            a.stingerRunComplete = Clip("SFX/Stinger_RunComplete.wav");

            var common = new[] { Model("Env_Monolith_A"), Model("Env_Monolith_B"), Model("Env_Monolith_C"), Model("Env_Pillar"), Model("Env_Slab") };
            GameObject[] Props(params GameObject[] extra) => common.Concat(extra).ToArray();
            GameObject Bio(string n) => AssetDatabase.LoadAssetAtPath<GameObject>($"{Models}/Biome/Bio_{n}.fbx");
            GameObject[] Bios(params string[] n) => n.Select(Bio).Where(g => g != null).ToArray();
            a.lightBeamPrefab = Bio("LightBeam");
            a.beamMaterial = ms.beam;

            // ---- v2 pacing is much gentler: fewer, slower, more widely spaced gates with fewer apertures
            a.menuSector = new SectorDefinition
            {
                id = "MENU", title = "SPECTRA", bodyMaterial = ms.body["Limestone"], groundMaterial = ms.ground["Limestone"],
                rockMaterial = ms.rock["Limestone"], leafMaterial = ms.leaf,
                fogColor = new Color(0.55f, 0.43f, 0.44f), fogDensity = 0.0052f,
                skyTop = new Color(0.12f, 0.14f, 0.32f), skyHorizon = new Color(1f, 0.58f, 0.42f), skyBottom = new Color(0.25f, 0.2f, 0.2f),
                sunColor = new Color(1f, 0.68f, 0.48f), sunIntensity = 1.8f, sunAngles = new Vector2(7f, 18f),
                ambientColor = new Color(0.44f, 0.36f, 0.42f), architectureGlow = new Color(1f, 0.7f, 0.48f), exposure = 0.1f,
                props = Props(), heroProps = new[] { Model("Env_Arch") }, keySemitones = 2,
                nearProps = Bios("Colonnade", "Ruin", "Cypress", "Boulders", "Obelisk"),
                farProps = Bios("Ziggurat", "Obelisk", "Colonnade"), floatProps = Bios("RockIsland"),
                beamColor = new Color(1.6f, 1.0f, 0.7f),
                mountainColor = new Color(0.32f, 0.2f, 0.26f), mountains = 1.1f, mountainStyle = 2f, clouds = 0.6f, aurora = 0.3f, stars = 0.25f,
                planetSize = 0.14f, planetColor = new Color(1f, 0.82f, 0.76f), planetDirection = new Vector3(0.3f, 0.22f, 0.9f),
                bloom = 1.2f, saturation = 12f, contrast = 14f, colorFilter = new Color(1f, 0.96f, 0.93f),
                splitShadows = new Color(0.4f, 0.42f, 0.62f), splitHighlights = new Color(0.72f, 0.52f, 0.4f), temperature = 10f,
                motesColor = new Color(1f, 0.8f, 0.6f, 0.6f), motesRise = 0.3f,
                musicBase = a.menuBase, musicDrive = a.menuDrive,
            };
            a.sectors = new[]
            {
                new SectorDefinition
                {
                    id = "S1", title = "КАЛИБРОВКА",
                    ruleText = "Подсказка в центре Врат показывает нужный цвет.\nВключите его на КПП и проведите Ядро рулём в проём того же цвета.",
                    protocols = GateProtocol.Direct, introduced = GateProtocol.Direct,
                    gateCount = 10, gateInterval = 7.6f, baseSpeed = 15f, apertures = new Vector2Int(1, 2), pathCurvature = 0.4f,
                    bodyMaterial = ms.body["Limestone"], groundMaterial = ms.ground["Limestone"],
                    rockMaterial = ms.rock["Limestone"], leafMaterial = ms.leaf,
                    fogColor = new Color(0.8f, 0.74f, 0.66f), fogDensity = 0.0046f,
                    skyTop = new Color(0.28f, 0.47f, 0.8f), skyHorizon = new Color(1f, 0.85f, 0.66f), skyBottom = new Color(0.55f, 0.5f, 0.45f),
                    sunColor = new Color(1f, 0.9f, 0.74f), sunIntensity = 2.4f, sunAngles = new Vector2(22f, 40f),
                    ambientColor = new Color(0.58f, 0.54f, 0.5f), architectureGlow = new Color(1f, 0.8f, 0.5f), exposure = 0f,
                    props = Props(), heroProps = new[] { Model("Env_Arch") }, keySemitones = -3,
                    nearProps = Bios("Colonnade", "Ruin", "Cypress", "Cypress", "Boulders", "Obelisk"),
                    farProps = Bios("Ziggurat", "Obelisk", "Colonnade"), floatProps = Bios("RockIsland"),
                    beamColor = new Color(1.6f, 1.25f, 0.7f),
                    mountainColor = new Color(0.62f, 0.46f, 0.4f), mountains = 1f, mountainStyle = 2f, clouds = 0.55f, aurora = 0f,
                    planetSize = 0.07f, planetColor = new Color(1f, 0.95f, 0.9f), planetDirection = new Vector3(-0.6f, 0.3f, 0.75f),
                    bloom = 1.0f, saturation = 10f, contrast = 12f, colorFilter = new Color(1f, 0.97f, 0.92f),
                    splitShadows = new Color(0.45f, 0.5f, 0.6f), splitHighlights = new Color(0.62f, 0.52f, 0.4f), temperature = 8f,
                    motesColor = new Color(1f, 0.85f, 0.5f, 0.7f), motesRise = 0.25f,
                    musicBase = Clip("Music/S1_Calibration_Base.ogg"), musicDrive = Clip("Music/S1_Calibration_Drive.ogg"),
                },
                new SectorDefinition
                {
                    id = "S2", title = "СМЕШЕНИЕ",
                    ruleText = "Два цвета в центре — нужен цвет ровно между ними на спектре.\nКрасный + жёлтый = оранжевый. Синий + зелёный = голубой.",
                    protocols = GateProtocol.Direct | GateProtocol.Blend, introduced = GateProtocol.Blend,
                    gateCount = 10, gateInterval = 7.4f, baseSpeed = 15.5f, apertures = new Vector2Int(2, 3), turbulenceChance = 0f, pathCurvature = 0.55f,
                    bodyMaterial = ms.body["Basalt"], groundMaterial = ms.ground["Basalt"],
                    rockMaterial = ms.rock["Basalt"], leafMaterial = ms.leaf,
                    fogColor = new Color(0.2f, 0.27f, 0.38f), fogDensity = 0.0062f,
                    skyTop = new Color(0.03f, 0.06f, 0.16f), skyHorizon = new Color(0.34f, 0.44f, 0.66f), skyBottom = new Color(0.05f, 0.06f, 0.1f),
                    sunColor = new Color(0.62f, 0.76f, 1f), sunIntensity = 1.3f, sunAngles = new Vector2(12f, -30f),
                    ambientColor = new Color(0.22f, 0.28f, 0.4f), architectureGlow = new Color(0.3f, 0.7f, 1f), exposure = 0.2f,
                    props = Props(), heroProps = new[] { Model("Env_Arch") }, keySemitones = 1,
                    nearProps = Bios("BasaltColumns", "Crystals", "Spire", "BasaltColumns", "Spire"),
                    farProps = Bios("Spire", "BasaltColumns", "Spire"), floatProps = Bios("RockIsland"),
                    beamColor = new Color(0.45f, 0.9f, 1.7f), density = 1.1f,
                    mountainColor = new Color(0.07f, 0.09f, 0.15f), mountains = 1.2f, mountainStyle = 1f, clouds = 0.85f, aurora = 0.55f, stars = 0.45f,
                    bloom = 1.25f, saturation = 6f, contrast = 18f, colorFilter = new Color(0.92f, 0.97f, 1.05f),
                    splitShadows = new Color(0.35f, 0.45f, 0.66f), splitHighlights = new Color(0.5f, 0.56f, 0.62f), temperature = -12f,
                    motesColor = new Color(0.55f, 0.8f, 1f, 0.6f), motesRise = -1.4f,
                    musicBase = Clip("Music/S2_Blend_Base.ogg"), musicDrive = Clip("Music/S2_Blend_Drive.ogg"),
                },
                new SectorDefinition
                {
                    id = "S3", title = "РИТМ",
                    ruleText = "Три цвета шагают по спектру — продолжите ритм на один шаг.\nНекоторые Врата медленно вращаются.",
                    protocols = GateProtocol.Direct | GateProtocol.Blend | GateProtocol.Sequence, introduced = GateProtocol.Sequence,
                    gateCount = 11, gateInterval = 7.2f, baseSpeed = 16f, apertures = new Vector2Int(2, 3), rotatingChance = 0.15f, rotationSpeed = 7f,
                    turbulenceChance = 0.05f, pathCurvature = 0.6f,
                    bodyMaterial = ms.body["Bronze"], groundMaterial = ms.ground["Bronze"],
                    rockMaterial = ms.rock["Bronze"], leafMaterial = ms.leaf,
                    fogColor = new Color(0.44f, 0.3f, 0.2f), fogDensity = 0.0056f,
                    skyTop = new Color(0.16f, 0.1f, 0.09f), skyHorizon = new Color(1f, 0.58f, 0.28f), skyBottom = new Color(0.2f, 0.12f, 0.08f),
                    sunColor = new Color(1f, 0.68f, 0.42f), sunIntensity = 2.1f, sunAngles = new Vector2(9f, 70f),
                    ambientColor = new Color(0.44f, 0.32f, 0.25f), architectureGlow = new Color(1f, 0.56f, 0.2f), exposure = 0f,
                    props = Props(Model("Env_GearRing")), heroProps = new[] { Model("Env_GearRing"), Model("Env_Arch") }, keySemitones = 4,
                    nearProps = Bios("Pipeworks", "GearTower", "Boulders", "Orrery"),
                    farProps = Bios("ClockTower", "GearTower", "Orrery", "ClockTower"), floatProps = Bios("RockIsland"),
                    beamColor = new Color(1.8f, 0.9f, 0.4f),
                    mountainColor = new Color(0.24f, 0.13f, 0.09f), mountains = 1f, mountainStyle = 3f, clouds = 0.3f,
                    planetSize = 0.12f, planetColor = new Color(1f, 0.6f, 0.35f), planetDirection = new Vector3(-0.3f, 0.2f, 0.9f),
                    bloom = 1.2f, saturation = 10f, contrast = 16f, colorFilter = new Color(1.05f, 0.95f, 0.86f),
                    splitShadows = new Color(0.4f, 0.45f, 0.55f), splitHighlights = new Color(0.7f, 0.5f, 0.3f), temperature = 15f,
                    motesColor = new Color(1f, 0.55f, 0.2f, 0.9f), motesRise = 1.6f,
                    musicBase = Clip("Music/S3_Rhythm_Base.ogg"), musicDrive = Clip("Music/S3_Rhythm_Drive.ogg"),
                },
                new SectorDefinition
                {
                    id = "S4", title = "ИНВЕРСИЯ",
                    ruleText = "Тёмный центр в цветном кольце — нужен противоположный цвет: 1↔7, 2↔6, 3↔5, 4↔4.\nЗнак «?» — просто оставьте цвет, с которым прошли прошлые Врата.",
                    protocols = GateProtocol.Direct | GateProtocol.Inversion | GateProtocol.Echo,
                    introduced = GateProtocol.Inversion | GateProtocol.Echo,
                    gateCount = 11, gateInterval = 7.2f, baseSpeed = 16.5f, apertures = new Vector2Int(2, 3), rotatingChance = 0.12f, rotationSpeed = 7f,
                    turbulenceChance = 0.05f, pathCurvature = 0.6f,
                    bodyMaterial = ms.body["FrostGlass"], groundMaterial = ms.ground["FrostGlass"],
                    rockMaterial = ms.rock["FrostGlass"], leafMaterial = ms.leaf,
                    fogColor = new Color(0.5f, 0.66f, 0.74f), fogDensity = 0.005f,
                    skyTop = new Color(0.06f, 0.24f, 0.46f), skyHorizon = new Color(0.78f, 0.93f, 0.97f), skyBottom = new Color(0.3f, 0.42f, 0.48f),
                    sunColor = new Color(1f, 0.97f, 0.92f), sunIntensity = 2.2f, sunAngles = new Vector2(30f, -60f),
                    ambientColor = new Color(0.44f, 0.56f, 0.62f), architectureGlow = new Color(0.3f, 1f, 0.9f), exposure = -0.1f,
                    props = Props(Model("Env_Shards")), heroProps = new[] { Model("Env_Shards"), Model("Env_Arch") }, keySemitones = -2,
                    nearProps = Bios("IceSpires", "GlassDome", "Crystals", "TwistTower", "IceSpires"),
                    farProps = Bios("IceSpires", "TwistTower", "GlassDome"), floatProps = Bios("FloatPyramid"),
                    beamColor = new Color(0.6f, 1.4f, 1.5f),
                    mountainColor = new Color(0.52f, 0.66f, 0.76f), mountains = 1.3f, mountainStyle = 1.4f, clouds = 0.4f, aurora = 0.85f, stars = 0.2f,
                    planetSize = 0.18f, planetColor = new Color(0.75f, 0.95f, 1f), planetDirection = new Vector3(0.5f, 0.3f, 0.8f),
                    bloom = 1.1f, saturation = 4f, contrast = 10f, colorFilter = new Color(0.95f, 1.02f, 1.05f),
                    splitShadows = new Color(0.4f, 0.5f, 0.6f), splitHighlights = new Color(0.55f, 0.6f, 0.62f), temperature = -15f,
                    motesColor = new Color(0.9f, 0.97f, 1f, 0.8f), motesRise = -0.6f,
                    musicBase = Clip("Music/S4_Inversion_Base.ogg"), musicDrive = Clip("Music/S4_Inversion_Drive.ogg"),
                },
                new SectorDefinition
                {
                    id = "S5", title = "ПРИЗМА",
                    ruleText = "Финал: все правила вместе. Не спешите — подсказка появится,\nесли цвет выбран неверно. Пройдите Призму!",
                    protocols = GateProtocol.Direct | GateProtocol.Blend | GateProtocol.Sequence | GateProtocol.Inversion | GateProtocol.Echo,
                    introduced = GateProtocol.None,
                    gateCount = 12, gateInterval = 6.8f, baseSpeed = 17f, apertures = new Vector2Int(2, 3), rotatingChance = 0.18f, rotationSpeed = 8f,
                    turbulenceChance = 0.1f, pathCurvature = 0.7f,
                    bodyMaterial = ms.body["Obsidian"], groundMaterial = ms.ground["Obsidian"],
                    rockMaterial = ms.rock["Obsidian"], leafMaterial = ms.leaf,
                    fogColor = new Color(0.07f, 0.05f, 0.1f), fogDensity = 0.0046f,
                    skyTop = new Color(0.02f, 0.01f, 0.05f), skyHorizon = new Color(0.28f, 0.12f, 0.38f), skyBottom = new Color(0.02f, 0.02f, 0.03f),
                    sunColor = new Color(0.8f, 0.6f, 1f), sunIntensity = 1.1f, sunAngles = new Vector2(6f, 10f),
                    ambientColor = new Color(0.22f, 0.16f, 0.28f), architectureGlow = new Color(0.85f, 0.55f, 1f), exposure = 0.3f,
                    props = Props(Model("Env_Shards")), heroProps = new[] { Model("Env_Prism"), Model("Env_Arch") }, keySemitones = 5,
                    nearProps = Bios("PrismCluster", "NeonSpire", "Crystals", "PrismCluster"),
                    farProps = Bios("Halo", "NeonSpire", "PrismCluster", "Halo"), floatProps = Bios("FloatShards", "FloatPyramid", "FloatShards"),
                    beamColor = new Color(1.2f, 0.7f, 1.8f), density = 1.1f,
                    mountainColor = new Color(0.03f, 0.02f, 0.06f), mountains = 1.2f, mountainStyle = 3f, clouds = 0.1f, aurora = 1f, stars = 1.5f,
                    planetSize = 0.3f, planetColor = new Color(0.85f, 0.6f, 1f), planetDirection = new Vector3(-0.4f, 0.3f, 0.85f),
                    bloom = 1.6f, saturation = 18f, contrast = 20f, colorFilter = new Color(1f, 0.95f, 1.05f),
                    splitShadows = new Color(0.5f, 0.4f, 0.66f), splitHighlights = new Color(0.56f, 0.5f, 0.6f), temperature = 0f,
                    motesColor = new Color(0.95f, 0.85f, 1f, 0.7f), motesRise = 0.4f,
                    musicBase = Clip("Music/S5_Prism_Base.ogg"), musicDrive = Clip("Music/S5_Prism_Drive.ogg"),
                },
            };
            EditorUtility.SetDirty(a);
            AssetDatabase.SaveAssets();
            Debug.Log("[Builder] registry ok");
            return a;
        }

        // ==========================================================================================
        static T Add<T>(GameObject go) where T : Component => go.AddComponent<T>();

        static void BuildScene(SpectraAssets a, VolumeProfile profile, MaterialSet ms)
        {
            Directory.CreateDirectory("Assets/Scenes");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // ---- lighting
            var sunGo = new GameObject("Sun");
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.85f;
            sun.intensity = 2f;
            sunGo.transform.rotation = Quaternion.Euler(24, 40, 0);
            RenderSettings.sun = sun;
            RenderSettings.skybox = ms.sky;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;

            var volGo = new GameObject("PostProcess");
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.sharedProfile = profile;

            // ---- systems
            var systems = new GameObject("Systems");
            Add<SpectraInput>(systems);
            Add<MotionPlatform>(systems);
            Add<HapticsBridge>(systems);
            Add<AudioDirector>(systems);
            Add<EmulatorOverlay>(systems);
            Add<AutoTest>(systems);

            // ---- world
            var world = new GameObject("World");
            var worldRoot = new GameObject("WorldRoot").transform;
            worldRoot.SetParent(world.transform, false);
            var envGo = new GameObject("Environment");
            envGo.transform.SetParent(world.transform, false);
            var env = envGo.AddComponent<EnvironmentDirector>();
            var gatesGo = new GameObject("Gates");
            gatesGo.transform.SetParent(world.transform, false);
            var gates = gatesGo.AddComponent<GateField>();
            var themeGo = new GameObject("Theme");
            themeGo.transform.SetParent(world.transform, false);
            var theme = themeGo.AddComponent<ThemeController>();
            theme.sun = sun;
            theme.volume = vol;
            theme.sky = ms.sky;

            // ---- rider + cockpit + camera
            var riderGo = new GameObject("Rider");
            var rider = riderGo.AddComponent<Rider>();
            var cockpit = (GameObject)PrefabUtility.InstantiatePrefab(a.cockpitPrefab);
            cockpit.name = "Cockpit";
            cockpit.transform.SetParent(riderGo.transform, false);
            foreach (var r in cockpit.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = ShadowCastingMode.Off;
            // Blender +Y (forward) may arrive as Unity -Z: the console must be in front of the eye point
            var console = cockpit.GetComponentsInChildren<Renderer>().FirstOrDefault(r => r.name.Contains("Console"));
            if (console != null && console.bounds.center.z < 0f)
            {
                cockpit.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                Debug.Log("[Builder] cockpit rotated 180° to face forward");
            }
            var wheelSpin = MakeWheelPivot(cockpit.transform);

            var offset = new GameObject("CameraOffset").transform;
            offset.SetParent(riderGo.transform, false);
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            camGo.transform.SetParent(offset, false);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.nearClipPlane = 0.03f;
            cam.farClipPlane = 2600f;
            cam.fieldOfView = 72f;
            cam.allowMSAA = true;
            cam.allowHDR = true;
            var camData = camGo.AddComponent<UniversalAdditionalCameraData>();
            camData.renderPostProcessing = true;
            camData.antialiasing = AntialiasingMode.None;
            camData.renderShadows = true;
            camGo.AddComponent<AudioListener>();

            var rig = riderGo.AddComponent<XRRig>();
            rig.cameraOffset = offset;
            rig.cam = cam;
            var ui = riderGo.AddComponent<UIManager>();
            ui.eyeAnchor = riderGo.transform;

            var probeGo = new GameObject("ReflectionProbe");
            probeGo.transform.SetParent(riderGo.transform, false);
            var probe = probeGo.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
            probe.size = new Vector3(5000, 5000, 5000);
            probe.resolution = 128;
            probe.hdr = true;
            probe.farClipPlane = 1500f;
            probe.clearFlags = ReflectionProbeClearFlags.Skybox;
            theme.probe = probe;

            // ---- particles
            var dust = MakeDust(riderGo.transform, ms.particle);
            var sparks = MakeSparks(world.transform, ms.particle);
            theme.motes = MakeMotes(riderGo.transform, ms.particle);

            // ---- game manager
            var gmGo = new GameObject("GameManager");
            var gm = gmGo.AddComponent<GameManager>();
            gm.worldRoot = worldRoot;
            gm.rider = rider;
            gm.theme = theme;
            gm.environment = env;
            gm.gates = gates;
            gm.ui = ui;
            gm.rig = rig;
            gm.cockpitWheel = wheelSpin;
            gm.speedDust = dust;
            gm.impactSparks = sparks;

            // ---- bHaptics runtime prefab (when the SDK is imported)
            var bh = AssetDatabase.FindAssets("bhaptics t:Prefab").Select(AssetDatabase.GUIDToAssetPath)
                .FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == "[bhaptics]");
            if (bh != null)
            {
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(bh));
                inst.name = "[bhaptics]";
                Debug.Log("[Builder] bHaptics prefab added: " + bh);
            }

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            Debug.Log("[Builder] scene ok");
        }

        /// <summary>Creates a pivot whose Z axis is the steering axis of the cockpit yoke.</summary>
        static Transform MakeWheelPivot(Transform cockpit)
        {
            var wheel = cockpit.GetComponentsInChildren<MeshFilter>().FirstOrDefault(m => m.name.Contains("Cockpit_Wheel"));
            if (wheel == null) { Debug.LogWarning("[Builder] cockpit wheel not found"); return null; }
            var b = wheel.sharedMesh.bounds;
            var size = b.size;
            int axis = size.x < size.y ? (size.x < size.z ? 0 : 2) : (size.y < size.z ? 1 : 2);
            var localAxis = axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward;
            var worldAxis = wheel.transform.TransformDirection(localAxis).normalized;
            // FBX hierarchies of rotated empties do not survive "bake space transform" reliably,
            // so the yoke is placed explicitly where the real G29 rim sits relative to the eyes.
            var pivot = new GameObject("WheelSpin").transform;
            pivot.SetParent(cockpit.parent != null ? cockpit.parent : cockpit, false);
            pivot.localPosition = new Vector3(0f, -0.5f, 0.4f);
            var normal = new Vector3(0f, -0.42f, 0.91f).normalized;       // rim tilted ~25° back towards the driver
            pivot.localRotation = Quaternion.LookRotation(normal, Vector3.Cross(normal, Vector3.right));
            wheel.transform.SetParent(pivot, true);
            wheel.transform.rotation = Quaternion.FromToRotation(worldAxis, pivot.forward) * wheel.transform.rotation;
            wheel.transform.position += pivot.position - wheel.transform.TransformPoint(b.center);
            return pivot;
        }

        static ParticleSystem MakeDust(Transform parent, Material mat)
        {
            var go = new GameObject("SpeedDust");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0, 0, 45);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.startLifetime = 3f;
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.13f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.95f, 0.85f, 0.55f), new Color(0.7f, 0.85f, 1f, 0.35f));
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 900;
            var em = ps.emission;
            em.rateOverTime = 80f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(34, 20, 70);
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.2f), new GradientAlphaKey(1, 0.8f), new GradientAlphaKey(0, 1) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = ShadowCastingMode.Off;
            return ps;
        }

        /// <summary>World "air": pollen, rain streaks, embers, snow or spectral glitter (colour/velocity set per sector).</summary>
        static ParticleSystem MakeMotes(Transform parent, Material mat)
        {
            var go = new GameObject("AmbientMotes");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0, 2, 30);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(4f, 7f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.16f);
            main.startColor = new Color(1f, 0.9f, 0.7f, 0.6f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 700;
            var em = ps.emission;
            em.rateOverTime = 110f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(70, 34, 90);
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.6f;
            noise.frequency = 0.25f;
            noise.quality = ParticleSystemNoiseQuality.Low;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.2f), new GradientAlphaKey(1, 0.75f), new GradientAlphaKey(0, 1) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.maxParticleSize = 0.02f;
            return ps;
        }

        static ParticleSystem MakeSparks(Transform parent, Material mat)
        {
            var go = new GameObject("ImpactSparks");
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(5f, 18f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.16f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.8f, 0.5f), new Color(1f, 0.4f, 0.2f));
            main.gravityModifier = 0.6f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 400;
            var em = ps.emission;
            em.rateOverTime = 0f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.4f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.05f;
            r.lengthScale = 2f;
            r.shadowCastingMode = ShadowCastingMode.Off;
            return ps;
        }

        // ==========================================================================================
        static void ConfigureXR()
        {
            const string dir = "Assets/XR";
            Directory.CreateDirectory(dir);
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget perTarget) || perTarget == null)
            {
                perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(perTarget, dir + "/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTarget, true);
            }
            var group = BuildTargetGroup.Standalone;
            var general = perTarget.SettingsForBuildTarget(group);
            if (general == null)
            {
                general = ScriptableObject.CreateInstance<XRGeneralSettings>();
                general.name = "Standalone Settings";
                var manager = ScriptableObject.CreateInstance<XRManagerSettings>();
                manager.name = "Standalone Providers";
                general.Manager = manager;
                AssetDatabase.AddObjectToAsset(general, perTarget);
                AssetDatabase.AddObjectToAsset(manager, perTarget);
                perTarget.SetSettingsForBuildTarget(group, general);
            }
            general.InitManagerOnStart = false;   // XRRig starts XR itself and falls back to desktop
            bool ok = XRPackageMetadataStore.AssignLoader(general.Manager, "UnityEngine.XR.OpenXR.OpenXRLoader", group);
            EditorUtility.SetDirty(general);
            EditorUtility.SetDirty(perTarget);

            var openxr = UnityEngine.XR.OpenXR.OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            if (openxr != null)
            {
                openxr.renderMode = UnityEngine.XR.OpenXR.OpenXRSettings.RenderMode.SinglePassInstanced;
                foreach (var f in openxr.GetFeatures())
                {
                    var n = f.GetType().Name;
                    if (n == "OculusTouchControllerProfile" || n == "MetaQuestTouchPlusControllerProfile" || n == "KHRSimpleControllerProfile")
                        f.enabled = true;
                }
                EditorUtility.SetDirty(openxr);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[Builder] XR configured: loader assigned={ok}, openxr settings={(openxr != null)}");
        }
    }
}
