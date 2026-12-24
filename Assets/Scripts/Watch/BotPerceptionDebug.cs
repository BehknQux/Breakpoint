using Breakpoint.Game;
using UnityEngine;

namespace Breakpoint.Watch
{
    /// <summary>
    /// İncelenen botun karar kartını, görüş yelpazesini, hafıza kartlarını ve rotasını çizer.
    /// URP'de OnPostRender çalışmadığı için DevPanel.OnGUI içinde ekran projeksiyonu ile çağrılır.
    /// </summary>
    public static class BotPerceptionDebug
    {
        const int FanRays = 16, CircleSegments = 24;
        static readonly Color FanColor = new Color(1f, 1f, 0.3f, 0.7f);
        static readonly Color SeenColor = new Color(0.2f, 1f, 0.9f, 1f);
        static readonly Color RouteColor = new Color(1f, 0.85f, 0.2f, 0.9f);

        /// <summary>Seçili katmanları çizer; kart metni (boşsa çizilmez) DevPanel'den gelir. Tüm etiketler koyu arka planlıdır.</summary>
        public static void Draw(Camera cam, UtilityBrain brain, string card, Color teamColor, bool decision, bool sight, bool hearing, bool route, string causeEnemyLabel)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            var ctx = brain?.Context;
            if (ctx == null || ctx.Self == null || !ctx.Self.Alive) return;
            if (!string.IsNullOrEmpty(card) && ToScreen(cam, ctx.Self.transform.position + Vector3.up * 2.6f, out var cp))
                Label(cp, card, teamColor);
            if (sight) DrawSight(cam, ctx);
            if (hearing) DrawMemory(cam, ctx);
            if (route && ctx.Intent.MoveGoal.HasValue) DrawRoute(cam, ctx, ctx.Intent.MoveGoal.Value);
            if (decision) DrawCause(cam, ctx.Self, brain.LastDecision, causeEnemyLabel);
        }

        static void DrawCause(Camera cam, Character bot, UtilityBrain.DecisionRecord decision, string enemyLabel)
        {
            var enemy = decision.CauseEnemy;
            bool enemyAlive = enemy != null && enemy.Alive;
            bool markPoint = decision.CausePoint.HasValue &&
                (decision.CauseKind == UtilityBrain.CauseKind.Sound || decision.CauseKind == UtilityBrain.CauseKind.TeamIntel ||
                 decision.CauseKind == UtilityBrain.CauseKind.LostTarget);
            bool markEnemy = enemyAlive && !markPoint;
            Vector3? point = markEnemy ? enemy.Eye : decision.CausePoint;
            if (!point.HasValue) return;

            (string label, Color color) = decision.CauseKind switch
            {
                UtilityBrain.CauseKind.EnemySight => ("GÖRDÜ", new Color(1f, 0.2f, 0.24f)),
                UtilityBrain.CauseKind.Hit => ("VURDU", new Color(1f, 0.4f, 0.18f)),
                UtilityBrain.CauseKind.Sound => ("SES", new Color(1f, 0.72f, 0.12f)),
                UtilityBrain.CauseKind.TeamIntel => ("TAKIM", new Color(0.75f, 0.48f, 1f)),
                UtilityBrain.CauseKind.TeamHelp => ("YARDIM", new Color(0.32f, 0.72f, 1f)),
                UtilityBrain.CauseKind.LowHealth => ("CAN AZ", new Color(1f, 0.5f, 0.78f)),
                UtilityBrain.CauseKind.LostTarget => ("KAYBETTİ", new Color(0.64f, 0.75f, 1f)),
                UtilityBrain.CauseKind.Search => ("ARAMA", new Color(0.5f, 1f, 0.65f)),
                _ => ("OLAY", Color.white),
            };

            Vector3 origin = bot.Eye;
            Vector3 end = point.Value + (markEnemy ? Vector3.zero : Vector3.up * 0.25f);
            if (ToScreen(cam, end, out var endpoint))
            {
                if (ToScreen(cam, origin, out var start)) Line(start, endpoint, color, 3f);
                else if ((cam.transform.position - origin).sqrMagnitude < 0.04f)
                    Line(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f + 14f), endpoint, color, 3f);
            }

            Vector3 labelPoint = markEnemy ? enemy.transform.position + Vector3.up * 3.55f : end + Vector3.up * 0.7f;
            if (ToScreen(cam, labelPoint, out var p))
            {
                string text = $"SEBEP: {label}";
                if (enemyAlive && !string.IsNullOrEmpty(enemyLabel)) text += $" · {enemyLabel}";
                Color? identity = enemyAlive ? DevPanel.TeamColor(enemy) : (Color?)null;
                Label(p, text, color, true, identity);
            }
        }

        static void DrawRoute(Camera cam, BotContext ctx, Vector3 goal)
        {
            Vector3 a = ctx.Self.transform.position + Vector3.up * 0.3f, b = goal + Vector3.up * 0.3f;
            const int dashes = 24;
            for (int i = 0; i < dashes; i += 2)
                if (ToScreen(cam, Vector3.Lerp(a, b, i / (float)dashes), out var s) && ToScreen(cam, Vector3.Lerp(a, b, (i + 1) / (float)dashes), out var e))
                    Line(s, e, RouteColor);
            if (ToScreen(cam, b + Vector3.up * 0.8f, out var p)) Label(p, "HEDEF", RouteColor);
        }

        static void DrawSight(Camera cam, BotContext ctx)
        {
            DrawFan(cam, ctx);
            foreach (var e in ctx.VisibleEnemies)
            {
                if (e == null || !e.Alive || !ToScreen(cam, e.transform.position + Vector3.up * 2.3f, out var p)) continue;
                Label(p, "GÖRDÜ", SeenColor);
                if (ToScreen(cam, e.Eye, out var q)) Line(p, q, SeenColor);
            }
        }

        static void DrawMemory(Camera cam, BotContext ctx)
        {
            float now = Time.time;
            foreach (var card in ctx.Memory.Cards)
            {
                float conf = card.Confidence(now, ctx.Settings.memoryFadeTime);
                float radius = card.Radius(now, ctx.Settings.memoryAreaGrowth);
                Color col = SourceColor(card.Source);
                col.a = Mathf.Lerp(0.35f, 1f, conf);
                Vector3 ground = card.Position;
                bool prev = false;
                Vector2 last = default;
                for (int i = 0; i <= CircleSegments; i++)
                {
                    float a = i * Mathf.PI * 2f / CircleSegments;
                    bool ok = ToScreen(cam, ground + new Vector3(Mathf.Cos(a) * radius, 0.1f, Mathf.Sin(a) * radius), out var s);
                    if (ok && prev) Line(last, s, col);
                    last = s;
                    prev = ok;
                }
                if (ToScreen(cam, ground + Vector3.up * 0.5f, out var c))
                    Label(c, $"{SourceLabel(card.Source)} %{Mathf.RoundToInt(conf * 100f)}", col);
            }
        }

        static void DrawFan(Camera cam, BotContext ctx)
        {
            Vector3 eye = ctx.Self.Eye;
            float half = ctx.Settings.viewAngle * 0.5f, range = ctx.SightRange;
            Vector3 fwd = ctx.Self.transform.forward;
            fwd.y = 0f;
            fwd.Normalize();
            bool prev = false;
            Vector2 last = default;
            for (int i = 0; i < FanRays; i++)
            {
                Vector3 dir = Quaternion.Euler(0f, Mathf.Lerp(-half, half, i / (FanRays - 1f)), 0f) * fwd;
                Vector3 end = Physics.Raycast(eye, dir, out var hit, range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? hit.point : eye + dir * range;
                bool ok = ToScreen(cam, end, out var s);
                if (ok && ToScreen(cam, eye, out var o) && (i == 0 || i == FanRays - 1)) Line(o, s, FanColor);
                if (ok && prev) Line(last, s, FanColor);
                last = s;
                prev = ok;
            }
        }

        internal static bool ToScreen(Camera cam, Vector3 world, out Vector2 screen)
        {
            Vector3 p = cam.WorldToScreenPoint(world);
            screen = new Vector2(p.x, Screen.height - p.y);
            return p.z > 0.1f;
        }

        static void Line(Vector2 a, Vector2 b, Color c, float width = 2f)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 0.5f || len > 4000f) return;
            Matrix4x4 m = GUI.matrix;
            Color old = GUI.color;
            GUI.color = c;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            GUI.DrawTexture(new Rect(a.x, a.y - width * 0.5f, len, width), Texture2D.whiteTexture);
            GUI.matrix = m;
            GUI.color = old;
        }

        /// <summary>Yazıyı koyu yarı-saydam kutu ve renkli sol şerit içinde, noktanın üstüne ortalayarak çizer.</summary>
        internal static void Label(Vector2 p, string text, Color accent, bool border = false, Color? identity = null)
        {
            Vector2 size = Style.CalcSize(new GUIContent(text));
            float w = size.x + 14f, h = size.y + 6f;
            var r = new Rect(p.x - w * 0.5f, p.y - h * 0.5f, w, h);
            Color old = GUI.color;
            GUI.color = new Color(15f / 255f, 18f / 255f, 24f / 255f, 0.85f);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            accent.a = 1f;
            GUI.color = accent;
            GUI.DrawTexture(new Rect(r.x, r.y, 3f, h), Texture2D.whiteTexture);
            if (border)
            {
                GUI.DrawTexture(new Rect(r.x, r.y, w, 2f), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(r.x, r.yMax - 2f, w, 2f), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(r.xMax - 2f, r.y, 2f, h), Texture2D.whiteTexture);
            }
            if (identity.HasValue)
            {
                GUI.color = identity.Value;
                GUI.DrawTexture(new Rect(r.x + 3f, r.y + 2f, 2f, h - 4f), Texture2D.whiteTexture);
            }
            GUI.color = Color.white;
            GUI.Label(new Rect(r.x + 7f, r.y + 3f, w - 8f, size.y), text, Style);
            GUI.color = old;
        }

        static GUIStyle style;
        static GUIStyle Style => style ??= new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.UpperLeft, fontStyle = FontStyle.Bold, fontSize = 11, wordWrap = false,
            padding = new RectOffset(0, 0, 0, 0), normal = { textColor = Color.white },
        };

        static string SourceLabel(SenseKind k) => k switch
        {
            SenseKind.Sight => "GÖRME",
            SenseKind.Hearing => "SES",
            SenseKind.Hit => "VURULMA",
            SenseKind.NearMiss => "MERMİ",
            _ => "TAKIM",
        };

        static Color SourceColor(SenseKind k) => k switch
        {
            SenseKind.Sight => Color.green,
            SenseKind.Hearing => new Color(1f, 0.6f, 0.1f),
            SenseKind.Hit => Color.red,
            SenseKind.NearMiss => Color.magenta,
            _ => new Color(0.4f, 0.6f, 1f),
        };
    }
}
