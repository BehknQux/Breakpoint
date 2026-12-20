using System;
using System.IO;
using System.Linq;
using Breakpoint.Game;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Breakpoint.Editor
{
    [InitializeOnLoad]
    public static class MixamoRifleSetup
    {
        private const string ModelFolder = "Assets/Art/Characters/RifleLocomotion";
        private const string ModelPath = ModelFolder + "/Y Bot.fbx";
        private const string ControllerPath = ModelFolder + "/BotRifleAnimator.controller";
        private const string MaterialFolder = "Assets/Art/Materials";
        private const string MaterialPath = MaterialFolder + "/RifleStick.mat";
        private const string PrefabFolder = "Assets/Prefabs";
        private const string PrefabPath = "Assets/Prefabs/Bot.prefab";
        private const string LegacyPrefabPath = "Assets/Resources/BotVisual.prefab";
        private const string ArenaScenePath = "Assets/Scenes/Arena.unity";
        private const string AutoSetupKey = "Breakpoint.MixamoRifleSetup.AutoSetup.v3";

        static MixamoRifleSetup()
        {
            if (Application.isBatchMode || SessionState.GetBool(AutoSetupKey, false))
                return;

            EditorApplication.delayCall += () =>
            {
                if (!File.Exists(ModelPath) || !NeedsSetup())
                    return;

                SessionState.SetBool(AutoSetupKey, true);
                SetupAll();
            };
        }

        private static bool NeedsSetup()
        {
            if (!File.Exists(ControllerPath) || !File.Exists(PrefabPath))
                return true;

            if (!(AssetImporter.GetAtPath(ModelFolder + "/run forward.fbx") is ModelImporter importer))
                return false;

            var clips = importer.clipAnimations;
            if (clips.Length == 0)
                clips = importer.defaultClipAnimations;

            return clips.Length > 0 && (clips[0].lockRootPositionXZ || !clips[0].loopPose);
        }

        [MenuItem("Breakpoint/Setup Bot Rifle Animations")]
        public static void SetupAll()
        {
            var avatar = ConfigureModel();
            ConfigureAnimations(avatar);
            var controller = CreateController();
            var material = GetRifleMaterial();
            var botPrefab = SaveBotPrefab(avatar, controller, material);
            AssetDatabase.SaveAssets();

            if (File.Exists(LegacyPrefabPath))
                AssetDatabase.DeleteAsset(LegacyPrefabPath);

            AssignToArenaScene(botPrefab);
        }

        private static Avatar ConfigureModel()
        {
            if (!(AssetImporter.GetAtPath(ModelPath) is ModelImporter importer))
                throw new InvalidOperationException($"Could not find the model importer for {ModelPath}.");

            if (importer.animationType != ModelImporterAnimationType.Human ||
                importer.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<Avatar>()
                .FirstOrDefault(avatar => avatar.isValid && avatar.isHuman)
                ?? throw new InvalidOperationException($"Could not find a valid Humanoid avatar in {ModelPath}.");
        }

        private static void ConfigureAnimations(Avatar avatar)
        {
            foreach (var file in Directory.EnumerateFiles(ModelFolder, "*.fbx"))
            {
                var path = file.Replace('\\', '/');
                if (string.Equals(path, ModelPath, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!(AssetImporter.GetAtPath(path) is ModelImporter importer))
                    throw new InvalidOperationException($"Could not find the model importer for {path}.");

                bool rigChanged = importer.animationType != ModelImporterAnimationType.Human ||
                    importer.avatarSetup != ModelImporterAvatarSetup.CopyFromOther ||
                    importer.sourceAvatar != avatar;
                if (rigChanged)
                {
                    importer.animationType = ModelImporterAnimationType.Human;
                    importer.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                    importer.sourceAvatar = avatar;
                }

                bool clipsChanged = ConfigureClips(importer, Path.GetFileNameWithoutExtension(path).ToLowerInvariant());
                if (rigChanged || clipsChanged)
                    importer.SaveAndReimport();
            }
        }

        private static bool ConfigureClips(ModelImporter importer, string fileName)
        {
            bool loop = fileName.StartsWith("idle", StringComparison.Ordinal) ||
                fileName.StartsWith("walk", StringComparison.Ordinal) ||
                fileName.StartsWith("run", StringComparison.Ordinal) ||
                fileName.StartsWith("sprint", StringComparison.Ordinal) ||
                fileName.StartsWith("jump loop", StringComparison.Ordinal);
            if (!loop &&
                !fileName.StartsWith("death", StringComparison.Ordinal) &&
                !fileName.StartsWith("turn", StringComparison.Ordinal) &&
                !fileName.StartsWith("crouching turn", StringComparison.Ordinal) &&
                !fileName.StartsWith("jump up", StringComparison.Ordinal) &&
                !fileName.StartsWith("jump down", StringComparison.Ordinal))
            {
                return false;
            }

            var clips = importer.clipAnimations;
            if (clips.Length == 0)
                clips = importer.defaultClipAnimations;

            bool changed = false;
            foreach (var clip in clips)
            {
                if (clip.loopTime == loop && clip.loopPose == loop &&
                    clip.lockRootPositionXZ == !loop && clip.keepOriginalPositionXZ == !loop &&
                    clip.lockRootHeightY && !clip.keepOriginalPositionY && clip.heightFromFeet &&
                    clip.lockRootRotation && clip.keepOriginalOrientation)
                {
                    continue;
                }

                clip.loopTime = loop;
                clip.loopPose = loop;
                clip.lockRootPositionXZ = !loop;
                clip.keepOriginalPositionXZ = !loop;
                clip.lockRootHeightY = true;
                clip.keepOriginalPositionY = false;
                clip.heightFromFeet = true;
                clip.lockRootRotation = true;
                clip.keepOriginalOrientation = true;
                changed = true;
            }

            if (changed)
                importer.clipAnimations = clips;

            return changed;
        }

        private static AnimatorController CreateController()
        {
            var locomotionClips = new[]
            {
                (FindClip("idle aiming") ?? RequireClip("idle"), Vector2.zero),
                (RequireClip("run forward"), new Vector2(0f, 1f)),
                (RequireClip("run forward right"), new Vector2(0.707f, 0.707f)),
                (RequireClip("run right"), new Vector2(1f, 0f)),
                (RequireClip("run backward right"), new Vector2(0.707f, -0.707f)),
                (RequireClip("run backward"), new Vector2(0f, -1f)),
                (RequireClip("run backward left"), new Vector2(-0.707f, -0.707f)),
                (RequireClip("run left"), new Vector2(-1f, 0f)),
                (RequireClip("run forward left"), new Vector2(-0.707f, 0.707f))
            };

            var deaths = new[]
            {
                ("DeathFront", RequireClip("death from the front")),
                ("DeathBack", RequireClip("death from the back")),
                ("DeathRight", RequireClip("death from right"))
            };

            var controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            controller.AddParameter("MoveX", AnimatorControllerParameterType.Float);
            controller.AddParameter("MoveZ", AnimatorControllerParameterType.Float);
            controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
            controller.AddParameter("Dead", AnimatorControllerParameterType.Bool);
            controller.AddParameter("DeathIndex", AnimatorControllerParameterType.Int);

            var stateMachine = controller.layers[0].stateMachine;
            var locomotion = controller.CreateBlendTreeInController("Locomotion", out var tree);
            locomotion.iKOnFeet = true;
            stateMachine.defaultState = locomotion;
            tree.blendType = BlendTreeType.FreeformDirectional2D;
            tree.blendParameter = "MoveX";
            tree.blendParameterY = "MoveZ";
            foreach (var (clip, position) in locomotionClips)
                tree.AddChild(clip, position);

            for (int index = 0; index < deaths.Length; index++)
            {
                var (stateName, clip) = deaths[index];
                var death = stateMachine.AddState(stateName);
                death.motion = clip;

                var enterDeath = stateMachine.AddAnyStateTransition(death);
                enterDeath.canTransitionToSelf = false;
                enterDeath.hasExitTime = false;
                enterDeath.hasFixedDuration = true;
                enterDeath.duration = 0.08f;
                enterDeath.AddCondition(AnimatorConditionMode.If, 0f, "Dead");
                enterDeath.AddCondition(AnimatorConditionMode.Equals, index, "DeathIndex");

                var returnToLocomotion = death.AddTransition(locomotion);
                returnToLocomotion.hasExitTime = false;
                returnToLocomotion.hasFixedDuration = true;
                returnToLocomotion.duration = 0.05f;
                returnToLocomotion.AddCondition(AnimatorConditionMode.IfNot, 0f, "Dead");
            }

            return controller;
        }

        private static AnimationClip FindClip(string fileName)
        {
            return AssetDatabase.LoadAllAssetsAtPath($"{ModelFolder}/{fileName}.fbx").OfType<AnimationClip>()
                .FirstOrDefault(clip => !clip.name.StartsWith("__preview__", StringComparison.Ordinal));
        }

        private static AnimationClip RequireClip(string fileName)
        {
            return FindClip(fileName)
                ?? throw new InvalidOperationException($"Could not find an animation clip in {ModelFolder}/{fileName}.fbx.");
        }

        private static Material GetRifleMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material != null)
                return material;

            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                shader = Shader.Find("Standard");
            if (shader == null)
                throw new InvalidOperationException("Could not find a shader for RifleStick.mat.");

            var color = new Color(0.16f, 0.17f, 0.19f, 1f);
            material = new Material(shader) { color = color };
            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", color);

            if (!AssetDatabase.IsValidFolder(MaterialFolder))
                AssetDatabase.CreateFolder("Assets/Art", "Materials");

            AssetDatabase.CreateAsset(material, MaterialPath);
            return material;
        }

        private static GameObject SaveBotPrefab(Avatar avatar, AnimatorController controller, Material material)
        {
            if (!AssetDatabase.IsValidFolder(PrefabFolder))
                AssetDatabase.CreateFolder("Assets", "Prefabs");

            var scene = EditorSceneManager.NewPreviewScene();
            GameObject root = null;
            try
            {
                root = new GameObject("Bot");
                SceneManager.MoveGameObjectToScene(root, scene);

                var capsule = root.AddComponent<CapsuleCollider>();
                capsule.center = new Vector3(0f, 0.8f, 0f);
                capsule.height = 1.6f;
                capsule.radius = 0.35f;
                root.AddComponent<Character>();
                root.AddComponent<UtilityBrain>();
                root.AddComponent<BotAnimator>();

                var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
                var model = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset, scene);
                model.transform.SetParent(root.transform, false);
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;
                model.transform.localScale = Vector3.one * 0.9f;

                var animator = model.GetComponent<Animator>();
                if (animator == null)
                    animator = model.AddComponent<Animator>();
                animator.runtimeAnimatorController = controller;
                animator.avatar = avatar;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                var rifle = new GameObject("RifleStick");
                rifle.transform.SetParent(root.transform, false);

                var rod = GameObject.CreatePrimitive(PrimitiveType.Cube);
                rod.name = "Rod";
                rod.transform.SetParent(rifle.transform, false);
                rod.transform.localPosition = Vector3.zero;
                rod.transform.localRotation = Quaternion.identity;
                rod.transform.localScale = new Vector3(0.035f, 0.045f, 0.85f);
                Object.DestroyImmediate(rod.GetComponent<Collider>());
                rod.GetComponent<Renderer>().sharedMaterial = material;

                var muzzle = new GameObject("Muzzle");
                muzzle.transform.SetParent(rifle.transform, false);
                muzzle.transform.localPosition = new Vector3(0f, 0f, 0.425f);

                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool saved);
                if (!saved)
                    throw new InvalidOperationException($"Could not save {PrefabPath}.");

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
                if (prefab == null)
                    throw new InvalidOperationException($"Could not load the saved prefab at {PrefabPath}.");

                return prefab;
            }
            finally
            {
                if (root != null)
                    Object.DestroyImmediate(root);

                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static void AssignToArenaScene(GameObject botPrefab)
        {
            var scene = SceneManager.GetSceneByPath(ArenaScenePath);
            bool openedForSetup = !scene.isLoaded;
            if (openedForSetup)
                scene = EditorSceneManager.OpenScene(ArenaScenePath, OpenSceneMode.Additive);

            try
            {
                bool changed = false;
                foreach (var root in scene.GetRootGameObjects())
                {
                    foreach (var matchManager in root.GetComponentsInChildren<MatchManager>(true))
                    {
                        using var serializedManager = new SerializedObject(matchManager);
                        var property = serializedManager.FindProperty("botPrefab");
                        if (property == null || property.objectReferenceValue == botPrefab)
                            continue;

                        property.objectReferenceValue = botPrefab;
                        serializedManager.ApplyModifiedProperties();
                        changed = true;
                    }
                }

                if (changed)
                {
                    EditorSceneManager.MarkSceneDirty(scene);
                    if (!EditorSceneManager.SaveScene(scene))
                        throw new InvalidOperationException($"Could not save {ArenaScenePath}.");
                }
            }
            finally
            {
                if (openedForSetup)
                    EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}
