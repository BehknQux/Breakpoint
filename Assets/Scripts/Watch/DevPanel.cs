using System.Collections.Generic;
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

        static readonly string[] SkillOptions = { "Hepsi", "Düşük (0–0,33)", "Orta (0,33–0,66)", "Yüksek (0,66–1)" };
        static readonly string[] CheatOptions = { "Hepsi", "Hileli", "Temiz" };
        static readonly string[] TeamOptions = { "Hepsi", "Takım 1", "Takım 2", "Takım 3", "Takım 4" };
        static readonly float[] Speeds = { 0f, 1f, 2f, 4f };

        BotCamera botCamera;
        Camera cam;
        MatchManager match;
        /// <summary>Maçtaki botların beyinleri; profil, beceri ve eylem bilgisi buradan okunur.</summary>
        readonly List<UtilityBrain> brains = new List<UtilityBrain>();

        Rect panelRect = new Rect(0f, 10f, 280f, 0f);
        bool collapsed, showBars = true, showLabels;
        int profileIndex, skillIndex, cheatIndex, teamIndex;
        /// <summary>Açık olan açılır listenin kimliği; -1 ise hiçbiri açık değil.</summary>
        int openDropdown = -1;
        string message = "";

        void Awake()
        {
            botCamera = GetComponent<BotCamera>();
            cam = GetComponent<Camera>();
        }

        void Start() => match = FindFirstObjectByType<MatchManager>();

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.f1Key.wasPressedThisFrame) collapsed = !collapsed;

            var mouse = Mouse.current;
            if (mouse == null || Cursor.lockState == CursorLockMode.Locked) { PointerOverPanel = false; return; }
            Vector2 m = mouse.position.ReadValue();
            PointerOverPanel = panelRect.Contains(new Vector2(m.x, Screen.height - m.y)); // GUI y runs top-down
        }

        /// <summary>Bot listesi maçta değiştiyse (botlar maç başında kurulur) yeniden toplar.</summary>
        void RefreshBrains()
        {
            if (match == null || brains.Count == match.Characters.Count) return;
            brains.Clear();
            foreach (var c in match.Characters)
            {
                var b = c.GetComponent<UtilityBrain>();
                if (b != null) brains.Add(b);
            }
        }

        void OnGUI()
        {
            RefreshBrains();
            if (botCamera.Watched == null) DrawBars();
            else DrawCrosshair();

            panelRect.width = 280f;
            panelRect.x = Screen.width - panelRect.width - 10f;
            panelRect.height = 0f; // let GUILayout size the window to its content
            panelRect = GUILayout.Window(4711, panelRect, DrawPanel, "Geliştirici paneli  (F1)", GUILayout.Width(280f));
        }

        /// <summary>Serbest kamerada her canlı botun başının üstüne can barı, istenirse adını ve o anki eylemini çizer.</summary>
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
                    string action = b.Current != null ? b.Current.name : "-";
                    ShadowLabel(new Rect(x - 70f, y - 34f, 140f, 34f), $"{c.PlayerId}\n{action}");
                }
            }
        }

        /// <summary>Bot gözünden bakarken ekranın ortasına nişangâh çizer; bot ölüyse bunu yazar.</summary>
        void DrawCrosshair()
        {
            float cx = Screen.width * 0.5f, cy = Screen.height * 0.5f;
            if (!botCamera.Watched.Alive)
            {
                var r = new Rect(cx - 150f, cy - 15f, 300f, 30f);
                Fill(r, new Color(0f, 0f, 0f, 0.6f));
                GUI.Label(r, "Öldü, yeniden doğmayı bekliyor", CenteredLabel);
                return;
            }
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
            GUILayout.Label("Göster", Bold);
            showBars = GUILayout.Toggle(showBars, " Can barları");
            showLabels = GUILayout.Toggle(showLabels, " Bot adı ve eylemi");

            DrawWatchFilters();
            if (botCamera.Watched != null) DrawWatchedBot();

            GUILayout.Space(4f);
            GUILayout.Label("Bota tıkla: gözünden izle\nEsc / sağ tık: çık · Tab: sıradaki bot\nSerbest kamerada Esc: imleci bırak", Small, GUILayout.Width(260f));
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
            GUILayout.Label("Oyun hızı", Bold);
            GUILayout.BeginHorizontal();
            foreach (float s in Speeds)
            {
                bool on = Mathf.Approximately(Time.timeScale, s);
                if (GUILayout.Toggle(on, s == 0f ? "Durdur" : $"{s}x", GUI.skin.button) && !on) Time.timeScale = s;
            }
            GUILayout.EndHorizontal();
        }

        /// <summary>Profil, beceri, hile ve takım süzgeçleri; "rastgele izle" bu süzgeçlere uyan botlardan birini seçer.</summary>
        void DrawWatchFilters()
        {
            GUILayout.Space(4f);
            GUILayout.Label("Rastgele bot izle", Bold);

            var profiles = brains.Where(b => b.Profile != null).Select(b => b.Profile).Distinct().OrderBy(p => p.name).ToList();
            var profileOptions = new List<string> { "Hepsi" };
            profileOptions.AddRange(profiles.Select(p => $"{ProfileLabel(p.name)} ({brains.Count(b => b.Profile == p)})"));
            profileIndex = Mathf.Min(profileIndex, profileOptions.Count - 1);

            profileIndex = Dropdown(0, "Profil", profileOptions, profileIndex);
            skillIndex = Dropdown(1, "Beceri", SkillOptions, skillIndex);
            cheatIndex = Dropdown(2, "Hile", CheatOptions, cheatIndex);
            teamIndex = Dropdown(3, "Takım", TeamOptions, teamIndex);

            var matches = brains.Where(b =>
                (profileIndex == 0 || b.Profile == profiles[profileIndex - 1]) &&
                SkillMatches(b.Skill) &&
                (cheatIndex == 0 || (cheatIndex == 1) == (b.Cheat != null)) &&
                (teamIndex == 0 || b.Context.Self.Team == teamIndex - 1)).ToList();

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

        void DrawWatchedBot()
        {
            var c = botCamera.Watched;
            var b = brains.FirstOrDefault(x => x.Context.Self == c);
            GUILayout.Space(4f);
            GUILayout.Label($"İzlenen: {c.PlayerId}", Bold);
            if (b != null)
            {
                GUILayout.Label($"Takım {c.Team + 1} · {ProfileLabel(b.Profile != null ? b.Profile.name : "-")} · beceri {b.Skill:0.00}");
                GUILayout.Label($"Hile: {(b.Cheat != null ? b.Cheat.name : "yok")}");
                GUILayout.Label($"Eylem: {(b.Current != null ? b.Current.name : "-")}");
                GUILayout.Label($"Can: {c.Health:0} / {b.Context.MaxHealth:0}");
                var target = b.Context.Target;
                GUILayout.Label($"Hedef: {(target != null ? target.PlayerId : "yok")}");
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Sıradaki (Tab)")) botCamera.WatchNext();
            if (GUILayout.Button("Serbest kamera (Esc)")) botCamera.StopWatching();
            GUILayout.EndHorizontal();
        }

        bool SkillMatches(float s) => skillIndex switch
        {
            1 => s < 0.33f,
            2 => s >= 0.33f && s < 0.66f,
            3 => s >= 0.66f,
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

        static string ProfileLabel(string asset) => asset switch
        {
            "Aggressive" => "Saldırgan",
            "Defensive" => "Savunmacı",
            "Collector" => "Toplayıcı",
            "Novice" => "Acemi",
            _ => asset,
        };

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
