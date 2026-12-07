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
        /// <summary>Botun kişiliği (beceri seviyesi, beceri sayısı, amaç ve yöntem); geliştirici paneli botları buna göre süzer.</summary>
        public BotPersonality Personality { get; private set; }
        /// <summary>Botun gerçek beceri değeri (0-1); sadece geliştirici paneli içindir, telemetriye gitmez.</summary>
        public float Skill => aim != null ? aim.Skill : 0f;
        /// <summary>Bota verilen hile; hilesizse null.</summary>
        public Cheat Cheat { get; private set; }
        /// <summary>Puanlanan tüm eylemler; LastScores ile aynı sırada. Bot başı yazısı içindir.</summary>
        public BotAction[] Actions => actions;
        /// <summary>Son karardaki eylem puanları (Actions ile aynı sırada); o an yapılamayan ya da uygun olmayan eylem NaN.</summary>
        public float[] LastScores { get; private set; }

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
        /// <summary>Ses, vurulma ve yakından geçen mermi olaylarını hafızaya yazan işitme sistemi.</summary>
        BotHearing hearing;
        /// <summary>Görülen düşmanları gecikmeli olarak takım arkadaşlarıyla paylaşan telsiz sistemi.</summary>
        BotTeamRadio radio;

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
            BotPersonality personality,
            int seed)
        {
            this.actions = actions;
            LastScores = new float[actions.Length];
            this.profile = profile;
            Personality = personality;
            Cheat = cheat;
            rng = new System.Random(seed);
            mover = new BotMover(character, grid, cheat);
            aim = new BotAim(character, settings, cheat, personality.Skill, rng);
            Context = new BotContext(character, match, settings, grid, mover, aim, rng);
            senses = new BotSenses(Context);
            hearing = new BotHearing(Context);
            radio = new BotTeamRadio(Context);
        }

        /// <summary>Her kare algıyı günceller, eylem seçer ve hareketi yürütür. Bot öldüyse ya da maç durduysa eylemi sonlandırıp hafızayı ve fark etme çubuklarını temizler.</summary>
        /// <akış>Botun bir karesi</akış>
        void Update()
        {
            if (Context == null) return;
            // akış soru: Öldü mü, maç bitti mi? | Ölü botun ya da biten maçın beyni çalışmaz
            if (!Context.Self.Alive || !Context.Match.Running)
            {
                // akış: Dur, hafızayı sil | Yaptığı işi bırakır, gördüğü düşmanı unutur, yürümeyi keser
                if (Current != null)
                {
                    Current.Exit(Context);
                    Current = null;
                    currentAction = "";
                }
                Context.ClearMemory();
                senses.Clear();
                mover.Stop();
                hadTarget = false;
                return;
            }

            float now = Time.time, dt = Time.deltaTime;
            // akış: Etrafına bak | Görünür rakipleri fark eder ve düşman hafızasını günceller
            senses.Sense(now);
            // akış: Takım telsizini işlet | Gecikmesi dolan düşman bilgilerini arkadaşlara iletir
            radio.Tick(now);

            // Re-evaluate immediately on target state change so reaction time is not masked by decideInterval.
            bool hasTarget = Context.HasTarget;
            // akış soru: Yeniden düşünme vakti mi? | Belirli aralıkla; ya da düşman görünüp kaybolunca, işi yapılamaz olunca hemen
            if (now >= nextDecide || Current == null || !Current.CanRun(Context) || hasTarget != hadTarget)
                // akış: Ne yapayım? | Saldır, kovala, kaç ve görev arasından en uygununu seçer
                Decide(now);
            hadTarget = hasTarget;

            // akış: Seçili işi yap | Saldır, kovala, kaç ya da görev: hangisi seçildiyse
            Current?.Tick(Context, dt);
            // akış: Yürü | Yoldaki bir sonraki noktaya doğru adım atar
            mover.Tick(dt);
        }

        /// <summary>Çalışabilir tüm eylemlerin puanını eylem ağırlığı, profil ağırlığı, mevcut eylem bonusu ve rastgele gürültüyle hesaplayıp en yüksek puanlıyı seçer. Seçim değiştiyse eski eylemin Exit, yenisinin Enter metodunu çağırır.</summary>
        /// <akış>Ne yapayım?</akış>
        void Decide(float now)
        {
            nextDecide = now + Context.Settings.decideInterval;
            BotAction best = null;
            float bestScore = float.NegativeInfinity;
            float bonus = Context.Settings.currentBonus;
            float noiseScale = profile.noise;

            // akış tekrar: Her seçenek için | Saldır, kovala, kaç ve görev sırayla puanlanır
            for (int i = 0; i < actions.Length; i++)
            {
                BotAction a = actions[i];
                LastScores[i] = float.NaN;
                // akış soru: Bu iş şu an yapılamaz mı? | Örneğin düşman görünmüyorsa saldırı yapılamaz
                if (a == null || !a.CanRun(Context)) continue;
                // akış: Puanını hesapla | Duruma uygunluk x kişilik ağırlığı + biraz rastgelelik; şu anki işe küçük bonus
                float product = a.Product(Context);
                // akış soru: Bu iş şu an hiç uygun değil mi? | Uygunluk sıfırsa elenir
                if (product <= 0f) continue;
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0) * noiseScale;
                float score = BotAction.FinalScore(product, a.Weight * profile.WeightOf(a), a == Current, bonus, noise);
                LastScores[i] = score;
                // akış soru: Şimdiye kadarki en yüksek puan mı?
                if (score > bestScore)
                {
                    // akış: En iyisi bu diye aklında tut
                    bestScore = score;
                    best = a;
                }
            }

            // akış soru: Seçim değişti mi?
            if (best != Current)
            {
                // akış: Eski işi bırak, yenisine başla | Bırakılan işin ve başlanan işin hazırlıkları burada yapılır
                Current?.Exit(Context);
                Current = best;
                currentAction = Current != null ? Current.name : "";
                Current?.Enter(Context);
            }
            // shortcut: eski 4 eylemden öncelik türetiliyor, Faz 3'te beyin çekirdeği gerçek önceliği seçince silinir
            Context.Priority = Current is FleeAction ? Priority.Survive
                : Current is AttackAction || Current is ChaseAction ? Priority.Fight
                : Priority.Objective;
        }

        /// <summary>Bot yok edildiğinde işitme ve takım telsizi olay aboneliklerini temizler.</summary>
        void OnDestroy()
        {
            hearing?.Dispose();
            radio?.Dispose();
        }
    }
}
