using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

public static class WinterRenderSetup
{
    private const string RendererPath = "Assets/Settings/PC_Renderer.asset";
    private const string OutlineMaterialPath = "Assets/Settings/WinterInkOutline.mat";
    private const string ProfilePath = "Assets/Settings/WinterVolume.asset";
    private const string ArenaPath = "Assets/Scenes/Arena.unity";
    private const string FeatureName = "Winter Ink Outline";
    private const string VolumeName = "Winter Volume";

    [MenuItem("Breakpoint/Winter Render Setup")]
    public static void Apply()
    {
        if (Application.isBatchMode)
            return;

        var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
        var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Art/Shaders/InkOutline.shader");
        if (renderer == null || shader == null)
            throw new InvalidOperationException("The PC renderer and the imported ink outline shader are required.");

        var originalScene = SceneManager.GetActiveScene();
        var arena = SceneManager.GetSceneByPath(ArenaPath);
        bool openedArena = !arena.isLoaded;
        if (openedArena)
            arena = EditorSceneManager.OpenScene(ArenaPath, OpenSceneMode.Additive);

        try
        {
            var roots = arena.GetRootGameObjects();
            var camera = roots.SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .FirstOrDefault(candidate => candidate.name == "Main Camera" && candidate.CompareTag("MainCamera"));
            if (camera == null)
                throw new InvalidOperationException("Arena.unity must contain its tagged Main Camera.");

            var outlineMaterial = AssetDatabase.LoadAssetAtPath<Material>(OutlineMaterialPath);
            if (outlineMaterial == null)
            {
                if (AssetDatabase.GetMainAssetTypeAtPath(OutlineMaterialPath) != null)
                    throw new InvalidOperationException("The winter outline material path is occupied by another asset.");

                outlineMaterial = new Material(shader);
                AssetDatabase.CreateAsset(outlineMaterial, OutlineMaterialPath);
            }

            outlineMaterial.shader = shader;
            EditorUtility.SetDirty(outlineMaterial);
            ConfigureOutline(renderer, outlineMaterial);

            var profile = ConfigureProfile();
            var volume = roots.Where(root => root.name == VolumeName)
                .Select(root => root.GetComponent<Volume>())
                .FirstOrDefault(candidate => candidate != null);
            if (volume == null)
            {
                SceneManager.SetActiveScene(arena);
                volume = new GameObject(VolumeName).AddComponent<Volume>();
            }

            volume.isGlobal = true;
            volume.sharedProfile = profile;

            var cameraData = camera.GetUniversalAdditionalCameraData();
            cameraData.renderPostProcessing = true;
            cameraData.volumeLayerMask |= 1 << volume.gameObject.layer;

            AssetDatabase.SaveAssetIfDirty(outlineMaterial);
            AssetDatabase.SaveAssetIfDirty(renderer);
            AssetDatabase.SaveAssetIfDirty(profile);
            EditorSceneManager.MarkSceneDirty(arena);
            if (!EditorSceneManager.SaveScene(arena))
                throw new InvalidOperationException("The winter renderer assets were saved, but Arena.unity could not be saved.");
        }
        finally
        {
            if (originalScene.IsValid() && originalScene.isLoaded)
                SceneManager.SetActiveScene(originalScene);
            if (openedArena && !arena.isDirty)
                EditorSceneManager.CloseScene(arena, true);
        }
    }

    private static void ConfigureOutline(UniversalRendererData renderer, Material material)
    {
        var feature = renderer.rendererFeatures.OfType<FullScreenPassRendererFeature>()
            .FirstOrDefault(candidate => candidate.name == FeatureName);
        if (feature == null)
        {
            feature = AssetDatabase.LoadAllAssetsAtPath(RendererPath).OfType<FullScreenPassRendererFeature>()
                .FirstOrDefault(candidate => candidate.name == FeatureName);
            if (feature == null)
            {
                feature = ScriptableObject.CreateInstance<FullScreenPassRendererFeature>();
                feature.name = FeatureName;
                feature.hideFlags |= HideFlags.HideInHierarchy;
                AssetDatabase.AddObjectToAsset(feature, renderer);
            }
        }

        feature.injectionPoint = FullScreenPassRendererFeature.InjectionPoint.BeforeRenderingPostProcessing;
        feature.requirements = ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal;
        feature.fetchColorBuffer = true;
        feature.bindDepthStencilAttachment = false;
        feature.passMaterial = material;
        feature.passIndex = 0;
        feature.SetActive(true);
        feature.Create();
        EditorUtility.SetDirty(feature);

        if (!renderer.rendererFeatures.Contains(feature))
        {
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId))
                throw new InvalidOperationException("The winter outline renderer feature has no asset file ID.");

            var serializedRenderer = new SerializedObject(renderer);
            var features = serializedRenderer.FindProperty("m_RendererFeatures");
            var featureMap = serializedRenderer.FindProperty("m_RendererFeatureMap");
            int index = features.arraySize;
            features.arraySize = index + 1;
            featureMap.arraySize = index + 1;
            features.GetArrayElementAtIndex(index).objectReferenceValue = feature;
            featureMap.GetArrayElementAtIndex(index).longValue = localId;
            serializedRenderer.ApplyModifiedPropertiesWithoutUndo();
        }

        renderer.SetDirty();
        EditorUtility.SetDirty(renderer);
    }

    private static VolumeProfile ConfigureProfile()
    {
        var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
        if (profile == null)
        {
            if (AssetDatabase.GetMainAssetTypeAtPath(ProfilePath) != null)
                throw new InvalidOperationException("The winter volume profile path is occupied by another asset.");

            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, ProfilePath);
        }

        var bloom = GetOrAddOverride<Bloom>(profile);
        bloom.threshold.Override(1.3f);
        bloom.intensity.Override(0.20f);
        bloom.scatter.Override(0.55f);

        var vignette = GetOrAddOverride<Vignette>(profile);
        vignette.color.Override(new Color(0.04f, 0.06f, 0.11f));
        vignette.intensity.Override(0.14f);
        vignette.smoothness.Override(0.50f);

        var whiteBalance = GetOrAddOverride<WhiteBalance>(profile);
        whiteBalance.temperature.Override(-8f);

        EditorUtility.SetDirty(profile);
        return profile;
    }

    private static T GetOrAddOverride<T>(VolumeProfile profile) where T : VolumeComponent
    {
        if (!profile.TryGet(out T component))
        {
            component = profile.Add<T>();
            AssetDatabase.AddObjectToAsset(component, profile);
        }

        component.active = true;
        EditorUtility.SetDirty(component);
        return component;
    }
}
