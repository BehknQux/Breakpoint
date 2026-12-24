using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Siper döngüsünün aşaması: dışarıda ateş, sipere dönüş, siperde bekleme, yeniden çıkış.</summary>
    public enum PeekPhase { None, Out, Back, In, Go }

    /// <summary>
    /// Tek bir botun hafızası ve çalışma tahtası (blackboard); paylaşılan paket nesneleri yerine bota özel tüm veriler burada tutulur.
    /// UtilityBrain bunu oluşturur; BotSenses algı sonuçlarını buraya yazar, Inputs ve eylemler buradan okuyup günceller.
    /// </summary>
    // Per-bot blackboard and memory; actions read and write this instead of storing state on shared assets.
    public sealed class BotContext
    {
        /// <summary>Bu hafızanın ait olduğu bot karakteri.</summary>
        public readonly Character Self;
        /// <summary>Maçın sürüp sürmediğini ve diğer karakterleri öğrenmek için kullanılan MatchManager referansı.</summary>
        public readonly MatchManager Match;
        /// <summary>Menzil, can ve hafıza süresi gibi maç ayarlarını sağlayan GameSettings varlığı.</summary>
        public readonly GameSettings Settings;
        /// <summary>Yol bulma, siper arama ve rastgele görev noktası seçimi için kullanılan harita ızgarası.</summary>
        public readonly ArenaGrid Grid;
        /// <summary>Eylemlerin botu yürütmek veya durdurmak için çağırdığı hareket yardımcısı.</summary>
        public readonly BotMover Mover;
        /// <summary>Eylemlerin nişan alma, bakma ve ateş etme komutlarını ilettiği nişan yardımcısı.</summary>
        public readonly BotAim Aim;
        /// <summary>Görev noktası ve yan kayma süresi gibi kararlarda kullanılan bota özel rastgele sayı üreteci.</summary>
        public readonly System.Random Rng;
        /// <summary>Düşman kartları (GDD 8.3.3); bütün duyular buraya yazar.</summary>
        public readonly BotMemory Memory;
        /// <summary>Son görüş taramasında hesaplanan tehdit ve takım dengesi özetleri.</summary>
        public readonly BotSummary Summary = new BotSummary();
        /// <summary>"Düşmana git" paketinin peşinde olduğu düşman ve yürüdüğü nokta; her haberde sıçramasın diye tutulur.</summary>
        public Character ChaseEnemy;
        public Vector3 ChaseSpot;
        /// <summary>Son taramada fark edilmiş, görünür ve hedef olabilecek düşmanlar.</summary>
        public readonly List<Character> VisibleEnemies = new List<Character>();
        /// <summary>Son taramada görünür düşmanların görünen kısmı (1 tam, 0.6 yarım); fark edilmemişler de dahil.</summary>
        public readonly Dictionary<Character, float> VisibleParts = new Dictionary<Character, float>();
        /// <summary>Botun kişiliği (beceri, amaç, yöntem); paketler ve beyin okur.</summary>
        public BotPersonality Personality;
        /// <summary>Şu an çalışan paket; beyin yazar.</summary>
        public BotPackage Package;
        /// <summary>Ateş edilecek kimse yokken bakılacak yer; paket her kare yazar, BotHands uygular. Null ise yürüdüğü yöne bakar.</summary>
        public Vector3? LookPoint;
        /// <summary>Paketin bu karedeki niyeti; her kare paket Tick öncesi sıfırlanır.</summary>
        public BotIntent Intent;
        /// <summary>Bota en son ateş eden (vuran ya da mermisi yakından geçen) düşman ve zamanı; "sadece tehdit" ateş kuralı içindir.</summary>
        public Character LastAttacker;
        public float LastAttackedAt;
        /// <summary>Son 4 saniyede görülen, vuran ya da mermisi yakından geçen düşmanlar; her düşman için tek kayıt.</summary>
        public readonly List<(Character Enemy, Vector3 Position, float At)> Threats =
            new List<(Character Enemy, Vector3 Position, float At)>();
        const float ThreatSeconds = 4f;

        /// <summary>Düşmanın tehdit kaydını ekler ya da yeniler; diğer düşmanların kaydı korunur.</summary>
        public void NoteThreat(Character enemy, Vector3 position, float now)
        {
            PruneThreats(now);
            for (int i = 0; i < Threats.Count; i++)
            {
                if (Threats[i].Enemy != enemy) continue;
                Threats[i] = (enemy, position, now);
                return;
            }
            Threats.Add((enemy, position, now));
        }

        /// <summary>Süresi dolan ve ölen tehditleri atar.</summary>
        public void PruneThreats(float now)
        {
            for (int i = Threats.Count - 1; i >= 0; i--)
            {
                var t = Threats[i];
                if (t.Enemy == null || !t.Enemy.Alive || now - t.At > ThreatSeconds)
                    Threats.RemoveAt(i);
            }
        }

        /// <summary>Saldır paketinin siperden çık-vur-gir döngüsü; None ise döngü yok.</summary>
        public PeekPhase Peek;
        public Character PeekEnemy;
        public Vector3 PeekSpot, PeekCover, PeekLook;
        public float PeekPhaseUntil, PeekExpires, PeekLastFireTime;
        public int PeekShots;
        public bool PeekSawTarget;

        /// <summary>Botun şu an izlediği öncelik; dikkat süzgecinin duyma eşiği buna bakar. Faz 3'e kadar eski eylemden türetilir.</summary>
        public Priority Priority = Priority.Objective;

        /// <summary>Botun fark ettiği görünür rakiplerin en yakını; böyle bir rakip yoksa null olur.</summary>
        public Character Target;
        /// <summary>Mevcut hedefin ilk kez görüldüğü oyun zamanı; BotAim tepki süresini buradan ölçer.</summary>
        public float SeenSince;
        /// <summary>En güvenilir düşman kartının konumu; ChaseAction ve FleeAction burayı tehdit noktası olarak kullanır.</summary>
        public Vector3? LastSeenPosition;
        /// <summary>En güvenilir düşman kartının güncellenme anı; hafızanın yaşını ölçmek için tutulur.</summary>
        public float LastSeenTime;
        /// <summary>DoObjectiveAction'ın şu an yürümeye çalıştığı görev noktası.</summary>
        public Vector3? ObjectivePoint;
        /// <summary>FleeAction'ın tehditten saklanmak için seçtiği siper noktası.</summary>
        public Vector3? HidePoint;
        /// <summary>FleeAction'ın bir sonraki saklanma noktası kontrolünü yapacağı en erken oyun zamanı.</summary>
        public float NextHideSearch;
        /// <summary>AttackAction sırasında botun hedefe göre hangi yana kaydığını belirler (1 sağ, -1 sol).</summary>
        public float StrafeSide = 1f; // 1 or -1
        /// <summary>Mevcut yan kayma yönünün değiştirileceği oyun zamanı.</summary>
        public float StrafeUntil;

        /// <summary>Botun şu an canlı ve görünür bir hedefe kilitli olup olmadığını bildirir.</summary>
        public bool HasTarget => Target != null && Target.Alive;
        /// <summary>Hafızada takip edilecek veya kaçılacak bir rakip konumu bulunup bulunmadığını bildirir.</summary>
        public bool HasLastSeen => LastSeenPosition.HasValue;
        /// <summary>Botun anlık can değerini Character üzerinden okur.</summary>
        public float Health => Self.Health;
        /// <summary>Botun ulaşabileceği en yüksek can değerini ayarlardan okur.</summary>
        public float MaxHealth => Settings.maxHealth;
        /// <summary>Görünür hedef varsa ona olan uzaklığı, yoksa silah menzilini döndürerek uzaklık girişinin güvenli hesaplanmasını sağlar.</summary>
        public float TargetDistance => HasTarget ? Vector3.Distance(Self.transform.position, Target.transform.position) : Range;
        /// <summary>Silahın maksimum menzilini ayarlardan okur.</summary>
        public float Range => Settings.range;
        /// <summary>Botların düşmanları görebildiği en uzak mesafeyi ayarlardan okur.</summary>
        public float SightRange => Settings.sightRange > 0f ? Settings.sightRange : Range;
        /// <summary>En güvenilir kartın güncellenmesinden beri geçen süreyi döndürür; rakip konumu yoksa 999 saniye kabul eder.</summary>
        public float TimeSinceSeen => HasLastSeen ? Time.time - LastSeenTime : 999f;

        /// <summary>Botun servis referanslarını toplar ve düşman hafızasını maçın ayarlarıyla kurar.</summary>
        public BotContext(
            Character self,
            MatchManager match,
            GameSettings settings,
            ArenaGrid grid,
            BotMover mover,
            BotAim aim,
            System.Random rng)
        {
            Self = self;
            Match = match;
            Settings = settings;
            Grid = grid;
            Mover = mover;
            Aim = aim;
            Rng = rng;
            // Bota özel düşman hafızasını kur
            Memory = new BotMemory(settings);
        }

        /// <summary>Bot öldüğünde veya maç bittiğinde algı hafızasını, özetleri ve eylem verilerini sıfırlar.</summary>
        public void ClearMemory()
        {
            // Düşman kartlarını, görüş özetlerini ve son hedefi unut
            Memory.Clear();
            VisibleEnemies.Clear();
            VisibleParts.Clear();
            Package = null;
            LookPoint = null;
            Intent = default;
            LastAttacker = null;
            ChaseEnemy = null;
            Threats.Clear();
            Peek = PeekPhase.None;
            PeekEnemy = null;
            Summary.Clear(Range);
            Target = null;
            SeenSince = 0f;
            LastSeenPosition = null;
            LastSeenTime = 0f;
            // Önceki görev, siper ve yan kayma verilerini sıfırla
            ObjectivePoint = null;
            HidePoint = null;
            NextHideSearch = 0f;
            StrafeSide = 1f;
            StrafeUntil = 0f;
        }
    }
}
