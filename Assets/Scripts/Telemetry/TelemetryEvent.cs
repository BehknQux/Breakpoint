using System;

namespace Breakpoint.Telemetry
{
    // Field names intentionally use snake_case: they are serialized as-is by JsonUtility
    // and must match the event schema consumed by Spark (GDD section 10).
    // Ground-truth values (skill, is_cheater, motivation...) must NEVER appear here (GDD section 9).

    /// <summary>
    /// Kafka'ya gönderilen tüm telemetri olaylarının ortak şema başlığını taşıyan taban sınıf; JsonUtility ile doğrudan snake_case JSON'a çevrilir.
    /// TelemetryService.Emit bu türdeki nesneleri TelemetryClient üzerinden gönderir; beceri veya hile gibi gizli gerçek değerler buraya asla konmaz.
    /// </summary>
    [Serializable]
    public class TelemetryEvent
    {
        /// <summary>Telemetri olay şemasının güncel sürüm numarası (şu an 2).</summary>
        public const int CurrentSchemaVersion = 2;

        /// <summary>Her olayı tekil olarak tanımlayan ve kurucuda otomatik üretilen GUID kimliği.</summary>
        public string event_id;
        /// <summary>Olayın türünü belirten metin etiketi (EventTypes sabitlerinden biri).</summary>
        public string event_type;
        /// <summary>Olayı tüketen Spark tarafının şema uyumluluğunu anlaması için kullanılan sürüm numarası.</summary>
        public int schema_version = CurrentSchemaVersion;
        /// <summary>Olayın hangi maça ait olduğunu belirtir; Kafka bölümleme anahtarı olarak da kullanılır.</summary>
        public string match_id;
        /// <summary>Oyuncunun veya botun ilgili oturumunu tanımlayan kimlik.</summary>
        public string session_id;
        /// <summary>Olayı üreten botun veya oyuncunun tekil kimliği.</summary>
        public string player_id;
        /// <summary>Oyuncunun ait olduğu takım numarası.</summary>
        public int team_id;
        /// <summary>Olayın gerçekleştiği saniye cinsinden simülasyon zamanı.</summary>
        public double sim_time;
        /// <summary>Maçın ait olduğu dünya kimliği; TelemetryService.Emit damgalar.</summary>
        public string world_id;
        /// <summary>Maçın oynandığı simülasyon günü; TelemetryService.Emit damgalar.</summary>
        public int sim_day;

        /// <summary>Alt sınıflar tarafından çağrılır; olaya benzersiz bir event_id üretir ve event_type alanını atar.</summary>
        protected TelemetryEvent(string eventType)
        {
            event_id = Guid.NewGuid().ToString();
            event_type = eventType;
        }
    }

    /// <summary>
    /// Bir botun belirli aralıklarla gönderilen konum, yön, hız ve can anlık görüntüsünü taşıyan telemetri olayı.
    /// TelemetryTestEmitter gibi bileşenler bu nesneyi oluşturup TelemetryService.Emit ile Kafka'ya iletir.
    /// </summary>
    // E1 - sent periodically per bot
    [Serializable]
    public class PositionEvent : TelemetryEvent
    {
        /// <summary>Botun arenadaki yatay X koordinatı.</summary>
        public float x;
        /// <summary>Botun üstten görünüm 2B haritadaki Y koordinatı (Unity dünyasında Z ekseni).</summary>
        public float y;
        /// <summary>Botun derece cinsinden baktığı yatay yön açısı.</summary>
        public float yaw;
        /// <summary>Botun ölçüm aralığındaki hareket hızı (metre/saniye).</summary>
        public float speed;
        /// <summary>Botun bu olay anındaki can puanı.</summary>
        public float health;

        /// <summary>Olay türünü otomatik olarak EventTypes.Position değerine ayarlayarak yeni bir konum olayı oluşturur.</summary>
        public PositionEvent() : base(EventTypes.Position) { }
    }

    /// <summary>E2: Bir botun yeni bir rakibi görüş alanına aldığı an.</summary>
    [Serializable]
    public class TargetSpottedEvent : TelemetryEvent
    {
        public string target_id;
        public float distance;
        public TargetSpottedEvent() : base(EventTypes.TargetSpotted) { }
    }

    /// <summary>E3: Her atış. turn_angle_200ms, atıştan önceki 200 ms'de namlunun kaç derece döndüğüdür (aimbot izi).</summary>
    [Serializable]
    public class ShotEvent : TelemetryEvent
    {
        public string weapon;
        public float x, y, yaw;
        public float turn_angle_200ms;
        public string target_id;
        public float distance;
        public bool hit;
        public ShotEvent() : base(EventTypes.Shot) { }
    }

    /// <summary>E4: Her isabet; hasarı alan oyuncu adına gönderilir.</summary>
    [Serializable]
    public class DamageEvent : TelemetryEvent
    {
        public string attacker_id;
        public string target_id;
        public float amount;
        public string weapon;
        public DamageEvent() : base(EventTypes.Damage) { }
    }

    /// <summary>E5: Her ölüm; ölen oyuncu adına gönderilir.</summary>
    [Serializable]
    public class DeathEvent : TelemetryEvent
    {
        public string killer_id;
        public string victim_id;
        public string weapon;
        public float x, y;
        public DeathEvent() : base(EventTypes.Death) { }
    }

    /// <summary>E6: Yeniden doğuş (maç başındaki ilk doğuş dahil).</summary>
    [Serializable]
    public class RespawnEvent : TelemetryEvent
    {
        public float x, y;
        public RespawnEvent() : base(EventTypes.Respawn) { }
    }

    /// <summary>Bir çekirdeğin alındığını, düştüğünü veya kuleye yatırıldığını kaydeder.</summary>
    [Serializable]
    public class CoreEvent : TelemetryEvent
    {
        /// <summary>Çekirdeğe ne olduğunu belirtir: picked, dropped veya deposited.</summary>
        public string action;
        /// <summary>Olayın ilgili olduğu çekirdeğin kimliği.</summary>
        public string core_id;
        /// <summary>Yeni bir çekirdek olayı oluşturur.</summary>
        public CoreEvent() : base(EventTypes.CoreEvent) { }
    }

    /// <summary>Bir kulenin çalındığını veya geri sayımının bittiğini kaydeder.</summary>
    [Serializable]
    public class TowerEvent : TelemetryEvent
    {
        /// <summary>Kuleye ne olduğunu belirtir: stolen veya cashed_out.</summary>
        public string action;
        /// <summary>Olayın ilgili olduğu kulenin kimliği.</summary>
        public string tower_id;
        /// <summary>Bu olayda kule sahibine verilen puan.</summary>
        public float points;
        /// <summary>Yeni bir kule olayı oluşturur.</summary>
        public TowerEvent() : base(EventTypes.TowerEvent) { }
    }

    /// <summary>E12: Maç başı. player_id boş, team_id -1: oyuncuya değil maça ait.</summary>
    [Serializable]
    public class MatchStartEvent : TelemetryEvent
    {
        public string map;
        public int teams;
        public string[] players;
        public string[] loadouts; // players ile aynı sırada
        public string ab_group;
        public MatchStartEvent() : base(EventTypes.MatchStart) { }
    }

    /// <summary>E13: Maç sonu. scores dizi indisi takım numarasıdır.</summary>
    [Serializable]
    public class MatchEndEvent : TelemetryEvent
    {
        public int winner_team;
        public int[] scores;
        public float duration;
        public MatchEndEvent() : base(EventTypes.MatchEnd) { }
    }

    /// <summary>
    /// Telemetri olaylarının event_type alanında kullanılan standart metin sabitlerini tek yerde toplar.
    /// PositionEvent ve gelecekteki diğer TelemetryEvent alt sınıfları yazım hatasını önlemek için buradaki sabitleri kullanır.
    /// </summary>
    public static class EventTypes
    {
        /// <summary>Periyodik bot konum ve durum güncellemesi olayı.</summary>
        public const string Position = "position";
        /// <summary>Bir botun yeni bir rakibi görüş alanına aldığı anı işaretleyen olay.</summary>
        public const string TargetSpotted = "target_spotted";
        /// <summary>Silahla ateş edildiğini bildiren olay.</summary>
        public const string Shot = "shot";
        /// <summary>Bir karakterin hasar aldığını bildiren olay.</summary>
        public const string Damage = "damage";
        /// <summary>Bir karakterin öldüğünü bildiren olay.</summary>
        public const string Death = "death";
        /// <summary>Ölen bir karakterin yeniden doğduğunu bildiren olay.</summary>
        public const string Respawn = "respawn";
        /// <summary>Arenadaki bir bloğun yıkıldığını bildiren olay.</summary>
        public const string BlockDestroyed = "block_destroyed";
        /// <summary>Arenaya yeni bir yapı/blok inşa edildiğini bildiren olay.</summary>
        public const string Build = "build";
        /// <summary>Takım çekirdeğiyle ilgili kritik durumu bildiren olay.</summary>
        public const string CoreEvent = "core_event";
        /// <summary>Kulelerle ilgili durumu bildiren olay.</summary>
        public const string TowerEvent = "tower_event";
        /// <summary>Özel bir yeteneğin kullanıldığını bildiren olay.</summary>
        public const string AbilityUsed = "ability_used";
        /// <summary>Maçın başladığını kaydeden olay.</summary>
        public const string MatchStart = "match_start";
        /// <summary>Maçın sona erdiğini kaydeden olay.</summary>
        public const string MatchEnd = "match_end";
        /// <summary>Bir oyuncu veya bot oturumunun başladığını kaydeden olay.</summary>
        public const string SessionStart = "session_start";
        /// <summary>Bir oyuncu veya bot oturumunun bittiğini kaydeden olay.</summary>
        public const string SessionEnd = "session_end";
        /// <summary>Bir oyuncunun maçtan kendi isteğiyle ayrıldığını kaydeden olay.</summary>
        public const string PlayerQuit = "player_quit";
        /// <summary>Bir oyuncunun maçtan atıldığını kaydeden olay.</summary>
        public const string PlayerKicked = "player_kicked";
    }
}
