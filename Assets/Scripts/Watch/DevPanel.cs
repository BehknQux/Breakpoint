using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Breakpoint.Game;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Breakpoint.Watch
{
    /// <summary>
    /// İzleme modunun ekran araçları: botların üstünde can barı ve etiket, bot gözünden bakarken nişangâh ve sağ üstte geliştirici paneli.
    /// Panel maç durumunu, simülasyon hızını ve süzgeçli "rastgele bot izle" seçimini sunar; bota geçişi BotCamera yapar.
    /// </summary>
    [RequireComponent(typeof(BotCamera))]
    public sealed class DevPanel : MonoBehaviour
    {
        /// <summary>Fare panelin üstünde mi; FreeCamera ve BotCamera bu tıklamaları dünyaya iletmez.</summary>
        public static bool PointerOverPanel { get; private set; }

        static readonly string[] SkillOptions = { "Hepsi", "Acemi (0–0,3)", "Orta (0,3–0,7)", "Pro (0,7–1)" };
        static readonly string[] CheatOptions = { "Hepsi", "Hileli", "Temiz" };
        static readonly string[] TeamOptions = { "Hepsi", "Takım 1", "Takım 2", "Takım 3", "Takım 4" };
        static readonly Goal[] Goals = (Goal[])System.Enum.GetValues(typeof(Goal));
        static readonly Method[] Methods = (Method[])System.Enum.GetValues(typeof(Method));
        static readonly float[] Speeds = { 0f, 1f, 2f, 4f };

        BotCamera botCamera;
        Camera cam;
        MatchManager match;
        TestScenarioRunner runner;
        ScenarioTestSuite suite;
        int scenarioIndex;
        string lastMatchId;
        /// <summary>Maçtaki botların kişiliği, becerisi ve kararları bu beyinlerden okunur.</summary>
        readonly List<UtilityBrain> brains = new List<UtilityBrain>();

        Rect panelRect = new Rect(0f, 10f, 280f, 0f);
        bool collapsed, showBars = true, showLabels;
        int goalIndex, skillIndex, cheatIndex, teamIndex, methodIndex;
        /// <summary>Açık olan açılır listenin kimliği; -1 ise hiçbiri açık değil.</summary>
        int openDropdown = -1;
        string message = "";

        void Awake()
        {
            botCamera = GetComponent<BotCamera>();
            cam = GetComponent<Camera>();
        }

        void Start()
        {
            match = FindAnyObjectByType<MatchManager>();
            EnsureRunner();
        }

        void EnsureRunner()
        {
            if (runner == null) runner = FindAnyObjectByType<TestScenarioRunner>();
            if (runner == null && match != null) runner = match.gameObject.AddComponent<TestScenarioRunner>();
            if (suite == null && match != null)
            {
                suite = match.GetComponent<ScenarioTestSuite>();
                if (suite == null) suite = match.gameObject.AddComponent<ScenarioTestSuite>();
            }
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.f1Key.wasPressedThisFrame) collapsed = !collapsed;
            if (kb != null && kb.rKey.wasPressedThisFrame && runner != null && runner.IsScenarioActive && suite?.IsRunning != true)
            {
                var focus = runner.RestartActive();
                if (focus != null) botCamera.Watch(focus);
            }

            var mouse = Mouse.current;
            if (mouse == null || Cursor.lockState == CursorLockMode.Locked) { PointerOverPanel = false; return; }
            Vector2 m = mouse.position.ReadValue();
            PointerOverPanel = panelRect.Contains(new Vector2(m.x, Screen.height - m.y)); // GUI y runs top-down
        }

        /// <summary>Bot listesi maçta değiştiyse (botlar maç başında kurulur) yeniden toplar.</summary>
        void RefreshBrains()
        {
            if (match == null || (match.MatchId == lastMatchId && brains.Count == match.Characters.Count && !brains.Any(b => b == null))) return;
            brains.Clear();
            foreach (var c in match.Characters)
            {
                var b = c.GetComponent<UtilityBrain>();
                if (b != null) brains.Add(b);
            }
            lastMatchId = match.MatchId;
        }

        void OnGUI()
        {
            RefreshBrains();
            var watched = botCamera.Watched;
            if (watched == null || botCamera.ThirdPerson) DrawBars();
            if (watched != null)
            {
                if (!watched.Alive) DrawRespawnMessage();
                else if (!botCamera.ThirdPerson) DrawCrosshair();
            }

            panelRect.width = 280f;
            panelRect.x = Screen.width - panelRect.width - 10f;
            panelRect.height = 0f; // let GUILayout size the window to its content
            panelRect = GUILayout.Window(4711, panelRect, DrawPanel, "Geliştirici paneli  (F1)", GUILayout.Width(280f));
        }

        /// <summary>Canlı botların üstüne can barını ve seçildiyse karar bilgilerini çizer.</summary>
        void DrawBars()
        {
            if (!showBars && !showLabels) return;
            foreach (var b in brains)
            {
                Character c = b.Context?.Self;
                if (c == null || !c.Alive) continue;
                Vector3 sp = cam.WorldToScreenPoint(c.transform.position + Vector3.up * 2f);
                if (sp.z <= 0f) continue;
                float x = sp.x, y = Screen.height - sp.y;

                if (showBars)
                {
                    float h = Mathf.Clamp01(c.Health / b.Context.MaxHealth);
                    Fill(new Rect(x - 21f, y - 1f, 42f, 7f), Color.black);
                    Fill(new Rect(x - 20f, y, 40f * h, 5f), Color.Lerp(Color.red, Color.green, h));
                }
                if (showLabels)
                {
                    // Kimliği, kararı, puanları ve varsa bekleyen zili göster
                    string text = $"{FormatIdentity(b)}\n{FormatDecision(b)}\n{FormatPriorityScores(b)}\n{FormatPackageScores(b)}";
                    bool bellPending = b.PendingBell.Length > 0;
                    if (bellPending) text += $"\nzil: {b.PendingBell}";
                    float h = (bellPending ? 5 : 4) * 16f + 4f;
                    float width = Mathf.Max(220f, CenteredLabel.CalcSize(new GUIContent(text)).x + 8f);
                    ShadowLabel(new Rect(x - width * 0.5f, y - h - 2f, width, h), text);
                }
            }
        }

        void DrawRespawnMessage()
        {
            var r = new Rect(Screen.width * 0.5f - 150f, Screen.height * 0.5f - 15f, 300f, 30f);
            Fill(r, new Color(0f, 0f, 0f, 0.6f));
            GUI.Label(r, "Öldü, yeniden doğmayı bekliyor", CenteredLabel);
        }

        /// <summary>Bot gözünden bakarken ekranın ortasına nişangâh çizer.</summary>
        void DrawCrosshair()
        {
            float cx = Screen.width * 0.5f, cy = Screen.height * 0.5f;
            Color c = new Color(1f, 1f, 1f, 0.9f);
            Fill(new Rect(cx - 10f, cy - 1f, 7f, 2f), c);
            Fill(new Rect(cx + 3f, cy - 1f, 7f, 2f), c);
            Fill(new Rect(cx - 1f, cy - 10f, 2f, 7f), c);
            Fill(new Rect(cx - 1f, cy + 3f, 2f, 7f), c);
        }

        void DrawPanel(int id)
        {
            GUILayout.BeginVertical(GUILayout.Width(260f));
            if (GUILayout.Button(collapsed ? "Aç" : "Küçült")) collapsed = !collapsed;
            if (collapsed) { GUILayout.EndVertical(); return; }

            DrawMatch();
            DrawSpeed();
            DrawScenarios();
            GUILayout.Label("Göster", Bold);
            showBars = GUILayout.Toggle(showBars, " Can barları");
            showLabels = GUILayout.Toggle(showLabels, " Bot adı, kişiliği ve kararı");

            DrawWatchFilters();
            if (botCamera.Watched != null) DrawWatchedBot();

            GUILayout.Space(4f);
            GUILayout.Label("Bota tıkla: izle · V: 1./3. şahıs\nEsc / sağ tık: çık · Tab: sıradaki bot\nR: senaryoyu sıfırla\nSerbest kamerada Esc: imleci bırak", Small, GUILayout.Width(260f));
            GUILayout.EndVertical();
        }

        void DrawMatch()
        {
            if (match == null) return;
            float t = match.TimeLeft;
            GUILayout.Label($"Kalan süre: {(int)t / 60:00}:{(int)t % 60:00}", Bold);
            if (match.Objective != null)
                GUILayout.Label("Puan: " + string.Join("  ", match.Objective.TeamPoints.Select((p, i) => $"T{i + 1}: {p:0}")), Bold);
            var kills = match.TeamKills;
            GUILayout.Label("Öldürme: " + string.Join("  ", kills.Select((k, i) => $"T{i + 1}: {k}")));
        }

        void DrawSpeed()
        {
            bool controlsEnabled = GUI.enabled;
            GUI.enabled = controlsEnabled && suite?.IsRunning != true;
            GUILayout.Label("Oyun hızı", Bold);
            GUILayout.BeginHorizontal();
            foreach (float s in Speeds)
            {
                bool on = Mathf.Approximately(Time.timeScale, s);
                if (GUILayout.Toggle(on, s == 0f ? "Durdur" : $"{s}x", GUI.skin.button) && !on) Time.timeScale = s;
            }
            GUILayout.EndHorizontal();
            GUI.enabled = controlsEnabled;
        }

        void DrawScenarios()
        {
            EnsureRunner();
            var scenarios = TestScenarios.All;
            if (scenarios == null || scenarios.Length == 0) return;
            bool controlsEnabled = GUI.enabled;
            GUI.enabled = controlsEnabled && suite?.IsRunning != true;
            scenarioIndex = Mathf.Clamp(scenarioIndex, 0, scenarios.Length - 1);
            var options = scenarios.Select(s => $"{s.Category} · {s.Name}").ToList();
            scenarioIndex = Dropdown(5, "Senaryo", options, scenarioIndex);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Başlat") && runner != null)
            {
                var focus = runner.RunScenario(TestScenarios.All[scenarioIndex]);
                if (focus != null) botCamera.Watch(focus);
                else botCamera.StopWatching();
            }
            if (runner != null && runner.IsScenarioActive)
            {
                if (GUILayout.Button("Sıfırla (R)"))
                {
                    var focus = runner.RestartActive();
                    if (focus != null) botCamera.Watch(focus);
                }
                if (GUILayout.Button("Normal maç"))
                {
                    botCamera.StopWatching();
                    runner.ReturnToNormalMatch();
                }
            }
            GUILayout.EndHorizontal();
            if (runner != null && runner.IsScenarioActive)
                GUILayout.Label(runner.ActiveScenario.Description, Small);
            GUI.enabled = controlsEnabled;

            if (suite == null || runner == null) return;
            if (suite.IsRunning)
            {
                GUILayout.Label(suite.StatusText, Small);
                if (GUILayout.Button("Durdur")) suite.StopSuite();
            }
            else
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button($"Hepsini Test Et ({scenarios.Length})"))
                {
                    botCamera.StopWatching();
                    suite.RunAll(runner);
                }
                if (GUILayout.Button("×5 Test", GUILayout.Width(65f)))
                {
                    botCamera.StopWatching();
                    suite.RunAll(runner, 12f, 5);
                }
                GUILayout.EndHorizontal();
            }

            if (!string.IsNullOrEmpty(suite.LastSummary)) GUILayout.Label(suite.LastSummary, Small);
        }

        /// <summary>Amaç, beceri, hile, takım ve yöntem süzgeçleri; "rastgele izle" bu süzgeçlere uyan botlardan birini seçer.</summary>
        void DrawWatchFilters()
        {
            GUILayout.Space(4f);
            GUILayout.Label("Rastgele bot izle", Bold);

            var goalOptions = new List<string> { "Hepsi" };
            foreach (Goal g in Goals)
                goalOptions.Add($"{BotPersonality.GoalLabel(g)} ({brains.Count(b => b.Personality != null && b.Personality.Goal == g)})");

            var methodOptions = new List<string> { "Hepsi" };
            foreach (Method m in Methods)
                methodOptions.Add($"{BotPersonality.MethodLabel(m)} ({brains.Count(b => b.Personality != null && b.Personality.Method == m)})");

            goalIndex = Dropdown(0, "Amaç", goalOptions, goalIndex);
            skillIndex = Dropdown(1, "Beceri", SkillOptions, skillIndex);
            cheatIndex = Dropdown(2, "Hile", CheatOptions, cheatIndex);
            teamIndex = Dropdown(3, "Takım", TeamOptions, teamIndex);
            methodIndex = Dropdown(4, "Yöntem", methodOptions, methodIndex);

            var matches = brains.Where(b =>
                (goalIndex == 0 || (b.Personality != null && b.Personality.Goal == Goals[goalIndex - 1])) &&
                (b.Personality != null && SkillMatches(b.Personality.Tier)) &&
                (cheatIndex == 0 || (cheatIndex == 1) == (b.Cheat != null)) &&
                (teamIndex == 0 || b.Context.Self.Team == teamIndex - 1) &&
                (methodIndex == 0 || (b.Personality != null && b.Personality.Method == Methods[methodIndex - 1]))).ToList();

            if (GUILayout.Button($"Rastgele izle  ({matches.Count} uygun bot)"))
            {
                if (matches.Count == 0) message = "Bu süzgeçlere uyan bot yok.";
                else
                {
                    message = "";
                    // Prefer a living bot so the view does not open on a corpse.
                    var alive = matches.Where(b => b.Context.Self.Alive).ToList();
                    var pool = alive.Count > 0 ? alive : matches;
                    botCamera.Watch(pool[Random.Range(0, pool.Count)].Context.Self);
                }
            }
            if (message.Length > 0) GUILayout.Label(message, Small);
        }

        /// <summary>İzlenen botun kararını, puanlarını ve maç içindeki durumunu gösterir.</summary>
        void DrawWatchedBot()
        {
            var c = botCamera.Watched;
            var b = brains.FirstOrDefault(x => x.Context.Self == c);
            GUILayout.Space(4f);
            GUILayout.Label(b != null ? FormatIdentity(b) : c.PlayerId, Bold);
            if (b != null)
            {
                GUILayout.Label(FormatDecision(b));
                GUILayout.Label(FormatPriorityScores(b));
                GUILayout.Label(FormatPackageScores(b), Small);
                if (b.PendingBell.Length > 0) GUILayout.Label($"zil: {b.PendingBell}");
                GUILayout.Label($"Takım {c.Team + 1}");
                GUILayout.Label($"Hile: {(b.Cheat != null ? b.Cheat.name : "yok")}");
                GUILayout.Label($"Can: {c.Health:0} / {b.Context.MaxHealth:0}");
                var target = b.Context.Target;
                GUILayout.Label($"Hedef: {(target != null ? target.PlayerId : "yok")}");
            }
            if (GUILayout.Button(botCamera.ThirdPerson ? "1. şahıs (V)" : "3. şahıs (V)")) botCamera.ToggleViewMode();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Sıradaki (Tab)")) botCamera.WatchNext();
            if (GUILayout.Button("Serbest kamera (Esc)")) botCamera.StopWatching();
            GUILayout.EndHorizontal();
        }

        /// <summary>Seçili beceri süzgecinin botun seviyesiyle eşleşip eşleşmediğini döndürür.</summary>
        bool SkillMatches(SkillTier tier) => skillIndex switch
        {
            1 => tier == SkillTier.Novice,
            2 => tier == SkillTier.Mid,
            3 => tier == SkillTier.Pro,
            _ => true,
        };

        /// <summary>Açılır seçim kutusu: düğmeye basınca seçenekler altta listelenir, birine basınca kapanır.</summary>
        int Dropdown(int id, string label, IList<string> options, int current)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(60f));
            if (GUILayout.Button(options[current] + (openDropdown == id ? "  ▲" : "  ▼"))) openDropdown = openDropdown == id ? -1 : id;
            GUILayout.EndHorizontal();
            if (openDropdown != id) return current;
            for (int i = 0; i < options.Count; i++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Space(64f);
                if (GUILayout.Toggle(i == current, options[i], GUI.skin.button))
                {
                    if (i != current) openDropdown = -1;
                    current = i;
                }
                GUILayout.EndHorizontal();
            }
            return current;
        }

        /// <summary>Oyuncu kimliğini ve kişilik etiketini aynı satırda gösterir.</summary>
        static string FormatIdentity(UtilityBrain b) => $"{b.Context.Self.PlayerId} · {b.Personality?.Label ?? "-"}";

        /// <summary>Önceliğin Türkçe adını paketin etiketiyle birleştirir.</summary>
        static string FormatDecision(UtilityBrain b)
        {
            string priority = b.CurrentPriority switch
            {
                Priority.Survive => "Hayatta kal",
                Priority.Fight => "Savaş",
                _ => "Görev",
            };
            return $"{priority} · {b.CurrentPackage?.Label ?? "-"}";
        }

        /// <summary>Üç öncelik puanını sabit sırayla, kısa etiketleriyle gösterir.</summary>
        static string FormatPriorityScores(UtilityBrain b)
        {
            float[] scores = b.PriorityScores;
            return $"Ha {FormatScore(scores[(int)Priority.Survive])} Sa {FormatScore(scores[(int)Priority.Fight])} Gö {FormatScore(scores[(int)Priority.Objective])}";
        }

        /// <summary>Son seçimdeki en yüksek üç geçerli paket puanını büyükten küçüğe gösterir.</summary>
        static string FormatPackageScores(UtilityBrain b)
        {
            string scores = string.Join(" · ", b.PackageScores
                .Where(entry => !float.IsNaN(entry.score))
                .OrderByDescending(entry => entry.score)
                .Take(3)
                .Select(entry => $"{entry.package.Label} {FormatScore(entry.score)}"));
            return scores.Length > 0 ? scores : "-";
        }

        /// <summary>Puanı iki ondalık basamakla, elenen seçeneği çizgiyle gösterir.</summary>
        static string FormatScore(float score) => float.IsNaN(score) ? "-" : score.ToString("0.00", CultureInfo.InvariantCulture);

        /// <summary>Açık zeminde de okunsun diye yazıyı önce siyah gölge, sonra beyaz olarak çizer.</summary>
        void ShadowLabel(Rect r, string text)
        {
            Color old = GUI.contentColor;
            GUI.contentColor = Color.black;
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), text, CenteredLabel);
            GUI.contentColor = old;
            GUI.Label(r, text, CenteredLabel);
        }

        static void Fill(Rect r, Color c)
        {
            Color old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        GUIStyle bold, small, centered;
        GUIStyle Bold => bold ??= new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
        GUIStyle Small => small ??= new GUIStyle(GUI.skin.label) { fontSize = 11, wordWrap = true };
        GUIStyle CenteredLabel => centered ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, normal = { textColor = Color.white } };
    }
}
