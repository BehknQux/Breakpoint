using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Breakpoint.Editor
{
    /// <summary>Windows ekransız derlemesi: menü, -executeMethod veya Logs/build_headless.trigger ile çalışır.</summary>
    [InitializeOnLoad]
    public static class BuildHeadless
    {
        const string ExePath = "Builds/Headless/Breakpoint.exe";
        const string KafkaPluginPath = "Plugins/Kafka/Windows/x86_64";
        const string RefreshedKey = "Breakpoint.BuildHeadlessRefreshed";
        static readonly string TriggerPath = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "build_headless.trigger");
        static readonly string DonePath = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "build_headless.done");

        static double nextCheck;

        static BuildHeadless()
        {
            EditorApplication.update += OnUpdate;
        }

        static void OnUpdate()
        {
            if (EditorApplication.timeSinceStartup < nextCheck) return;
            nextCheck = EditorApplication.timeSinceStartup + 0.5d;

            if (EditorApplication.isPlaying || EditorApplication.isCompiling || !File.Exists(TriggerPath)) return;
            if (!SessionState.GetBool(RefreshedKey, false))
            {
                SessionState.SetBool(RefreshedKey, true);
                AssetDatabase.Refresh();
                return;
            }
            SessionState.SetBool(RefreshedKey, false);
            File.Delete(TriggerPath);
            if (File.Exists(DonePath)) File.Delete(DonePath);

            string error = Build();
            File.WriteAllText(DonePath, error == null ? "OK|" + Path.GetFullPath(ExePath) : "FAIL|" + error);
        }

        [MenuItem("Breakpoint/Build Windows Headless")]
        public static void BuildWindowsHeadless()
        {
            string error = Build();
            if (error != null && Application.isBatchMode) EditorApplication.Exit(1);
        }

        /// <summary>Derler ve Kafka yerel kütüphanelerini tamamlar; başarılıysa null, değilse hata metni döndürür.</summary>
        static string Build()
        {
            try
            {
                BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { "Assets/Scenes/Arena.unity" },
                    locationPathName = ExePath,
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.None,
                });
                if (report.summary.result != BuildResult.Succeeded)
                {
                    string failure = $"build {report.summary.result}, {report.summary.totalErrors} error(s), see Editor.log";
                    Debug.LogError("[Build] " + failure);
                    return failure;
                }

                CopyKafkaLibraries();
                Debug.Log("[Build] Headless player ready: " + ExePath);
                return null;
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                return ex.Message;
            }
        }

        /// <summary>KafkaNativeLoader'ın baktığı Breakpoint_Data/Plugins/x86_64 altında eksik DLL bırakmaz.</summary>
        static void CopyKafkaLibraries()
        {
            string target = Path.Combine(Path.GetDirectoryName(ExePath), "Breakpoint_Data", "Plugins", "x86_64");
            Directory.CreateDirectory(target);
            foreach (string source in Directory.GetFiles(Path.Combine(Application.dataPath, KafkaPluginPath), "*.dll"))
            {
                string destination = Path.Combine(target, Path.GetFileName(source));
                if (!File.Exists(destination)) File.Copy(source, destination);
            }
        }
    }
}
