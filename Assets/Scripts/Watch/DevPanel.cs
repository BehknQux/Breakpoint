using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Breakpoint.Game;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Breakpoint.Watch
{
    /// <summary>
    /// İzleme modunun ekran araçları: botların üstünde can barı ve etiket, bot gözünden bakarken nişangâh ve üç bölgeli geliştirici arayüzü.
    /// Üstte maç durumu, hız ve geri sarma; solda inceleme ve not; sağda senaryolar ve süzgeçli "rastgele bot izle". Bota geçişi BotCamera yapar.
    /// </summary>
    [RequireComponent(typeof(BotCamera))]
    [DefaultExecutionOrder(-100)]
    public sealed class DevPanel : MonoBehaviour
    {
        /// <summary>Fare panelin üstünde mi; FreeCamera ve BotCamera bu tıklamaları dünyaya iletmez.</summary>
        public static bool PointerOverPanel { get; private set; }
        /// <summary>Not kutusu odaktayken true; kısayollar ve serbest kamera hareketi kilitlenir.</summary>
        public static bool TypingInUI { get; private set; }
        /// <summary>← → tuşları geri sarmaya ayrılmışken true.</summary>
        public static bool ArrowsScrub { get; private set; }

        const string NoteControl = "NoteInput";
        const float LeftWidth = 270f, RightWidth = 265f;

        static readonly string[] SkillOptions = { "Hepsi", "Acemi (0–0,3)", "Orta (0,3–0,7)", "Pro (0,7–1)" };
        static readonly string[] CheatOptions = { "Hepsi", "Hileli", "Temiz" };
        static readonly string[] TeamOptions = { "Hepsi", "Takım 1", "Takım 2", "Takım 3", "Takım 4" };
        static readonly Goal[] Goals = (Goal[])System.Enum.GetValues(typeof(Goal));
        static readonly Method[] Methods = (Method[])System.Enum.GetValues(typeof(Method));
        static readonly float[] Speeds = { 0.5f, 0.75f, 1f, 2f, 4f };

        BotCamera botCamera;
        Camera cam;
        MatchManager match;
        TestScenarioRunner runner;
        ScenarioTestSuite suite;
        bool tacticalPause;
        float resumeSpeed;
        float savedSpeed = 1f;
        CursorLockMode resumeCursorLock;
        int scenarioIndex;
        string lastMatchId;
        /// <summary>Maçtaki botların kişiliği, becerisi ve kararları bu beyinlerden okunur.</summary>
        readonly List<UtilityBrain> brains = new List<UtilityBrain>();

        Rect topRect, leftRect, rightRect;
        bool collapsed, blurNote, showBars = true, showDecision = true, showSight = true, showHearing = true, showRoute;
        Vector2 leftScroll, rightScroll;
        /// <summary>İncelenen botlar; seçili katmanlar bunlar (ve izlenen bot) için çizilir.</summary>
        static readonly List<Character> inspected = new List<Character>();
        static readonly Color[] TeamColors =
        {
            new Color(0.3f, 0.6f, 1f), new Color(1f, 0.35f, 0.3f), new Color(0.4f, 0.9f, 0.4f), new Color(1f, 0.85f, 0.2f),
        };

        internal static Color TeamColor(Character c) => TeamColors[c.Team % TeamColors.Length];

        /// <summary>Botu inceleme listesine ekler, listedeyse çıkarır (Shift+tık ve panel düğmeleri).</summary>
        public static void ToggleInspect(Character c)
        {
            if (c == null) return;
            if (!inspected.Remove(c)) inspected.Add(c);
        }

        internal static bool ShiftHeld(Keyboard kb) => kb != null && (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed);
        int goalIndex, skillIndex, cheatIndex, teamIndex, methodIndex;
        /// <summary>Açık olan açılır listenin kimliği; -1 ise hiçbiri açık değil.</summary>
        int openDropdown = -1;
        string message = "";
        MatchRecorder recorder;
        string noteText = "", bookmarkMessage = "";

        void Awake()
        {
            botCamera = GetComponent<BotCamera>();
            cam = GetComponent<Camera>();
            recorder = GetComponent<MatchRecorder>();
            if (recorder == null) recorder = gameObject.AddComponent<MatchRecorder>();
#if UNITY_EDITOR
            if (HumanPlayer.TakeRequest()) gameObject.AddComponent<HumanPlayer>();
#endif
        }

        void SaveBookmark()
        {
            try
            {
                string path = recorder.SaveBookmark(noteText, inspected, botCamera.Watched);
                bookmarkMessage = $"Kaydedildi (yol panoda): {System.IO.Path.GetFileName(path)}";
                noteText = "";
            }
            catch (System.Exception e)
            {
                bookmarkMessage = "Kaydedilemedi: " + e.Message;
            }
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
            bool suiteRunning = suite?.IsRunning == true;
            UpdateTacticalPause(!TypingInUI && ShiftHeld(kb) && !suiteRunning);
            if (Time.timeScale > 0f) savedSpeed = Time.timeScale;

            if (kb != null)
            {
                if (kb.f2Key.wasPressedThisFrame) SaveBookmark();
                if (TypingInUI)
                {
                    if (kb.escapeKey.wasPressedThisFrame) blurNote = true;
                }
                else
                {
                    if (kb.f1Key.wasPressedThisFrame) collapsed = !collapsed;
                    if (kb.rKey.wasPressedThisFrame && runner != null && runner.IsScenarioActive && !suiteRunning) RestartScenario();
                    if (!suiteRunning) SpeedKeys(kb);
                    if (CanScrub && kb.leftArrowKey.wasPressedThisFrame) Step(-1);
                    if (CanScrub && kb.rightArrowKey.wasPressedThisFrame) Step(1);
                }
            }
            ArrowsScrub = CanScrub;

            var mouse = Mouse.current;
            PointerOverPanel = false;
            if (mouse == null || Cursor.lockState == CursorLockMode.Locked) return;
            Vector2 m = mouse.position.ReadValue();
            var p = new Vector2(m.x, Screen.height - m.y); // GUI y runs top-down
            PointerOverPanel = !collapsed && (topRect.Contains(p) || leftRect.Contains(p) || rightRect.Contains(p));
            // IMGUI dünyaya tıklayınca odağı bırakmaz; bırakmazsa kısayollar kilitli kalır.
            if (TypingInUI && !PointerOverPanel && mouse.leftButton.wasPressedThisFrame) blurNote = true;
        }

        bool CanScrub => Time.timeScale == 0f && recorder.FrameCount > 1;

        void SpeedKeys(Keyboard kb)
        {
            if (kb.spaceKey.wasPressedThisFrame) SetSpeed((tacticalPause ? resumeSpeed : Time.timeScale) > 0f ? 0f : savedSpeed);
            var digits = new[] { kb.digit1Key, kb.digit2Key, kb.digit3Key, kb.digit4Key, kb.digit5Key };
            for (int i = 0; i < digits.Length; i++)
                if (digits[i].wasPressedThisFrame) SetSpeed(Speeds[i]);
        }

        /// <summary>0 durdurur. Shift basılıyken hız, tuş bırakılınca uygulanır.</summary>
        void SetSpeed(float speed)
        {
            if (speed > 0f) savedSpeed = speed;
            if (tacticalPause) { resumeSpeed = speed; return; }
            if (speed > 0f) recorder.ExitScrub();
            Time.timeScale = speed;
        }

        void Step(int frames)
        {
            int current = recorder.ScrubIndex < 0 ? recorder.FrameCount - 1 : recorder.ScrubIndex;
            recorder.ScrubTo(current + frames);
        }

        void RestartScenario()
        {
            recorder.ExitScrub();
            var focus = runner.RestartActive();
            if (focus != null) botCamera.Watch(focus);
        }

        void UpdateTacticalPause(bool hold)
        {
            if (!hold)
            {
                EndTacticalPause();
                return;
            }

            if (!tacticalPause)
            {
                resumeSpeed = Time.timeScale;
                resumeCursorLock = Cursor.lockState;
                tacticalPause = true;
            }
            Time.timeScale = 0f;
            Cursor.lockState = CursorLockMode.None;
        }

        void EndTacticalPause()
        {
            if (!tacticalPause) return;
            tacticalPause = false;
            if (suite?.IsRunning != true) Time.timeScale = resumeSpeed;
            Cursor.lockState = resumeCursorLock;
        }

        void OnDisable()
        {
            EndTacticalPause();
            PointerOverPanel = false;
            TypingInUI = false;
            ArrowsScrub = false;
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
            if (blurNote)
            {
                blurNote = false;
                GUI.FocusControl(null);
                GUIUtility.keyboardControl = 0;
            }
            RefreshBrains();
            var watched = botCamera.Watched;

            float middle = Mathf.Clamp(Screen.width - LeftWidth - RightWidth - 40f, 360f, 560f);
            bool scrubBar = CanScrub;
            topRect = new Rect((Screen.width - middle) * 0.5f, 10f, middle, scrubBar ? 82f : 56f);
            leftRect = new Rect(10f, 10f, LeftWidth, Screen.height - 20f);
            rightRect = new Rect(Screen.width - RightWidth - 10f, 10f, RightWidth, Screen.height - 20f);

            DrawBars();
            if (watched != null)
            {
                DrawOwnHealth(watched);
                if (!watched.Alive) DrawRespawnMessage();
                else if (!botCamera.ThirdPerson) DrawCrosshair();
            }
            DrawInspected(watched);

            if (!collapsed)
            {
                DrawTopBar(scrubBar);
                DrawSide(leftRect, ref leftScroll, DrawLeft);
                DrawSide(rightRect, ref rightScroll, DrawRight);
            }
            TypingInUI = !collapsed && GUI.GetNameOfFocusedControl() == NoteControl;
        }

        static void DrawSide(Rect rect, ref Vector2 scroll, System.Action content)
        {
            GUILayout.BeginArea(rect, GUI.skin.box);
            scroll = GUILayout.BeginScrollView(scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
            content();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        void DrawTopBar(bool scrubBar)
        {
            GUILayout.BeginArea(topRect, GUI.skin.box);
            DrawMatch();
            DrawSpeed();
            if (scrubBar) DrawScrubBar();
            GUILayout.EndArea();
        }

        void DrawScrubBar()
        {
            int last = recorder.FrameCount - 1;
            int current = recorder.ScrubIndex < 0 ? last : recorder.ScrubIndex;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("←", GUILayout.Width(28f))) Step(-1);
            int picked = Mathf.RoundToInt(GUILayout.HorizontalSlider(current, 0f, last, GUILayout.ExpandWidth(true)));
            if (picked != current) recorder.ScrubTo(picked);
            if (GUILayout.Button("→", GUILayout.Width(28f))) Step(1);
            GUILayout.Label(recorder.ScrubIndex < 0 ? "Canlı" : recorder.ScrubOffset.ToString("0.0", CultureInfo.InvariantCulture) + "s", GUILayout.Width(45f));
            if (GUILayout.Button("Canlıya Dön", GUILayout.Width(90f))) recorder.ExitScrub();
            GUILayout.EndHorizontal();
        }

        void DrawLeft()
        {
            DrawInspector();
            DrawBookmark();
            DrawDecisionHistory();
        }

        void DrawRight()
        {
            DrawScenarios();
            DrawWatchFilters();
            if (botCamera.Watched != null) DrawWatchedBot();
            GUILayout.Space(4f);
            GUILayout.Label("Bota tıkla: izle · Shift+tık: incele\nShift basılı: dondur ve imleci bırak\nSpace: durdur/devam · 1-5: hız\n← →: geri sar (dururken) · F2: anı kaydet\nCtrl: hızlı uçuş · V: 1./3. şahıs\nTab: sıradaki bot · Esc / sağ tık: çık\nR: senaryoyu sıfırla · F1: arayüzü gizle", Small);
        }

        /// <summary>İnceleme listesindeki botlar ile izlenen bot için seçili katmanları çizer.</summary>
        void DrawInspected(Character watched)
        {
            if (Event.current.type != EventType.Repaint) return;
            inspected.RemoveAll(c => c == null);
            if (recorder.ScrubIndex >= 0) { DrawPastCards(watched); return; }
            foreach (var b in brains)
            {
                Character c = b.Context?.Self;
                if (c == null || !c.Alive || (c != watched && !inspected.Contains(c))) continue;
                // FPS'te kendi kartımız kamerayı kapatır
                string card = showDecision && !(c == watched && !botCamera.ThirdPerson) ? FormatCard(b) : null;
                Character causeEnemy = b.LastDecision.CauseEnemy;
                string causeEnemyLabel = showDecision && causeEnemy != null && causeEnemy.Alive ? BotName(causeEnemy) : null;
                BotPerceptionDebug.Draw(cam, b, card, TeamColor(c), showDecision, showSight, showHearing, showRoute, causeEnemyLabel);
            }
        }

        /// <summary>Geri sarılmışken canlı katmanlar yanıltır; o karenin karar ve algı özeti yazılır.</summary>
        void DrawPastCards(Character watched)
        {
            if (!showDecision) return;
            foreach (var b in brains)
            {
                Character c = b.Context?.Self;
                if (c == null || (c != watched && !inspected.Contains(c)) || (c == watched && !botCamera.ThirdPerson)) continue;
                var r = recorder.PastRow(c);
                if (r == null || !r.Alive || !BotPerceptionDebug.ToScreen(cam, c.transform.position + Vector3.up * 2.6f, out var p)) continue;
                BotPerceptionDebug.Label(p, $"{BotName(c)} · {r.Priority} → {r.Package} ({r.Approach})\nHedef: {r.Target} | Can: {r.Health:0}\nNeden: {r.Reason}\nGördükleri: {r.Visible}\nHafıza: {r.Memory.Replace("; ", "\n")}", TeamColor(c));
            }
        }

        /// <summary>Takım içindeki sıraya göre "T1-2" biçiminde kısa bot adı.</summary>
        string BotName(Character c)
        {
            int index = 0;
            foreach (var brain in brains)
            {
                Character bot = brain.Context?.Self;
                if (bot == null || bot.Team != c.Team) continue;
                index++;
                if (bot == c) return $"T{c.Team + 1}-{index}";
            }
            return c.PlayerId;
        }

        static string ApproachLabel(Approach a) => a switch
        {
            Approach.Travel => "Yolculuk",
            Approach.Cautious => "Temkinli",
            Approach.HoldAngle => "Açı tut",
            Approach.Engage => "Çatış",
            _ => "Kaç",
        };

        /// <summary>Karar kartı kimliği, kararı, hedef ve canı ve kararın sebebini gösterir.</summary>
        string FormatCard(UtilityBrain b)
        {
            var c = b.Context.Self;
            string tier = b.Personality != null ? b.Personality.Label : "-";
            string approach = b.Context.Intent.HasIntent ? $" ({ApproachLabel(b.Context.Intent.Approach)})" : "";
            var target = b.Context.Target;
            return $"{BotName(c)} · {tier}\n{FormatDecision(b).Replace(" · ", " → ")}{approach}\nHedef: {(target != null ? BotName(target) : "yok")} | Can: {c.Health:0}\nNeden: {b.LastDecision.Reason ?? "-"}";
        }

        /// <summary>Canlı botların üstüne can barını çizer.</summary>
        void DrawBars()
        {
            if (!showBars) return;
            foreach (var b in brains)
            {
                Character c = b.Context?.Self;
                if (c == null) continue;
                var past = recorder.PastRow(c);
                if (!(past?.Alive ?? c.Alive)) continue;
                if (c == botCamera.Watched && !botCamera.ThirdPerson) continue; // FPS: kendi kafamızın barı kamerayı kapatır
                Vector3 sp = cam.WorldToScreenPoint(c.transform.position + Vector3.up * 2f);
                if (sp.z <= 0f) continue;
                float x = sp.x, y = Screen.height - sp.y;

                float h = Mathf.Clamp01((past?.Health ?? c.Health) / b.Context.MaxHealth);
                Fill(new Rect(x - 21f, y - 1f, 42f, 7f), Color.black);
                Fill(new Rect(x - 20f, y, 40f * h, 5f), Color.Lerp(Color.red, Color.green, h));
            }
        }

        /// <summary>İzlenen botun canını ekranın üst ortasında, oynatma çubuğunun altında çizer.</summary>
        void DrawOwnHealth(Character c)
        {
            float max = Mathf.Max(1f, brains.FirstOrDefault(x => x.Context.Self == c)?.Context.MaxHealth ?? 100f);
            float health = recorder.PastRow(c)?.Health ?? c.Health;
            float h = Mathf.Clamp01(health / max);
            var r = new Rect(Screen.width * 0.5f - 120f, collapsed ? 10f : topRect.yMax + 4f, 240f, 18f);
            Fill(r, Color.black);
            Fill(new Rect(r.x + 2f, r.y + 2f, 236f * h, 14f), Color.Lerp(Color.red, Color.green, h));
            GUI.Label(r, $"Can: {health:0} / {max:0}", CenteredLabel);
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

        /// <summary>Bot seçici ve 4 katman anahtarı; katmanlar seçili botlar ile izlenen bot için çizilir.</summary>
        void DrawInspector()
        {
            GUILayout.Label("İncele (Serbest/İzleme)", Bold);
            var chars = brains.Select(b => b.Context.Self).Where(c => c != null).OrderBy(c => c.Team).ToList();
            for (int i = 0; i < chars.Count; i += 3)
            {
                GUILayout.BeginHorizontal();
                for (int j = i; j < Mathf.Min(i + 3, chars.Count); j++)
                {
                    var c = chars[j];
                    Color old = GUI.contentColor;
                    GUI.contentColor = TeamColor(c);
                    bool on = inspected.Contains(c);
                    if (GUILayout.Toggle(on, BotName(c), GUI.skin.button, GUILayout.Width(76f)) != on) ToggleInspect(c);
                    GUI.contentColor = old;
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Hepsi"))
                foreach (var c in chars)
                    if (!inspected.Contains(c)) inspected.Add(c);
            if (GUILayout.Button("Temizle")) inspected.Clear();
            GUILayout.EndHorizontal();
            showBars = GUILayout.Toggle(showBars, " Can barları");
            showDecision = GUILayout.Toggle(showDecision, " Karar kartı");
            showSight = GUILayout.Toggle(showSight, " Görme (konisi + gördükleri)");
            showHearing = GUILayout.Toggle(showHearing, " Duyma & Hafıza");
            showRoute = GUILayout.Toggle(showRoute, " Rota & Hedef");
        }

        void DrawMatch()
        {
            if (match == null) return;
            float t = match.TimeLeft;
            string points = match.Objective != null ? "  ·  Puan " + string.Join(" / ", match.Objective.TeamPoints.Select(p => p.ToString("0"))) : "";
            GUILayout.Label($"{(int)t / 60:00}:{(int)t % 60:00}{points}  ·  Öldürme {string.Join(" / ", match.TeamKills)}", CenteredLabel);
        }

        void DrawSpeed()
        {
            bool controlsEnabled = GUI.enabled;
            GUI.enabled = controlsEnabled && suite?.IsRunning != true;
            float selected = tacticalPause ? resumeSpeed : Time.timeScale;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(selected > 0f ? "Durdur (Space)" : "Devam (Space)", GUILayout.Width(110f))) SetSpeed(selected > 0f ? 0f : savedSpeed);
            for (int i = 0; i < Speeds.Length; i++)
            {
                bool on = Mathf.Approximately(selected, Speeds[i]);
                string label = $"{i + 1}: {Speeds[i].ToString("0.##", CultureInfo.InvariantCulture)}x";
                if (GUILayout.Toggle(on, label, GUI.skin.button) && !on) SetSpeed(Speeds[i]);
            }
            GUILayout.EndHorizontal();
            GUI.enabled = controlsEnabled;
        }

        void DrawDecisionHistory()
        {
            Character c = botCamera.Watched;
            if (c == null) c = inspected.FirstOrDefault(bot => bot != null);
            if (c == null) return;
            var brain = brains.FirstOrDefault(b => b.Context?.Self == c);
            if (brain == null) return;

            GUILayout.Label($"Son kararlar · {BotName(c)}", Bold);
            var history = brain.DecisionHistory;
            for (int i = history.Count - 1; i >= 0; i--)
            {
                var decision = history[i];
                string time = decision.Time.ToString("0.0", CultureInfo.InvariantCulture);
                GUILayout.Label($"{time}s · {PriorityLabel(decision.Priority)} → {decision.PackageLabel} ({decision.Reason})", Small);
            }
        }

        void DrawBookmark()
        {
            GUILayout.Space(4f);
            GUILayout.Label("Anı Kaydet / Not Al (F2)", Bold);
            GUI.SetNextControlName(NoteControl);
            noteText = GUILayout.TextArea(noteText, NoteStyle, GUILayout.Width(235f), GUILayout.Height(58f));
            if (GUILayout.Button("Anı Kaydet (F2)")) SaveBookmark();
            if (bookmarkMessage.Length > 0)
            {
                Color old = GUI.contentColor;
                GUI.contentColor = bookmarkMessage.StartsWith("Kaydedildi") ? new Color(0.4f, 1f, 0.4f) : new Color(1f, 0.5f, 0.4f);
                GUILayout.Label(bookmarkMessage, Small);
                GUI.contentColor = old;
            }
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
                recorder.ExitScrub();
                var focus = runner.RunScenario(TestScenarios.All[scenarioIndex]);
                if (focus != null) botCamera.Watch(focus);
                else botCamera.StopWatching();
            }
            if (runner != null && runner.IsScenarioActive)
            {
                if (GUILayout.Button("Sıfırla (R)")) RestartScenario();
                if (GUILayout.Button("Normal maç"))
                {
                    recorder.ExitScrub();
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
                    EndTacticalPause();
                    recorder.ExitScrub();
                    botCamera.StopWatching();
                    suite.RunAll(runner);
                }
                if (GUILayout.Button("×5 Test", GUILayout.Width(65f)))
                {
                    EndTacticalPause();
                    recorder.ExitScrub();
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
            if (BotPackages.MethodsEnabled) methodIndex = Dropdown(4, "Yöntem", methodOptions, methodIndex);
            else methodIndex = 0;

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
            if (GUILayout.Button("Serbest (Esc)")) botCamera.StopWatching();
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
            if (GUILayout.Button(options[current] + (openDropdown == id ? "  ▲" : "  ▼"), WrapButton, GUILayout.Width(160f))) openDropdown = openDropdown == id ? -1 : id;
            GUILayout.EndHorizontal();
            if (openDropdown != id) return current;
            for (int i = 0; i < options.Count; i++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Space(64f);
                if (GUILayout.Toggle(i == current, options[i], WrapButton, GUILayout.Width(160f)))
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
        static string FormatDecision(UtilityBrain b) => $"{PriorityLabel(b.CurrentPriority)} · {b.CurrentPackage?.Label ?? "-"}";

        static string PriorityLabel(Priority priority) => priority switch
        {
            Priority.Survive => "Hayatta kal",
            Priority.Fight => "Savaş",
            _ => "Görev",
        };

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

        static void Fill(Rect r, Color c)
        {
            Color old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        GUIStyle bold, small, centered, note, wrapButton;
        GUIStyle Bold => bold ??= new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
        GUIStyle Small => small ??= new GUIStyle(GUI.skin.label) { fontSize = 11, wordWrap = true };
        GUIStyle CenteredLabel => centered ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, normal = { textColor = Color.white } };
        GUIStyle NoteStyle => note ??= new GUIStyle(GUI.skin.textArea) { wordWrap = true };
        GUIStyle WrapButton => wrapButton ??= new GUIStyle(GUI.skin.button) { wordWrap = true };
    }
}
