using System.IO;
using Breakpoint.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Breakpoint.Editor
{
    [InitializeOnLoad]
    public static class ScenarioAutoTrigger
    {
        const string RunKey = "Breakpoint.AutoRunTests";
        const string RunCountKey = "Breakpoint.AutoRunCount";
        static readonly string TriggerPath = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "run_ai_tests.trigger");
        static readonly string DonePath = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "ai_test_done.flag");

        static double nextCheck;
        static bool started;
        static ScenarioTestSuite suite;

        static ScenarioAutoTrigger()
        {
            EditorApplication.update += OnUpdate;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        static void OnUpdate()
        {
            if (EditorApplication.timeSinceStartup < nextCheck) return;
            nextCheck = EditorApplication.timeSinceStartup + 0.5d;

            if (!EditorApplication.isPlaying && !EditorApplication.isCompiling && File.Exists(TriggerPath))
            {
                if (!SessionState.GetBool("Breakpoint.AutoRunRefreshed", false))
                {
                    SessionState.SetBool("Breakpoint.AutoRunRefreshed", true);
                    AssetDatabase.Refresh();
                    return;
                }
                SessionState.SetBool("Breakpoint.AutoRunRefreshed", false);
                string trigger = File.ReadAllText(TriggerPath).Trim();
                int runs = int.TryParse(trigger, out int parsed) && parsed > 0 ? Mathf.Clamp(parsed, 1, 20) : 1;
                SessionState.SetInt(RunCountKey, runs);
                File.Delete(TriggerPath);
                if (File.Exists(DonePath)) File.Delete(DonePath);
                SessionState.SetBool(RunKey, true);

                if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "Arena")
                    EditorSceneManager.OpenScene("Assets/Scenes/Arena.unity");
                EditorApplication.isPlaying = true;
            }

            if (EditorApplication.isPlaying && SessionState.GetBool(RunKey, false))
            {
                if (!started)
                {
                    var match = Object.FindAnyObjectByType<MatchManager>();
                    if (match != null && match.Running)
                    {
                        var runner = match.GetComponent<TestScenarioRunner>()
                            ?? match.gameObject.AddComponent<TestScenarioRunner>();
                        suite = match.GetComponent<ScenarioTestSuite>()
                            ?? match.gameObject.AddComponent<ScenarioTestSuite>();
                        int runs = SessionState.GetInt(RunCountKey, 1);
                        suite.RunAll(runner, runs > 1 ? 12f : 10f, runs);
                        started = true;
                    }
                }

                if (started && suite != null && !suite.IsRunning)
                {
                    SessionState.SetBool(RunKey, false);
                    started = false;
                    File.WriteAllText(DonePath, suite.LastSummary ?? "done");
                    EditorApplication.isPlaying = false;
                }
            }
        }

        static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredEditMode) return;
            started = false;
            suite = null;
        }
    }
}
