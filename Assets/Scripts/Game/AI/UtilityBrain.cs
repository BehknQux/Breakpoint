using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Her botun karar veren yapay zekâ beyni: çevreyi BotSenses ile tarar, uygun BotAction adaylarını puanlayıp en iyisini seçer ve çalıştırır.
    /// MatchManager botu oluştururken bu bileşeni ekler ve Init ile bağlar; hareketi her kare BotMover.Tick üzerinden sürdürür.
    /// </summary>
    public sealed class UtilityBrain : MonoBehaviour
    {
        /// <summary>Botun şu an yürüttüğü eylemin adı; yalnızca Unity Inspector'da çalışma anını izlemek için tutulur.</summary>
        [Header("Runtime (read only)")]
        [SerializeField] string currentAction;

        /// <summary>Bu bota ait hafıza ve çalışma tahtası; algı ve eylemler tüm ortak verileri buradan paylaşır.</summary>
        public BotContext Context { get; private set; }
        /// <summary>Botun o an aktif olarak çalıştırdığı eylem varlığı; durmuş veya ölü durumdayken null olur.</summary>
        public BotAction Current { get; private set; }

        /// <summary>Botun kişilik profili; geliştirici paneli botları buna göre süzer.</summary>
        public BotProfile Profile => profile;
        /// <summary>Botun gerçek beceri değeri (0-1); sadece geliştirici paneli içindir, telemetriye gitmez.</summary>
        public float Skill => aim != null ? aim.Skill : 0f;
        /// <summary>Bota verilen hile; hilesizse null.</summary>
        public Cheat Cheat { get; private set; }

        /// <summary>Botun her karar anında puanlayıp aralarından seçim yapacağı tüm olası eylemler.</summary>
        BotAction[] actions;
        /// <summary>Botun hangi eylemlere ne kadar yatkın olduğunu ve karar gürültüsünü belirleyen kişilik profili.</summary>
        BotProfile profile;
        /// <summary>Karar gürültüsü, nişan sapması ve görev noktası seçimleri için bu bota özel ayrılan rastgele sayı üreteci.</summary>
        System.Random rng;
        /// <summary>Botun A* yol takibi ve yan kayma hareketlerini yürüten yardımcı sınıf.</summary>
        BotMover mover;
        /// <summary>Botun dönme, nişan alma ve ateş etme davranışlarını yöneten yardımcı sınıf.</summary>
        BotAim aim;
        /// <summary>Botun görüş alanındaki rakipleri periyodik olarak tarayan algı sistemi.</summary>
        BotSenses senses;

        /// <summary>Bir sonraki rutin karar değerlendirmesinin yapılacağı oyun zamanı.</summary>
        float nextDecide;
        /// <summary>Önceki karede görünür bir hedef olup olmadığını tutar; hedef durumu değişince beklemeden yeni karar alınmasını tetikler.</summary>
        bool hadTarget;

        /// <summary>MatchManager tarafından bot oluşturulduğunda çağrılır; tohumla RNG kurup BotMover, BotAim, BotContext ve BotSenses bileşenlerini oluşturur.</summary>
        public void Init(
            Character character,
            MatchManager match,
            ArenaGrid grid,
            GameSettings settings,
            BotAction[] actions,
            BotProfile profile,
            Cheat cheat,
            float skill,
            int seed)
        {
            this.actions = actions;
            this.profile = profile;
            Cheat = cheat;
            rng = new System.Random(seed);
            mover = new BotMover(character, grid, cheat);
            aim = new BotAim(character, settings, cheat, skill, rng);
            Context = new BotContext(character, match, settings, grid, mover, aim, rng);
            senses = new BotSenses(Context);
        }

        /// <summary>Her kare algıyı günceller, karar zamanı geldiğinde veya hedef durumu değiştiğinde yeni eylem seçer ve aktif eylemle hareketi yürütür. Bot öldüyse ya da maç durduysa mevcut eylemi sonlandırıp hafızayı temizler.</summary>
        void Update()
        {
            if (Context == null) return;
            if (!Context.Self.Alive || !Context.Match.Running)
            {
                if (Current != null)
                {
                    Current.Exit(Context);
                    Current = null;
                    currentAction = "";
                }
                Context.ClearMemory();
                mover.Stop();
                hadTarget = false;
                return;
            }

            float now = Time.time, dt = Time.deltaTime;
            senses.Sense(now);

            // Re-evaluate immediately on target state change so reaction time is not masked by decideInterval.
            bool hasTarget = Context.HasTarget;
            if (now >= nextDecide || Current == null || !Current.CanRun(Context) || hasTarget != hadTarget)
                Decide(now);
            hadTarget = hasTarget;

            Current?.Tick(Context, dt);
            mover.Tick(dt);
        }

        /// <summary>Çalışabilir tüm eylemlerin puanını eylem ağırlığı, profil ağırlığı, mevcut eylem bonusu ve rastgele gürültüyle hesaplayıp en yüksek puanlıyı seçer. Seçim değiştiyse eski eylemin Exit, yenisinin Enter metodunu çağırır.</summary>
        void Decide(float now)
        {
            nextDecide = now + Context.Settings.decideInterval;
            BotAction best = null;
            float bestScore = float.NegativeInfinity;
            float bonus = Context.Settings.currentBonus;
            float noiseScale = profile.noise;

            for (int i = 0; i < actions.Length; i++)
            {
                BotAction a = actions[i];
                if (a == null || !a.CanRun(Context)) continue;
                float product = a.Product(Context);
                if (product <= 0f) continue;
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0) * noiseScale;
                float score = BotAction.FinalScore(product, a.Weight * profile.WeightOf(a), a == Current, bonus, noise);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = a;
                }
            }

            if (best != Current)
            {
                Current?.Exit(Context);
                Current = best;
                currentAction = Current != null ? Current.name : "";
                Current?.Enter(Context);
            }
        }
    }
}
