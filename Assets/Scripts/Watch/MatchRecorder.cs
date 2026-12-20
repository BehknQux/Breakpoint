using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Breakpoint.Game;
using UnityEngine;

namespace Breakpoint.Watch
{
    /// <summary>
    /// Maçı Kafka'dan bağımsız kaydeder: son 30 saniyenin botlarını 0,1 sn aralıkla bellekte tutar (geri sarma ve anı notu için),
    /// her maçı Logs/matches altına anlık JSONL olarak yazar ve istenince 5 saniyeyi Logs/bookmarks altına markdown + ekran görüntüsü olarak kaydeder.
    /// </summary>
    // Geri sarma bot konumlarını yalnızca LateUpdate ile sonraki Update arasında (çizim sırasında) değiştirir; bu yüzden en önce çalışır.
    [DefaultExecutionOrder(-1000)]
    public sealed class MatchRecorder : MonoBehaviour
    {
        const float SampleStep = 0.1f, FileStep = 0.2f;
        const int BufferFrames = 300, BookmarkFrames = 50;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        internal sealed class Row
        {
            public Character Bot;
            public float Time, Health, X, Y, Z, Yaw, Pitch, ViewYaw, ViewPitch;
            public int Team;
            public string Id, Priority, Package, Approach, Goal, Visible, Memory, Reason, Target, Fire;
            public bool Alive, HasPath, Failed;
        }

        sealed class Frame
        {
            public float Time;
            public List<Row> Rows = new List<Row>();
        }

        readonly List<Frame> buffer = new List<Frame>();
        readonly Dictionary<Character, string> lastKey = new Dictionary<Character, string>();
        readonly Dictionary<Character, float> lastWrite = new Dictionary<Character, float>();
        MatchManager match;
        string recordedMatchId;
        StreamWriter writer;
        float nextSample;

        // ---- Geri sarma ----

        int scrub = -1;
        readonly List<(Transform bot, Vector3 position, Quaternion rotation)> live = new List<(Transform, Vector3, Quaternion)>();

        /// <summary>Süren maçın bellekteki kare sayısı.</summary>
        public int FrameCount => match != null && match.MatchId == recordedMatchId ? buffer.Count : 0;
        /// <summary>Gösterilen geçmiş kare; -1 ise canlı.</summary>
        public int ScrubIndex => scrub;
        /// <summary>Gösterilen karenin canlı andan kaç saniye geride olduğu (0 veya negatif).</summary>
        public float ScrubOffset => scrub < 0 ? 0f : buffer[scrub].Time - buffer[buffer.Count - 1].Time;

        /// <summary>Verilen kareyi sahnede gösterir; son kare ve ötesi canlıya döner.</summary>
        public void ScrubTo(int frameIndex)
        {
            if (Time.timeScale > 0f || frameIndex >= FrameCount - 1) ExitScrub();
            else scrub = Mathf.Max(0, frameIndex);
        }

        public void ExitScrub()
        {
            scrub = -1;
            RestoreLive();
        }

        /// <summary>Botun gösterilen karedeki kaydı; canlıdayken null.</summary>
        internal Row PastRow(Character c) => scrub < 0 ? null : buffer[scrub].Rows.FirstOrDefault(r => r.Bot == c);

        void RestoreLive()
        {
            foreach (var (bot, position, rotation) in live)
                if (bot != null) bot.SetPositionAndRotation(position, rotation);
            live.Clear();
        }

        /// <summary>Geçmiş kareyi yalnızca görsel olarak uygular; kameralar (LateUpdate) bundan sonra konumlanır.</summary>
        void LateUpdate()
        {
            if (scrub < 0) return;
            if (Time.timeScale > 0f || scrub >= FrameCount) { ExitScrub(); return; }
            RestoreLive();
            foreach (var r in buffer[scrub].Rows)
            {
                if (r.Bot == null) continue;
                var t = r.Bot.transform;
                live.Add((t, t.position, t.rotation));
                t.SetPositionAndRotation(new Vector3(r.X, r.Y, r.Z), Quaternion.Euler(0f, r.Yaw, 0f));
            }
        }

        void OnDisable() => ExitScrub();

        void Update()
        {
            RestoreLive(); // botlar düşünmeden önce canlı konumlar geri gelir
            if (match == null) match = FindAnyObjectByType<MatchManager>();
            if (match == null || Time.timeScale <= 0f || Time.time < nextSample) return;
            nextSample = Time.time + SampleStep;

            if (match.MatchId != recordedMatchId) OpenMatchFile();
            var frame = new Frame { Time = Time.time };
            foreach (var c in match.Characters)
            {
                var brain = c != null ? c.GetComponent<UtilityBrain>() : null;
                if (brain?.Context != null) frame.Rows.Add(Capture(brain, c));
            }
            buffer.Add(frame);
            if (buffer.Count > BufferFrames) buffer.RemoveAt(0);
            WriteRows(frame);
        }

        Row Capture(UtilityBrain brain, Character c)
        {
            var ctx = brain.Context;
            var pos = c.transform.position;
            var hands = BotHands.For(ctx);
            float now = Time.time;
            return new Row
            {
                Bot = c, Time = now, Id = c.PlayerId, Team = c.Team, Alive = c.Alive, Health = c.Health,
                X = pos.x, Y = pos.y, Z = pos.z, Yaw = c.Yaw, Pitch = ctx.Aim.Pitch, ViewYaw = ctx.Aim.ViewYaw, ViewPitch = ctx.Aim.ViewPitch,
                Priority = brain.CurrentPriority.ToString(), Package = brain.CurrentPackage?.Label ?? "-",
                Approach = ctx.Intent.HasIntent ? ctx.Intent.Approach.ToString() : "-",
                Goal = ctx.Intent.MoveGoal.HasValue ? $"{ctx.Intent.MoveGoal.Value.x:0.0},{ctx.Intent.MoveGoal.Value.z:0.0}" : "-",
                HasPath = ctx.Mover.HasPath, Failed = ctx.Mover.Failed,
                Target = ctx.HasTarget ? ctx.Target.PlayerId : "-",
                Fire = hands?.FireTarget != null ? hands.FireTarget.PlayerId : "-",
                Reason = brain.LastDecision.Reason ?? "-",
                Visible = ctx.VisibleEnemies.Count == 0 ? "-" : string.Join(",", ctx.VisibleEnemies.Where(e => e != null).Select(e => e.PlayerId)),
                Memory = MemoryText(ctx, now),
            };
        }

        static string MemoryText(BotContext ctx, float now)
        {
            if (ctx.Memory.Cards.Count == 0) return "-";
            return string.Join("; ", ctx.Memory.Cards.Select(k =>
                $"{k.Enemy?.PlayerId} {k.Source} ({k.Position.x:0.0},{k.Position.z:0.0}) %{Mathf.RoundToInt(100f * k.Confidence(now, ctx.Settings.memoryFadeTime))}"));
        }

        // ---- Otomatik maç kaydı ----

        void OpenMatchFile()
        {
            CloseMatchFile();
            recordedMatchId = match.MatchId;
            lastKey.Clear();
            lastWrite.Clear();
            try
            {
                string dir = Path.Combine(ProjectRoot(), "Logs", "matches");
                Directory.CreateDirectory(dir);
                writer = new StreamWriter(Path.Combine(dir, $"match_{DateTime.Now:yyyyMMdd_HHmmss}.jsonl"), false, new UTF8Encoding(false)) { AutoFlush = true };
                writer.WriteLine($"{{\"matchId\":\"{recordedMatchId}\"}}");
            }
            catch (Exception e)
            {
                Debug.LogWarning("MatchRecorder: maç dosyası açılamadı: " + e.Message);
                writer = null;
            }
        }

        void CloseMatchFile()
        {
            writer?.Dispose();
            writer = null;
        }

        void WriteRows(Frame frame)
        {
            if (writer == null) return;
            try
            {
                foreach (var r in frame.Rows)
                {
                    string key = r.Priority + "|" + r.Package + "|" + r.Target + "|" + r.Alive;
                    bool changed = !lastKey.TryGetValue(r.Bot, out var old) || old != key;
                    if (!changed && lastWrite.TryGetValue(r.Bot, out float at) && r.Time - at < FileStep) continue;
                    lastKey[r.Bot] = key;
                    lastWrite[r.Bot] = r.Time;
                    writer.WriteLine(ToJson(r, changed));
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("MatchRecorder: yazılamadı: " + e.Message);
                CloseMatchFile();
            }
        }

        static string ToJson(Row r, bool changed)
        {
            string F(float v) => v.ToString("0.##", Inv);
            string S(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
            return $"{{\"t\":{F(r.Time)},\"id\":{S(r.Id)},\"team\":{r.Team},\"alive\":{(r.Alive ? "true" : "false")},\"hp\":{F(r.Health)}," +
                   $"\"x\":{F(r.X)},\"z\":{F(r.Z)},\"yaw\":{F(r.Yaw)},\"pitch\":{F(r.Pitch)},\"viewYaw\":{F(r.ViewYaw)},\"viewPitch\":{F(r.ViewPitch)}," +
                   $"\"priority\":{S(r.Priority)},\"package\":{S(r.Package)},\"approach\":{S(r.Approach)},\"goal\":{S(r.Goal)}," +
                   $"\"hasPath\":{(r.HasPath ? "true" : "false")},\"failed\":{(r.Failed ? "true" : "false")},\"target\":{S(r.Target)},\"fire\":{S(r.Fire)}," +
                   $"\"reason\":{S(r.Reason)},\"visible\":{S(r.Visible)},\"memory\":{S(r.Memory)},\"changed\":{(changed ? "true" : "false")}}}";
        }

        static string ProjectRoot() => Directory.GetParent(Application.dataPath).FullName;

        // ---- Anı kaydı ----

        /// <summary>Son 5 saniyeyi markdown ve ekran görüntüsü olarak Logs/bookmarks altına yazar, .md yolunu panoya koyar ve döndürür.</summary>
        public string SaveBookmark(string userNote, IEnumerable<Character> focusBots, Character watched)
        {
            var focus = new List<Character>();
            if (focusBots != null) focus.AddRange(focusBots.Where(c => c != null));
            if (watched != null && !focus.Contains(watched)) focus.Add(watched);
            bool past = scrub >= 0;
            int last = past ? scrub + 1 : buffer.Count;
            var frames = buffer.Take(last).Skip(Math.Max(0, last - BookmarkFrames)).ToList();
            float moment = past ? buffer[scrub].Time : Time.time;
            if (focus.Count == 0 && frames.Count > 0) focus.AddRange(frames[frames.Count - 1].Rows.Select(r => r.Bot));

            string dir = Path.Combine(ProjectRoot(), "Logs", "bookmarks");
            Directory.CreateDirectory(dir);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string mdPath = Path.GetFullPath(Path.Combine(dir, $"note_{stamp}.md"));
            string pngPath = Path.GetFullPath(Path.Combine(dir, $"note_{stamp}.png"));

            var sb = new StringBuilder();
            sb.AppendLine("# Anı notu").AppendLine();
            sb.AppendLine("## 1. Kullanıcı notu").AppendLine();
            sb.AppendLine(string.IsNullOrWhiteSpace(userNote) ? "_(not yazılmadı)_" : userNote.Trim()).AppendLine();
            sb.AppendLine($"- Maç kimliği: `{match?.MatchId}`");
            sb.AppendLine($"- Maç zamanı (SimTime): {moment.ToString("0.0", Inv)} sn{(past ? " (geri sarılmış kare)" : "")}");
            sb.AppendLine($"- Ekran görüntüsü: `{Path.GetFileName(pngPath)}`");
            sb.AppendLine("- Odak botlar: " + (focus.Count == 0 ? "-" : string.Join(", ", focus.Select(c => c.PlayerId)))).AppendLine();

            sb.AppendLine("## 2. O anki durum özeti").AppendLine();
            foreach (var c in focus)
            {
                var brain = c.GetComponent<UtilityBrain>();
                if (brain?.Context == null) continue;
                var ctx = brain.Context;
                if (past)
                {
                    // Geçmiş karede canlı beyin verisi yanıltır; o karenin kaydı yazılır.
                    var r = PastRow(c);
                    if (r == null) continue;
                    sb.AppendLine($"### {c.PlayerId} (takım {r.Team + 1}, can {r.Health:0})").AppendLine();
                    sb.AppendLine($"- Karar: {r.Priority} → {r.Package} ({r.Reason})");
                    sb.AppendLine($"- Hedef: {r.Target} · Görünenler: {r.Visible}");
                    sb.AppendLine($"- Hafıza: {r.Memory}").AppendLine();
                    continue;
                }
                sb.AppendLine($"### {c.PlayerId} (takım {c.Team + 1}, can {c.Health:0})").AppendLine();
                sb.AppendLine("Son kararlar:");
                foreach (var d in brain.DecisionHistory.Reverse())
                    sb.AppendLine($"- {d.Time.ToString("0.0", Inv)}s · {d.Priority} → {d.PackageLabel} ({d.Reason})");
                sb.AppendLine().AppendLine("Hafıza kartları:").AppendLine();
                if (ctx.Memory.Cards.Count == 0) sb.AppendLine("_yok_");
                else
                {
                    sb.AppendLine("| Düşman | Kaynak | Konum | Eminlik |").AppendLine("|---|---|---|---|");
                    foreach (var k in ctx.Memory.Cards)
                        sb.AppendLine($"| {k.Enemy?.PlayerId} | {k.Source} | {k.Position.x:0.0}, {k.Position.z:0.0} | %{Mathf.RoundToInt(100f * k.Confidence(Time.time, ctx.Settings.memoryFadeTime))} |");
                }
                sb.AppendLine().AppendLine("Aktif tehditler:");
                if (ctx.Threats.Count == 0) sb.AppendLine("- yok");
                foreach (var t in ctx.Threats)
                    sb.AppendLine($"- {t.Enemy?.PlayerId} ({t.Position.x:0.0}, {t.Position.z:0.0}) · {(Time.time - t.At).ToString("0.0", Inv)} sn önce");
                sb.AppendLine();
            }

            sb.AppendLine("## 3. Son 5 saniye (0,1 sn adım)").AppendLine();
            foreach (var c in focus)
            {
                sb.AppendLine($"### {c.PlayerId}").AppendLine();
                sb.AppendLine("| t | Konum | Yaw/Pitch | Öncelik → Paket (Yaklaşım) | Hedef nokta | Görünenler | Hafıza | Sebep |").AppendLine("|---|---|---|---|---|---|---|---|");
                foreach (var f in frames)
                {
                    var r = f.Rows.FirstOrDefault(x => x.Bot == c);
                    if (r == null) continue;
                    sb.AppendLine($"| {r.Time.ToString("0.0", Inv)} | {r.X:0.0}, {r.Z:0.0} | {r.ViewYaw:0}/{r.ViewPitch:0} | {r.Priority} → {r.Package} ({r.Approach}) | {r.Goal} | {Cell(r.Visible)} | {Cell(r.Memory)} | {Cell(r.Reason)} |");
                }
                sb.AppendLine();
            }

            var others = frames.Count == 0 ? new List<Row>() : frames[frames.Count - 1].Rows.Where(r => !focus.Contains(r.Bot)).ToList();
            if (others.Count > 0)
            {
                sb.AppendLine("### Diğer botlar (başlangıç → bitiş konumu)").AppendLine();
                foreach (var end in others)
                {
                    var start = frames.Select(f => f.Rows.FirstOrDefault(x => x.Bot == end.Bot)).FirstOrDefault(x => x != null) ?? end;
                    sb.AppendLine($"- {end.Id}: ({start.X:0.0}, {start.Z:0.0}) → ({end.X:0.0}, {end.Z:0.0}) · {end.Priority} → {end.Package}");
                }
            }

            File.WriteAllText(mdPath, sb.ToString(), new UTF8Encoding(false));
            ScreenCapture.CaptureScreenshot(pngPath);
            GUIUtility.systemCopyBuffer = mdPath;
            return mdPath;
        }

        static string Cell(string s) => s.Replace("|", "/");

        void OnDestroy() => CloseMatchFile();
    }
}
