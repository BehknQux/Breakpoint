using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Breakpoint.Game
{
    public sealed class ScenarioTestSuite : MonoBehaviour
    {
        const string ReportName = "ai_test_report.md";
        const string RelativeReportPath = "Logs/" + ReportName;
        const float MinimumPackageSeconds = 0.2f;
        const float MovementEpsilon = 0.001f;

        public bool IsRunning { get; private set; }
        public string StatusText { get; private set; } = "";
        public string LastReportPath { get; private set; } = "";
        public string LastSummary { get; private set; } = "";

        Coroutine routine;
        ScenarioResult activeResult;
        TestScenario seededScenario;
        int originalSeed;
        float previousTimeScale, previousCaptureDeltaTime;
        int previousVSyncCount, previousTargetFrameRate;

        // shortcut: timeScale is ignored (fixed capture step sets the speed), drop it when the callers are next edited
        public void RunAll(TestScenarioRunner runner, float timeScale = 8f, int runsPerScenario = 1)
        {
            if (IsRunning || !isActiveAndEnabled || runner == null) return;

            previousVSyncCount = QualitySettings.vSyncCount;
            previousTargetFrameRate = Application.targetFrameRate;
            previousCaptureDeltaTime = Time.captureDeltaTime;
            previousTimeScale = Time.timeScale;
            IsRunning = true;
            StatusText = "Testler hazırlanıyor…";
            ApplyTestTiming();
            routine = StartCoroutine(RunScenarios(runner, Mathf.Max(1, runsPerScenario)));
        }

        // every rendered frame advances exactly 1/30 game second, so uncapped frames speed the run up
        static void ApplyTestTiming()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Time.captureDeltaTime = 1f / 30f;
            Time.timeScale = 1f;
        }

        void RestoreTiming()
        {
            QualitySettings.vSyncCount = previousVSyncCount;
            Application.targetFrameRate = previousTargetFrameRate;
            Time.captureDeltaTime = previousCaptureDeltaTime;
            Time.timeScale = previousTimeScale;
        }

        public void StopSuite()
        {
            if (!IsRunning) return;
            if (routine != null) StopCoroutine(routine);
            Finish();
        }

        void OnDisable() => StopSuite();

        void OnDestroy() => StopSuite();

        IEnumerator RunScenarios(TestScenarioRunner runner, int runsPerScenario)
        {
            try
            {
                yield return null;

                var scenarios = TestScenarios.All;
                var results = new List<ScenarioResult>(scenarios.Length);
                for (int i = 0; i < scenarios.Length; i++)
                {
                    var scenario = scenarios[i];
                    for (int r = 0; r < runsPerScenario; r++)
                    {
                        if (runner == null) yield break;
                        if (runsPerScenario > 1)
                        {
                            originalSeed = scenario.Seed;
                            seededScenario = scenario;
                            scenario.Seed = (originalSeed != 0 ? originalSeed : 42) + r * 1000;
                            StatusText = $"Test {i + 1}/{scenarios.Length} ({r + 1}/{runsPerScenario}): {scenario.Name}";
                        }
                        else StatusText = $"Test {i + 1}/{scenarios.Length}: {scenario.Name}";

                        runner.RunScenario(scenario);
                        Time.timeScale = 1f;

                        var match = runner.Match;
                        var focus = runner.FocusBot;
                        var result = new ScenarioResult(scenario, focus);
                        if (match != null && focus != null)
                        {
                            string matchId = match.MatchId;
                            var initialPoints = ReadPoints(match);
                            activeResult = result;
                            result.Subscribe();

                            while (result.Elapsed < result.Duration)
                            {
                                yield return null;
                                if (runner == null || match == null || match.MatchId != matchId || focus == null)
                                {
                                    result.Failures.Add("Senaryo ölçüm sırasında kesildi");
                                    break;
                                }
                                result.Sample();
                            }

                            if (match != null && match.MatchId == matchId)
                                result.TeamPointChanges = ReadPoints(match).Zip(initialPoints, (after, before) => after - before).ToArray();

                            result.Unsubscribe();
                            activeResult = null;
                        }

                        result.Evaluate();
                        results.Add(result);
                        RestoreSeed();
                    }
                }

                if (runsPerScenario > 1) WriteMultiRunReport(results, runsPerScenario);
                else WriteReport(results);
            }
            finally
            {
                Finish();
            }
        }

        void Finish()
        {
            if (!IsRunning) return;
            RestoreSeed();
            activeResult?.Unsubscribe();
            activeResult = null;
            RestoreTiming();
            routine = null;
            StatusText = "";
            IsRunning = false;
        }

        void RestoreSeed()
        {
            if (seededScenario == null) return;
            seededScenario.Seed = originalSeed;
            seededScenario = null;
        }

        static double[] ReadPoints(MatchManager match) =>
            match.Objective?.TeamPoints.Select(points => (double)points).ToArray() ?? System.Array.Empty<double>();

        void WriteReport(List<ScenarioResult> results)
        {
            int passed = results.Count(result => result.Verdict == "PASS");
            int failed = results.Count(result => result.Verdict == "FAIL");
            int warned = results.Count - passed - failed;
            string counts = $"{passed} PASS / {failed} FAIL";
            if (warned > 0) counts += $" / {warned} WARN";

            var report = new StringBuilder("# AI senaryo test raporu\n\n");
            report.AppendLine(counts).AppendLine();
            report.AppendLine("| Senaryo | Sonuç | Beklenen paket (≥ 0,2 sn) | Paket değişimi | İlk görüş (sn) | Atış | İlk atış (sn) "
                + "| Dost isabeti | Mesafe (m) | Yol hatası (kare) | En uzun hareketsizlik (sn) | Ölüm | Bitişte canlı | Takım puanı farkı | Notlar |");
            report.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |");
            foreach (var result in results)
            {
                report.AppendLine($"| {Cell(result.Scenario.Name)} | {result.Verdict} | {result.ExpectedCoverage} | {result.PackageSwitches} "
                    + $"| {Number(result.FirstSight)} | {result.ShotsFired} | {Number(result.FirstShot)} | {result.FriendlyHits} "
                    + $"| {Number(result.DistanceMoved)} | {result.MoveFailFrames} | {Number(result.LongestIdle)} | {result.Deaths} "
                    + $"| {result.AliveAtEnd} | {Cell(result.PointChanges)} | {Cell(string.Join(", ", result.Notes))} |");
            }

            foreach (var result in results.Where(result => result.Verdict != "PASS"))
            {
                report.AppendLine().AppendLine($"### {Cell(result.Scenario.Name)} ({Cell(result.Scenario.Id)}) · {result.Verdict}");
                report.AppendLine().AppendLine(string.Join(", ", result.Notes)).AppendLine();
                if (result.PackageTimes.Count == 0) report.AppendLine("- Ölçülen paket yok.");
                foreach (var package in result.PackageTimes.OrderByDescending(entry => entry.Value))
                    report.AppendLine($"- {Cell(package.Key)} · {Number(package.Value)} sn");
            }

            SaveReport(report, counts);
        }

        void WriteMultiRunReport(List<ScenarioResult> results, int runsPerScenario)
        {
            const string Stable = "STABİL PASS";
            const string Warning = "UYARI";
            const string Flaky = "KARARSIZ";
            const string Chronic = "KRONİK FAIL";
            int stable = 0, warnings = 0, flaky = 0, chronic = 0;
            var table = new StringBuilder();
            var details = new StringBuilder();

            foreach (var group in results.GroupBy(result => result.Scenario))
            {
                var runs = group.ToArray();
                int passed = runs.Count(run => run.Verdict == "PASS");
                int failed = runs.Count(run => run.Verdict == "FAIL");
                int warned = runs.Length - passed - failed;
                int majority = runs.Length - runs.Length / 2;
                string status;
                if (failed >= majority) { status = Chronic; chronic++; }
                else if (failed > 0 || warned >= majority) { status = Flaky; flaky++; }
                else if (warned > 0) { status = Warning; warnings++; }
                else { status = Stable; stable++; }

                int friendlyHits = runs.Sum(run => run.FriendlyHits);
                var problems = runs.SelectMany(run => run.Notes)
                    .GroupBy(note => note)
                    .OrderByDescending(problem => problem.Count())
                    .ThenBy(problem => problem.Key, System.StringComparer.Ordinal)
                    .Take(3)
                    .Select(problem => $"{problem.Key} (×{problem.Count()})");
                double? firstSight = runs.Average(run => (double?)run.FirstSight);
                double? teamOne = runs.Average(run => run.TeamPointChange(0));
                double? teamTwo = runs.Average(run => run.TeamPointChange(1));
                table.AppendLine($"| {Cell(group.Key.Name)} | **{status}** | {Rate(passed, runs.Length)} / {Rate(warned, runs.Length)} / {Rate(failed, runs.Length)} "
                    + $"| {Number(runs.Average(run => run.PackageSwitches))} | {Number(firstSight)} | {Number(runs.Average(run => run.ShotsFired))} "
                    + $"| {friendlyHits} | {Number(runs.Average(run => run.DistanceMoved))} | {runs.Sum(run => run.MoveFailFrames)} "
                    + $"| {runs.Sum(run => run.Deaths)} | {Number(teamOne)} | {Number(teamTwo)} | {Cell(string.Join(", ", problems))} |");

                if (status != Chronic && status != Flaky && friendlyHits == 0) continue;
                details.AppendLine().AppendLine($"### {Cell(group.Key.Name)} ({Cell(group.Key.Id)}) · {status}");
                details.AppendLine().AppendLine("Ortalama paket süreleri").AppendLine();
                var packageTimes = runs.SelectMany(run => run.PackageTimes)
                    .GroupBy(package => package.Key)
                    .Select(package => (Id: package.Key, Seconds: package.Sum(entry => entry.Value) / runs.Length))
                    .OrderByDescending(package => package.Seconds)
                    .ThenBy(package => package.Id, System.StringComparer.Ordinal)
                    .ToArray();
                if (packageTimes.Length == 0) details.AppendLine("- Ölçülen paket yok.");
                foreach (var package in packageTimes)
                    details.AppendLine($"- {Cell(package.Id)} · {Number(package.Seconds)} sn");

                details.AppendLine().AppendLine("Koşu sonuçları").AppendLine();
                for (int r = 0; r < runs.Length; r++)
                {
                    var run = runs[r];
                    string notes = string.Join(", ", run.Notes);
                    details.AppendLine($"- Koşu {r + 1} (tohum {run.Seed}) · {run.Verdict} · {Cell(notes)}");
                }
            }

            string counts = $"{stable + warnings + flaky + chronic}x{runsPerScenario}: "
                + $"{stable} STABİL / {warnings} UYARI / {flaky} KARARSIZ / {chronic} KRONİK FAIL";
            var report = new StringBuilder("# AI senaryo test raporu\n\n");
            report.AppendLine(counts).AppendLine();
            report.AppendLine("İlk görüş ve takım puanı ortalamaları mevcut ölçümlerden hesaplanır. Yol hatası (kare) ve ölüm değerleri koşu toplamıdır.").AppendLine();
            report.AppendLine("| Senaryo | Durum | Geçiş (PASS/WARN/FAIL) | Ort. paket değ. | Ort. ilk görüş (sn) | Ort. atış "
                + "| Toplam dost isabeti | Ort. mesafe (m) | Yol hatası | Ölüm | Ort. T1 puan | Ort. T2 puan | En sık sorunlar |");
            report.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |");
            report.Append(table).Append(details);
            SaveReport(report, counts);
        }

        void SaveReport(StringBuilder report, string counts)
        {
            string path = Path.Combine(Directory.GetCurrentDirectory(), "Logs", ReportName);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, report.ToString(), new UTF8Encoding(false));
                LastReportPath = path;
                LastSummary = $"{counts} · {RelativeReportPath}";
                Debug.Log("[ScenarioTestSuite] " + LastSummary);
            }
            catch (System.Exception error) when (error is IOException || error is System.UnauthorizedAccessException)
            {
                LastSummary = $"{counts} · Rapor yazılamadı";
                Debug.LogError($"[ScenarioTestSuite] {path}\n{error.Message}");
            }
        }

        static string Number(double? value) => value?.ToString("0.00", CultureInfo.InvariantCulture) ?? "—";

        static string Rate(int count, int total) =>
            $"{count}/{total} ({(100d * count / total).ToString("0.#", CultureInfo.InvariantCulture)}%)";

        static string Cell(string value) => string.IsNullOrEmpty(value)
            ? "—"
            : value.Replace("|", "\\|").Replace("\r", "").Replace("\n", " ");

        sealed class ScenarioResult
        {
            public readonly TestScenario Scenario;
            public readonly int Seed;
            public readonly Dictionary<string, float> PackageTimes = new Dictionary<string, float>();
            public readonly List<string> Failures = new List<string>();
            public readonly float Duration;
            public int PackageSwitches, ShotsFired, FriendlyHits, MoveFailFrames, Deaths;
            public float DistanceMoved, LongestIdle;
            public float? FirstSight, FirstShot;
            public double[] TeamPointChanges = System.Array.Empty<double>();
            public string AliveAtEnd = "—", ExpectedCoverage, Verdict;
            public string PointChanges => string.Join(", ", TeamPointChanges.Select(
                (change, team) => $"T{team + 1} {change.ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture)}"));
            public IEnumerable<string> Notes => Failures.Concat(warnings).Concat(observations);
            public double Elapsed => Time.timeAsDouble - startedAt;

            readonly Character focus;
            readonly UtilityBrain brain;
            readonly double startedAt;
            readonly List<string> warnings = new List<string>();
            readonly List<string> observations = new List<string>();
            Vector3 previousPosition;
            string previousPackage;
            float sampledSeconds, idleSeconds;

            public ScenarioResult(TestScenario scenario, Character focus)
            {
                Scenario = scenario;
                Seed = scenario.Seed;
                this.focus = focus;
                Duration = scenario.TestDuration;
                startedAt = Time.timeAsDouble;
                if (focus == null)
                {
                    Failures.Add("İzlenecek bot bulunamadı");
                    return;
                }

                brain = focus.GetComponent<UtilityBrain>();
                if (brain == null) Failures.Add("İzlenen botun UtilityBrain bileşeni yok");
                previousPosition = focus.transform.position;
            }

            public double? TeamPointChange(int team) =>
                team < TeamPointChanges.Length ? TeamPointChanges[team] : (double?)null;

            public void Subscribe()
            {
                PerceptionBus.Sound += OnSound;
                PerceptionBus.Hit += OnHit;
                focus.Died += OnDied;
                focus.Respawned += OnRespawned;
            }

            public void Unsubscribe()
            {
                PerceptionBus.Sound -= OnSound;
                PerceptionBus.Hit -= OnHit;
                focus.Died -= OnDied;
                focus.Respawned -= OnRespawned;
            }

            public void Sample()
            {
                float elapsed = (float)System.Math.Min(Elapsed, Duration);
                float dt = elapsed - sampledSeconds;
                sampledSeconds = elapsed;
                if (dt <= 0f) return;

                var context = brain != null ? brain.Context : null;
                string package = brain != null ? brain.CurrentPackage?.Id : null;
                if (!string.IsNullOrEmpty(package))
                {
                    PackageTimes.TryGetValue(package, out float seconds);
                    PackageTimes[package] = seconds + dt;
                    if (previousPackage != null && previousPackage != package) PackageSwitches++;
                }
                previousPackage = package;

                if (!FirstSight.HasValue && context?.VisibleEnemies.Count > 0) FirstSight = elapsed;
                if (context?.Mover.Failed == true) MoveFailFrames++;

                Vector3 position = focus.transform.position;
                Vector3 displacement = position - previousPosition;
                displacement.y = 0f;
                float distance = displacement.magnitude;
                DistanceMoved += distance;
                previousPosition = position;

                if (focus.Alive && distance <= MovementEpsilon && !IsHoldPackage(package))
                {
                    idleSeconds += dt;
                    LongestIdle = Mathf.Max(LongestIdle, idleSeconds);
                }
                else idleSeconds = 0f;
            }

            public void Evaluate()
            {
                var expected = Scenario.ExpectedPackages ?? System.Array.Empty<string>();
                int selected = expected.Count(PackageQualified);
                ExpectedCoverage = expected.Length > 0 ? $"{selected}/{expected.Length}" : "—";
                if (expected.Length > 0 && selected == 0) Failures.Add("Beklenen paket hiç açılmadı");
                if (Scenario.ExpectShots && ShotsFired == 0) Failures.Add("0 atış");
                if (PackageSwitches >= 15) warnings.Add("Aşırı paket titremesi");

                bool expectedHold = expected.Any(IsHoldPackage);
                if (DistanceMoved < 0.3f && ShotsFired == 0 && !expectedHold)
                    Failures.Add("Bot hiç hareket etmedi ve ateş etmedi");
                if (LongestIdle > 2f) observations.Add("2 saniyeden uzun hareketsizlik");
                if (FriendlyHits > 0) observations.Add("Dost ateşi");

                if (focus != null) AliveAtEnd = focus.Alive ? "Evet" : "Hayır";
                Verdict = Failures.Count > 0 ? "FAIL" : warnings.Count > 0 ? "WARN" : "PASS";
            }

            bool PackageQualified(string package) =>
                !string.IsNullOrEmpty(package) && PackageTimes.TryGetValue(package, out float seconds) && seconds >= MinimumPackageSeconds;

            static bool IsHoldPackage(string package) =>
                string.Equals(package, "Deposit", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(package, "Steal", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(package, "HoldCorner", System.StringComparison.OrdinalIgnoreCase)
                || string.Equals(package, "hold_corner", System.StringComparison.OrdinalIgnoreCase);

            void OnSound(Character source, Vector3 position, SoundKind kind)
            {
                double elapsed = Elapsed;
                if (source != focus || kind != SoundKind.Gunfire || elapsed > Duration) return;
                ShotsFired++;
                FirstShot ??= (float)elapsed;
            }

            void OnHit(Character attacker, Character victim, Vector3 direction)
            {
                if (attacker == focus && victim != null && victim.Team == focus.Team && Elapsed <= Duration)
                    FriendlyHits++;
            }

            void OnDied(Character victim, Character killer)
            {
                if (Elapsed <= Duration) Deaths++;
                previousPackage = null;
                idleSeconds = 0f;
            }

            void OnRespawned(Character character) => previousPosition = character.transform.position;
        }
    }
}
