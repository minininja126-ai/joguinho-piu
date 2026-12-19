using System;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace Kinesis.EditorTools
{
    public static class ProjectBuilder
    {
        [MenuItem("Kinesis/Configure and Build Windows x64")]
        public static void ConfigureAndBuildWindows()
        {
            try
            {
                Debug.Log("[KinesisBuilder] Configuring assets and project settings...");
                ConfigureImporters();
                ConfigureRelayModelAndAnimator();
                CreatePersistentMaterials();
                CreateAndRegisterMainScene();
                ConfigurePlayerSettings();

                string projectRoot = Directory.GetParent(Application.dataPath).FullName;
                string rootFolder = Directory.GetParent(projectRoot).FullName;
                string buildDir = Path.Combine(rootFolder, "Build");
                Directory.CreateDirectory(buildDir);
                string exePath = Path.Combine(buildDir, "KinesisAim.exe");

                var options = new BuildPlayerOptions
                {
                    scenes = new[] { "Assets/Scenes/MainScene.unity" },
                    locationPathName = exePath,
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.None
                };

                Debug.Log("[KinesisBuilder] Building Windows x64 player to: " + exePath);
                BuildReport report = BuildPipeline.BuildPlayer(options);
                if (report.summary.result != BuildResult.Succeeded)
                {
                    Debug.LogError("[KinesisBuilder] Build failed: " + report.summary.result + " (errors: " + report.summary.totalErrors + ")");
                    if (Application.isBatchMode) EditorApplication.Exit(1);
                    return;
                }

                Debug.Log("[KinesisBuilder] Build succeeded! Size: " + report.summary.totalSize + " bytes.");
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }

        private static void ConfigureImporters()
        {
            string[] crosshairGuids = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/Resources/Crosshairs" });
            foreach (string guid in crosshairGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer != null)
                {
                    bool changed = false;
                    if (!importer.alphaIsTransparency) { importer.alphaIsTransparency = true; changed = true; }
                    if (importer.mipmapEnabled) { importer.mipmapEnabled = false; changed = true; }
                    if (!importer.isReadable) { importer.isReadable = true; changed = true; }
                    if (importer.filterMode != FilterMode.Bilinear) { importer.filterMode = FilterMode.Bilinear; changed = true; }
                    if (importer.textureCompression != TextureImporterCompression.Uncompressed) { importer.textureCompression = TextureImporterCompression.Uncompressed; changed = true; }
                    if (changed) importer.SaveAndReimport();
                }
            }

            if (AssetDatabase.IsValidFolder("Assets/Resources/Textures/PBR"))
            {
                string[] pbrGuids = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/Resources/Textures/PBR" });
                foreach (string guid in pbrGuids)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                    if (importer != null)
                    {
                        bool isNormal = path.Contains("Normal");
                        bool changed = false;
                        if (isNormal && importer.textureType != TextureImporterType.NormalMap)
                        {
                            importer.textureType = TextureImporterType.NormalMap;
                            changed = true;
                        }
                        if (importer.wrapMode != TextureWrapMode.Repeat) { importer.wrapMode = TextureWrapMode.Repeat; changed = true; }
                        if (importer.filterMode != FilterMode.Trilinear) { importer.filterMode = FilterMode.Trilinear; changed = true; }
                        if (importer.anisoLevel != 4) { importer.anisoLevel = 4; changed = true; }
                        if (changed) importer.SaveAndReimport();
                    }
                }
            }

            if (AssetDatabase.IsValidFolder("Assets/Resources/Textures/Icons"))
            {
                string[] iconGuids = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/Resources/Textures/Icons" });
                foreach (string guid in iconGuids)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                    if (importer != null)
                    {
                        bool changed = false;
                        if (!importer.alphaIsTransparency) { importer.alphaIsTransparency = true; changed = true; }
                        if (importer.mipmapEnabled) { importer.mipmapEnabled = false; changed = true; }
                        if (importer.wrapMode != TextureWrapMode.Clamp) { importer.wrapMode = TextureWrapMode.Clamp; changed = true; }
                        if (changed) importer.SaveAndReimport();
                    }
                }
            }

            const string appIconPath = "Assets/Resources/Icons/KinesisAppIcon.png";
            if (File.Exists(appIconPath))
            {
                var iconImp = AssetImporter.GetAtPath(appIconPath) as TextureImporter;
                if (iconImp != null && (!iconImp.alphaIsTransparency || iconImp.mipmapEnabled || iconImp.textureCompression != TextureImporterCompression.Uncompressed))
                {
                    iconImp.alphaIsTransparency = true;
                    iconImp.mipmapEnabled = false;
                    iconImp.textureCompression = TextureImporterCompression.Uncompressed;
                    iconImp.SaveAndReimport();
                }
            }

            string[] soundGuids = AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Resources/Sounds" });
            foreach (string guid in soundGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = AssetImporter.GetAtPath(path) as AudioImporter;
                if (importer != null)
                {
                    var sample = importer.defaultSampleSettings;
                    if (sample.loadType != AudioClipLoadType.DecompressOnLoad)
                    {
                        sample.loadType = AudioClipLoadType.DecompressOnLoad;
                        importer.defaultSampleSettings = sample;
                        importer.SaveAndReimport();
                    }
                }
            }
        }

        private static void ConfigureRelayModelAndAnimator()
        {
            const string fbxPath = "Assets/Resources/Models/Relay.fbx";
            const string ctrlPath = "Assets/Resources/Models/RelayAnimator.controller";

            if (!File.Exists(fbxPath))
            {
                Debug.LogWarning("[KinesisBuilder] Relay.fbx not found at " + fbxPath);
                return;
            }

            AssetDatabase.ImportAsset(fbxPath, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (importer == null)
            {
                Debug.LogError("[KinesisBuilder] Could not get ModelImporter for " + fbxPath);
                return;
            }

            importer.animationType = ModelImporterAnimationType.Generic;
            importer.importAnimation = true;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.SaveAndReimport();

            ModelImporterClipAnimation[] clips = importer.clipAnimations;
            if (clips == null || clips.Length == 0)
                clips = importer.defaultClipAnimations;

            if (clips != null && clips.Length > 0)
            {
                for (int i = 0; i < clips.Length; i++)
                {
                    clips[i].loopTime = true;
                    Debug.Log($"[KinesisBuilder] Relay FBX clip[{i}]: {clips[i].name} (loopTime=true)");
                }
                importer.clipAnimations = clips;
                importer.SaveAndReimport();
            }

            AnimationClip idleClip = null;
            AnimationClip strafeLeftClip = null;
            AnimationClip strafeRightClip = null;
            AnimationClip crouchClip = null;

            UnityEngine.Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(fbxPath);
            foreach (UnityEngine.Object obj in subAssets)
            {
                if (obj is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                {
                    Debug.Log($"[KinesisBuilder] Found AnimationClip: {clip.name} len={clip.length:0.00}s loop={clip.isLooping}");
                    string n = clip.name.ToLowerInvariant();
                    if (n.Contains("idle")) idleClip = clip;
                    else if (n.Contains("strafeleft") || n.Contains("left")) strafeLeftClip = clip;
                    else if (n.Contains("straferight") || n.Contains("right")) strafeRightClip = clip;
                    else if (n.Contains("crouch")) crouchClip = clip;
                }
            }

            if (idleClip == null)
            {
                Debug.LogWarning("[KinesisBuilder] Idle clip not found in Relay.fbx; skipping AnimatorController build.");
                return;
            }

            if (File.Exists(ctrlPath))
                AssetDatabase.DeleteAsset(ctrlPath);

            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
            controller.AddParameter("StrafeX", AnimatorControllerParameterType.Float);
            controller.AddParameter("Crouch", AnimatorControllerParameterType.Float);
            controller.AddParameter(new AnimatorControllerParameter
            {
                name = "AnimSpeed",
                type = AnimatorControllerParameterType.Float,
                defaultFloat = 1f
            });

            AnimatorStateMachine sm = controller.layers[0].stateMachine;
            AnimatorState locoState = controller.CreateBlendTreeInController("Locomotion", out BlendTree blendTree, 0);
            blendTree.name = "LocomotionTree";
            blendTree.blendType = BlendTreeType.Simple1D;
            blendTree.blendParameter = "StrafeX";
            blendTree.useAutomaticThresholds = false;
            blendTree.AddChild(strafeLeftClip != null ? strafeLeftClip : idleClip, -1f);
            blendTree.AddChild(idleClip, 0f);
            blendTree.AddChild(strafeRightClip != null ? strafeRightClip : idleClip, 1f);
            locoState.speedParameterActive = true;
            locoState.speedParameter = "AnimSpeed";

            AnimatorState crouchState = sm.AddState("CrouchState");
            crouchState.motion = crouchClip != null ? crouchClip : idleClip;

            AnimatorStateTransition toCrouch = locoState.AddTransition(crouchState);
            toCrouch.hasExitTime = false;
            toCrouch.duration = 0.09f;
            toCrouch.AddCondition(AnimatorConditionMode.Greater, 0.45f, "Crouch");

            AnimatorStateTransition toStand = crouchState.AddTransition(locoState);
            toStand.hasExitTime = false;
            toStand.duration = 0.08f;
            toStand.AddCondition(AnimatorConditionMode.Less, 0.38f, "Crouch");

            // Preview Relay bounds and Head bone metrics in logs
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (prefab != null)
            {
                GameObject inst = UnityEngine.Object.Instantiate(prefab);
                inst.transform.position = Vector3.zero;
                SkinnedMeshRenderer smr = inst.GetComponentInChildren<SkinnedMeshRenderer>();
                if (smr != null)
                    Debug.Log($"[KinesisBuilder] Relay bounds: min={smr.bounds.min} max={smr.bounds.max} size={smr.bounds.size}");
                Transform headBone = FindDeepChild(inst.transform, "Head");
                if (headBone != null)
                    Debug.Log($"[KinesisBuilder] Relay Head bone: pos={headBone.position} lossyScale={headBone.lossyScale}");
                UnityEngine.Object.DestroyImmediate(inst);
            }

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        private static Transform FindDeepChild(Transform parent, string name)
        {
            if (string.Equals(parent.name, name, StringComparison.OrdinalIgnoreCase))
                return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform res = FindDeepChild(parent.GetChild(i), name);
                if (res != null) return res;
            }
            return null;
        }

        private static void CreatePersistentMaterials()
        {
            Directory.CreateDirectory("Assets/Resources/Materials");
            Shader baseShader = Shader.Find("Kinesis/TacticalSurface") ?? Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Unlit/Color");
            Shader floorShader = Shader.Find("Kinesis/TacticalFloor") ?? baseShader;
            Shader targetShader = Shader.Find("Kinesis/TargetFresnel") ?? baseShader;
            Shader skyShader = Shader.Find("Kinesis/EsportsSky");
            if (baseShader == null)
                throw new InvalidOperationException("No valid base shader found for arena/target materials.");

            CreateOrUpdateMaterial("Assets/Resources/Materials/ArenaWallMat.mat", baseShader, new Color(0.16f, 0.19f, 0.25f, 1f));
            CreateOrUpdateMaterial("Assets/Resources/Materials/ArenaFloorMat.mat", floorShader, new Color(0.085f, 0.105f, 0.145f, 1f));
            CreateOrUpdateMaterial("Assets/Resources/Materials/CoverWallMat.mat", baseShader, new Color(0.24f, 0.27f, 0.33f, 1f));
            CreateOrUpdateMaterial("Assets/Resources/Materials/AccentStripMat.mat", baseShader, new Color(0.18f, 0.62f, 0.76f, 1f));
            CreateOrUpdateMaterial("Assets/Resources/Materials/TargetHeadMat.mat", targetShader, new Color(1.00f, 0.30f, 0.22f, 1f));
            CreateOrUpdateMaterial("Assets/Resources/Materials/TargetBodyMat.mat", targetShader, new Color(0.92f, 0.45f, 0.22f, 1f));
            CreateOrUpdateMaterial("Assets/Resources/Materials/TargetHitMat.mat", targetShader, new Color(0.22f, 0.96f, 0.88f, 1f));
            CreateOrUpdateMaterial("Assets/Resources/Materials/ValConcreteMat.mat", baseShader, new Color(0.23f, 0.24f, 0.27f, 1f));
            CreateOrUpdateMaterial("Assets/Resources/Materials/ValDarkWallMat.mat", baseShader, new Color(0.15f, 0.17f, 0.20f, 1f));
            CreateOrUpdateMaterial("Assets/Resources/Materials/ValTrimMat.mat", baseShader, new Color(0.52f, 0.42f, 0.30f, 1f));
            CreateOrUpdateMaterial("Assets/Resources/Materials/ValWarmStripMat.mat", baseShader, new Color(0.95f, 0.74f, 0.44f, 1f));
            CreateOrUpdateMaterial("Assets/Resources/Materials/OwDeckMat.mat", baseShader, new Color(0.20f, 0.27f, 0.36f, 1f));
            CreateOrUpdateMaterial("Assets/Resources/Materials/OwDarkMetalMat.mat", baseShader, new Color(0.13f, 0.17f, 0.24f, 1f));
            CreateOrUpdateMaterial("Assets/Resources/Materials/OwAccentMat.mat", baseShader, new Color(0.22f, 0.78f, 0.94f, 1f));
            CreateOrUpdateMaterial("Assets/Resources/Materials/OwGlassMat.mat", baseShader, new Color(0.14f, 0.38f, 0.52f, 1f));
            if (skyShader != null)
                CreateOrUpdateMaterial("Assets/Resources/Materials/EsportsSkyMat.mat", skyShader, Color.white);
            Shader agentShader = Shader.Find("Kinesis/AgentMesh") ?? baseShader;
            CreateOrUpdateMaterial("Assets/Resources/Materials/AgentMeshMat.mat", agentShader, Color.white);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        private static void CreateOrUpdateMaterial(string assetPath, Shader shader, Color color)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (mat == null)
            {
                mat = new Material(shader);
                mat.color = color;
                AssetDatabase.CreateAsset(mat, assetPath);
            }
            else
            {
                mat.shader = shader;
                mat.color = color;
                EditorUtility.SetDirty(mat);
            }
        }

        private static void CreateAndRegisterMainScene()
        {
            Directory.CreateDirectory("Assets/Scenes");
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var appGo = new GameObject("KinesisApp");
            appGo.AddComponent<AppBootstrap>();

            var esGo = new GameObject("EventSystem");
            esGo.AddComponent<EventSystem>();
            esGo.AddComponent<StandaloneInputModule>();

            string scenePath = "Assets/Scenes/MainScene.unity";
            EditorSceneManager.SaveScene(scene, scenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(scenePath, true) };
        }

        private static void ConfigurePlayerSettings()
        {
            PlayerSettings.productName = "Kinesis Aim";
            PlayerSettings.companyName = "Kinesis";
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.defaultScreenWidth = 1920;
            PlayerSettings.defaultScreenHeight = 1080;
            PlayerSettings.runInBackground = true;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);

            Texture2D iconTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/Icons/KinesisAppIcon.png");
            if (iconTex != null)
            {
                int[] sizes = PlayerSettings.GetIconSizes(NamedBuildTarget.Standalone, IconKind.Any);
                if (sizes != null && sizes.Length > 0)
                {
                    var icons = new Texture2D[sizes.Length];
                    for (int i = 0; i < icons.Length; i++) icons[i] = iconTex;
                    PlayerSettings.SetIcons(NamedBuildTarget.Standalone, icons, IconKind.Any);
                }
            }
        }
    }
}
