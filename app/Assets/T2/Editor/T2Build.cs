using System;
using System.IO;
using System.Linq;
using Meta.XR;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;

// Hela projektuppsättningen och bygget som kod, så att allt går att köra headless:
//   Unity -batchmode -quit -projectPath app -buildTarget Android -executeMethod T2Build.Build
// (tools/build-apk.sh gör det och installerar på ett anslutet headset.)
public static class T2Build
{
    const string ScenePath = "Assets/T2/T2.unity";
    const string SecretsPath = "Assets/T2/Resources/t2_secrets.json";
    const string ApkPath = "../build/T2Scanner.apk";
    const string PackageId = "com.bjarby.t2scanner";

    [MenuItem("T2/Setup project")]
    public static void Setup()
    {
        Log("Spelarinställningar");
        PlayerSettings.companyName = "Bjarby";
        PlayerSettings.productName = "T2 Scanner";
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, PackageId);
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel32;
        PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel34;
        PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.Activity;
        PlayerSettings.Android.forceInternetPermission = true;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
        PlayerSettings.colorSpace = ColorSpace.Linear;
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;

        SetupXR();
        SetupMeta();
        SetupUrp();
        ImportTmpEssentials();
        BuildScene();
        AssetDatabase.SaveAssets();
        Log("Uppsättning klar");
    }

    static void SetupXR()
    {
        Log("XR Management + OpenXR");
        EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget perTarget);
        if (perTarget == null)
        {
            Directory.CreateDirectory("Assets/XR");
            perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
            AssetDatabase.CreateAsset(perTarget, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
            EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTarget, true);
        }
        if (!perTarget.HasSettingsForBuildTarget(BuildTargetGroup.Android)) perTarget.CreateDefaultSettingsForBuildTarget(BuildTargetGroup.Android);
        if (!perTarget.HasManagerSettingsForBuildTarget(BuildTargetGroup.Android)) perTarget.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);
        var general = perTarget.SettingsForBuildTarget(BuildTargetGroup.Android);
        general.InitManagerOnStart = true;
        XRPackageMetadataStore.AssignLoader(general.Manager, typeof(OpenXRLoader).FullName, BuildTargetGroup.Android);

        // Funktionslistan fylls inte i förrän OpenXR har letat upp dem — på ett nytt projekt är den annars tom.
        // MetaXRFeature måste vara på: Metas byggsteg stänger då av de dubbla libopenxr_loader.so-kopiorna.
        FeatureHelpers.RefreshFeatures(BuildTargetGroup.Android);
        var oxr = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
        oxr.renderMode = OpenXRSettings.RenderMode.SinglePassInstanced;
        string[] wanted = { "MetaQuestFeature", "MetaXRFeature", "OculusTouchControllerProfile", "MetaQuestTouchPlusControllerProfile", "HandTracking", "MetaHandTrackingAim" };
        foreach (var f in oxr.GetFeatures())
        {
            if (wanted.Contains(f.GetType().Name)) f.enabled = true;
            Log($"  OpenXR-funktion {f.GetType().Name}: {(f.enabled ? "på" : "av")}");
            EditorUtility.SetDirty(f);
        }
        foreach (var must in new[] { "MetaQuestFeature", "MetaXRFeature" })
            if (!oxr.GetFeatures().Any(f => f.GetType().Name == must && f.enabled))
                throw new BuildFailedException($"[T2] OpenXR-funktionen {must} gick inte att slå på");
        EditorUtility.SetDirty(oxr);
        EditorUtility.SetDirty(general);
        EditorUtility.SetDirty(perTarget);
    }

    static void SetupMeta()
    {
        Log("Meta-projektkonfiguration och AndroidManifest");
        var cfg = OVRProjectConfig.CachedProjectConfig;
        cfg.insightPassthroughSupport = OVRProjectConfig.FeatureSupport.Required;
        cfg.isPassthroughCameraAccessEnabled = true;
        cfg.handTrackingSupport = OVRProjectConfig.HandTrackingSupport.ControllersAndHands;
        cfg.sceneSupport = OVRProjectConfig.FeatureSupport.None; // Depth API kräver com.unity.xr.meta-openxr med OpenXR — inte med än
        foreach (var d in new[] { OVRProjectConfig.DeviceType.Quest3, OVRProjectConfig.DeviceType.Quest3S })
            if (!cfg.targetDeviceTypes.Contains(d)) cfg.targetDeviceTypes.Add(d);
        OVRProjectConfig.CommitProjectConfig(cfg);
        // Skriver Assets/Plugins/Android/AndroidManifest.xml med passthrough och HEADSET_CAMERA
        OVRManifestPreprocessor.GenerateOrUpdateAndroidManifest(true);
    }

    static void SetupUrp()
    {
        Log("URP för Quest: ingen HDR, 4× MSAA");
        foreach (var guid in AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset"))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.StartsWith("Assets/")) continue;
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
            urp.supportsHDR = false;
            urp.msaaSampleCount = 4;
            urp.renderScale = 1f;
            EditorUtility.SetDirty(urp);
        }
    }

    // TMP Essential Resources ligger incheckade i Assets/TextMesh Pro (uppackade ur ugui-paketet).
    // AssetDatabase.ImportPackage är asynkron i batchläge och hinner inte före bygget, därför ingen import här.
    static void ImportTmpEssentials()
    {
        if (!File.Exists("Assets/TextMesh Pro/Resources/TMP Settings.asset"))
            throw new BuildFailedException("[T2] Assets/TextMesh Pro saknas — utan TMP Settings blir HUD:en tom");
    }

    static void BuildScene()
    {
        Log("Bygger scenen");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var rigPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.meta.xr.sdk.core/Prefabs/OVRCameraRig.prefab");
        var rig = (GameObject)PrefabUtility.InstantiatePrefab(rigPrefab);
        // Prefaben har redan en OVRManager (refererad via GUID). En andra instans förstör sig själv,
        // och då försvinner både passthrough och OVRInput — återanvänd den befintliga.
        var manager = rig.GetComponent<OVRManager>();
        if (manager == null) manager = rig.AddComponent<OVRManager>();
        manager.isInsightPassthroughEnabled = true;
        if (rig.GetComponentsInChildren<OVRManager>(true).Length != 1)
            throw new BuildFailedException("[T2] scenen måste ha exakt en OVRManager");
        var passthrough = rig.AddComponent<OVRPassthroughLayer>();

        // Passthrough syns bara om kameran rensar till genomskinligt svart och inte efterbehandlar
        var rigComp = rig.GetComponent<OVRCameraRig>();
        Transform head = rigComp.centerEyeAnchor;
        foreach (var c in rig.GetComponentsInChildren<Camera>(true))
        {
            c.clearFlags = CameraClearFlags.SolidColor;
            c.backgroundColor = new Color(0, 0, 0, 0);
            c.allowHDR = false;
            var data = c.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
        }

        var appGo = new GameObject("T2");
        var cam = appGo.AddComponent<PassthroughCameraAccess>();
        cam.CameraPosition = PassthroughCameraAccess.CameraPositionType.Left;
        cam.RequestedResolution = new Vector2Int(1280, 960);
        cam.enabled = false; // slås på när användaren gett kamerabehörighet
        var app = appGo.AddComponent<T2.T2App>();
        app.cam = cam;
        app.passthrough = passthrough;
        app.head = head;

        Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
        EditorSceneManager.SaveScene(scene, ScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
    }

    // Anropas från tools/build-apk.sh
    public static void Build()
    {
        Setup();
        var key = Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");
        if (string.IsNullOrEmpty(key))
        {
            Debug.LogError("[T2] OPENROUTER_API_KEY saknas i miljön");
            EditorApplication.Exit(2);
            return;
        }
        var secrets = new JObject { ["openrouter_key"] = key };
        var model = Environment.GetEnvironmentVariable("T2_MODEL");
        if (!string.IsNullOrEmpty(model)) secrets["model"] = model;
        File.WriteAllText(SecretsPath, secrets.ToString());
        AssetDatabase.ImportAsset(SecretsPath);

        BuildReport report;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(ApkPath)));
            report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = ApkPath,
                target = BuildTarget.Android,
                options = BuildOptions.None,
            });
        }
        finally
        {
            // Nyckeln ska bara finnas i APK:n, aldrig kvar i projektet
            AssetDatabase.DeleteAsset(SecretsPath);
        }
        Log($"Bygget: {report.summary.result}, {report.summary.totalSize / (1024 * 1024)} MB, {report.summary.totalErrors} fel");
        EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
    }

    static void Log(string msg) => Debug.Log("[T2] " + msg);
}
