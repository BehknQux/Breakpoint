namespace Breakpoint.Game
{
    /// <summary>Botun beceri seviyesi; beceri sayısı bu seviyenin aralığından çekilir (GDD 8.3.10).</summary>
    public enum SkillTier { Novice, Mid, Pro }

    /// <summary>Botun amacı: neye oynadığı. Öncelik ağırlıklarını belirler.</summary>
    public enum Goal { Aggressive, Cautious, Collector }

    /// <summary>Botun yöntemi: nasıl oynadığı. Paketlerin nasıl yapıldığını belirler.</summary>
    public enum Method { Straight, Ambusher, Shadow, HitAndRun }

    /// <summary>
    /// Botun kişiliği: beceri seviyesi ve sayısı, amaç, yöntem. MatchManager bot doğarken bir kez çeker.
    /// Cevap anahtarıdır (GDD 9): telemetriye asla gitmez.
    /// </summary>
    public sealed class BotPersonality
    {
        /// <summary>Beceri seviyesi (acemi, orta, pro).</summary>
        public SkillTier Tier { get; }
        /// <summary>Seviye aralığından çekilen beceri sayısı (0-1).</summary>
        public float Skill { get; }
        /// <summary>Botun amacı.</summary>
        public Goal Goal { get; }
        /// <summary>Botun yöntemi.</summary>
        public Method Method { get; }

        /// <summary>Heves (0-1); 1 iken diğer üç eksenin davranışa etkisi yoktur.</summary>
        public float Motivation { get; } = 1f;
        /// <summary>Sabır (0-1); heves düşükken hedefte ve pakette kalma direncini belirler.</summary>
        public float Patience { get; } = 0.5f;
        /// <summary>Odak (0-1); heves düşükken tepki ve nişanın ne kadar bozulacağını belirler.</summary>
        public float Focus { get; } = 0.5f;
        /// <summary>Rekabetçilik (0-1); heves düşükken geride olmaya verilen tepkiyi belirler.</summary>
        public float Competitiveness { get; } = 0.5f;

        /// <summary>Verilen değerlerle kişilik kurar.</summary>
        public BotPersonality(SkillTier tier, float skill, Goal goal, Method method)
        {
            Tier = tier; Skill = skill; Goal = goal; Method = method;
        }

        /// <summary>Heves ve üç kişilik ekseniyle birlikte kişilik kurar; dört değer 0-1 aralığına kırpılır.</summary>
        public BotPersonality(SkillTier tier, float skill, Goal goal, Method method,
            float motivation, float patience, float focus, float competitiveness)
            : this(tier, skill, goal, method)
        {
            Motivation = UnityEngine.Mathf.Clamp01(motivation);
            Patience = UnityEngine.Mathf.Clamp01(patience);
            Focus = UnityEngine.Mathf.Clamp01(focus);
            Competitiveness = UnityEngine.Mathf.Clamp01(competitiveness);
        }

        /// <summary>Önce seviyeyi ayardaki oranlarla seçer, sonra o seviyenin aralığında beceri sayısı çeker; amaç ve yöntem eşit olasılıkla seçilir.</summary>
        public static BotPersonality Roll(System.Random rng, GameSettings s)
        {
            double r = rng.NextDouble();
            SkillTier tier = r < s.tierNoviceShare ? SkillTier.Novice
                : r < 1.0 - s.tierProShare ? SkillTier.Mid
                : SkillTier.Pro;
            (float lo, float hi) = tier switch
            {
                SkillTier.Novice => (0f, 0.3f),
                SkillTier.Mid => (0.3f, 0.7f),
                _ => (0.7f, 1f),
            };
            float skill = lo + (float)rng.NextDouble() * (hi - lo);
            var goal = (Goal)rng.Next(3);
            var method = (Method)rng.Next(4);
            return new BotPersonality(tier, skill, goal, method);
        }

        /// <summary>Bot başı yazısı ve geliştirici paneli için Türkçe kısa etiket, ör. "Pro 0.82 · Temkinli · Pusucu".</summary>
        public string Label => $"{TierLabel(Tier)} {Skill:0.00} · {GoalLabel(Goal)}" +
            (BotPackages.MethodsEnabled ? $" · {MethodLabel(Method)}" : ""); // yöntemler kapalıyken gösterme

        /// <summary>Seviyenin Türkçe adı.</summary>
        public static string TierLabel(SkillTier t) => t switch
        {
            SkillTier.Novice => "Acemi",
            SkillTier.Mid => "Orta",
            _ => "Pro",
        };

        /// <summary>Amacın Türkçe adı.</summary>
        public static string GoalLabel(Goal g) => g switch
        {
            Goal.Aggressive => "Saldırgan",
            Goal.Cautious => "Temkinli",
            _ => "Toplayıcı",
        };

        /// <summary>Yöntemin Türkçe adı.</summary>
        public static string MethodLabel(Method m) => m switch
        {
            Method.Straight => "Dümdüz",
            Method.Ambusher => "Pusucu",
            Method.Shadow => "Gölge",
            _ => "Vur-kaç",
        };
    }
}
