using System;
using UnityEditor;
using UnityEngine;

namespace Breakpoint.Game.EditorTools
{
    /// <summary>
    /// Unity editörü içinden yapay zekâ puanlama matematiğini ve projedeki BotAction varlıklarını doğrulayan hızlı denetim aracı.
    /// Menüden çalıştırıldığında BotAction, Consideration ve tüm eylem eğrilerinin sağlam olduğunu test eder.
    /// </summary>
    public static class UtilityScoringCheck
    {
        /// <summary>Unity üst menüsünden çağrılarak telafi formülünü, son puan hesabını, Consideration eğri değerlendirmesini ve tüm BotAction varlıklarını test eder.</summary>
        [MenuItem("Breakpoint/Check AI Scoring")]
        public static void Run()
        {
            float[] samples = { 0f, 0.25f, 0.5f, 0.75f, 1f };
            for (int i = 0; i < samples.Length; i++)
                AssertApprox(BotAction.Compensate(samples[i], 1), samples[i], $"Compensate({samples[i]}, 1)");

            AssertApprox(BotAction.Compensate(0.5f, 2), 0.625f, "Compensate(0.5, 2)");
            AssertApprox(BotAction.Compensate(0f, 3), 0f, "Compensate(0, 3)");
            AssertApprox(BotAction.Compensate(1f, 3), 1f, "Compensate(1, 3)");

            AssertApprox(BotAction.FinalScore(0f, 2f, true, 0.1f, 0.25f), 0f, "FinalScore zero product");
            AssertApprox(BotAction.FinalScore(0.5f, 1f, false, 0.1f, 0f), 0.5f, "FinalScore without bonus");
            AssertApprox(BotAction.FinalScore(0.5f, 1f, true, 0.1f, 0f), 0.6f, "FinalScore with bonus");

            CheckConsiderationEvaluation();
            CheckActionAssets();

            Debug.Log("[AI check] OK");
        }

        /// <summary>Geçici bir GameSettings ve BotContext kurarak Consideration.Score metodunun doğrusal eğri hesabını ve 0-1 aralığına sıkıştırmasını doğrular.</summary>
        static void CheckConsiderationEvaluation()
        {
            var settings = ScriptableObject.CreateInstance<GameSettings>();
            try
            {
                settings.memoryDuration = 10f;
                var context = new BotContext(null, null, settings, null, null, null, null);
                context.LastSeenPosition = Vector3.zero;
                context.LastSeenTime = Time.time - 5f; // normalises to 0.5

                var linear = new Consideration(InputType.TimeSinceSeen, AnimationCurve.Linear(0f, 0.2f, 1f, 1f));
                AssertApprox(linear.Score(context), 0.6f, "Consideration linear evaluation");

                var high = new Consideration(InputType.TimeSinceSeen, AnimationCurve.Linear(0f, 2f, 1f, 2f));
                AssertApprox(high.Score(context), 1f, "Consideration upper clamp");

                var low = new Consideration(InputType.TimeSinceSeen, AnimationCurve.Linear(0f, -1f, 1f, -1f));
                AssertApprox(low.Score(context), 0f, "Consideration lower clamp");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        /// <summary>Projedeki tüm BotAction ScriptableObject varlıklarını bulup yükler ve her kriterin en az 2 anahtar noktalı geçerli bir eğrisi olduğunu kontrol eder.</summary>
        static void CheckActionAssets()
        {
            string[] guids = AssetDatabase.FindAssets("t:BotAction");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var action = AssetDatabase.LoadAssetAtPath<BotAction>(path);
                Assert(action != null, $"Failed to load BotAction at {path}");
                var considerations = action.Considerations;
                if (considerations == null) continue;
                for (int j = 0; j < considerations.Length; j++)
                {
                    var c = considerations[j];
                    Assert(c != null && c.Curve != null && c.Curve.length >= 2,
                        $"{path} consideration[{j}] has fewer than 2 keys");
                }
            }
        }

        /// <summary>Verilen koşul yanlışsa açıklayıcı hata mesajıyla istisna fırlatarak testi durdurur.</summary>
        static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception($"[AI check] FAIL: {message}");
        }

        /// <summary>İki ondalıklı sayının 0.00001 hata payı içinde eşit olduğunu doğrular; fark büyükse testi başarısız sayar.</summary>
        static void AssertApprox(float actual, float expected, string label)
        {
            if (Mathf.Abs(actual - expected) > 1e-5f)
                throw new Exception($"[AI check] FAIL: {label} expected {expected}, got {actual}");
        }
    }
}
