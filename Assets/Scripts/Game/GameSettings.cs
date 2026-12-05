using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Maç, karakter, silah, algı, nişan ve yapay zekâ karar ayarlarını tek yerde toplayan ScriptableObject varlığı.
    /// MatchManager, Character, BotSenses, BotAim, UtilityBrain ve Inputs dengeleme değerlerini kod yerine buradan okur.
    /// </summary>
    // Tunable values live here, not in code (GDD section 14).
    [CreateAssetMenu(menuName = "Breakpoint/Game Settings")]
    public sealed class GameSettings : ScriptableObject
    {
        /// <summary>Bir maçın saniye cinsinden toplam süresi (varsayılan 600 saniye).</summary>
        [Header("Match")]
        public float matchDuration = 600f;
        /// <summary>Ölen bir botun yeniden doğmadan önce beklediği saniye süresi.</summary>
        public float respawnDelay = 3f;
        /// <summary>Arenadaki her takımda oluşturulacak bot sayısı.</summary>
        public int botsPerTeam = 3;
        /// <summary>Bot başına saniyede gönderilen konum olayı (E1) sayısı; hacmin ~%40'ı buradan gelir.</summary>
        [Min(0.1f)] public float positionEventsPerSecond = 5f;
        /// <summary>Maçın rastgeleliğini tekrarlanabilir kılan tohum değeri; 0 bırakılırsa her çalışmada rastgele seçilir.</summary>
        [Tooltip("0 = random every run")] public int seed;

        /// <summary>Maçta aynı anda bulunan kule sayısı.</summary>
        [Header("Objective (GDD 5.3)")]
        public int towerCount = 4;
        /// <summary>Maç başında haritaya düşen çekirdek sayısı.</summary>
        public int coreCount = 2;
        /// <summary>Bir çekirdeğin toplam puan değeri.</summary>
        public float coreValue = 1000f;
        /// <summary>Boş kuleye çekirdek yatırmak için gereken saniye.</summary>
        public float depositTime = 3f;
        /// <summary>Rakip kuleyi çalmak için gereken saniye.</summary>
        public float stealTime = 5f;
        /// <summary>Çekirdek yatırılınca başlayan geri sayımın süresi.</summary>
        public float cashoutTime = 60f;
        /// <summary>Süre dolunca kule sahibine giden pay; kalanı geri sayım boyunca akar.</summary>
        public float finalShare = 0.65f;
        /// <summary>Kuleye yatırma veya çalma yapılabilen yatay mesafe.</summary>
        public float towerRadius = 2f;
        /// <summary>Yerdeki çekirdeğin alınabildiği yatay mesafe.</summary>
        public float pickupRadius = 1f;
        /// <summary>Yeni görev noktalarının takım doğuşlarından ve kulelerden uzaklığı.</summary>
        public float minSpawnDistance = 8f;

        /// <summary>Her karakterin başlangıç ve maksimum can puanı.</summary>
        [Header("Character")]
        public float maxHealth = 100f;
        /// <summary>Karakterin temel yürüme hızı (metre/saniye).</summary>
        public float moveSpeed = 4.5f;

        /// <summary>İsabet eden her tüfek atışının hedeften düşürdüğü can miktarı.</summary>
        [Header("Weapon (Rifle, hitscan)")]
        public float damage = 20f;
        /// <summary>Hem silah atışlarının hem de bot görüşünün ulaştığı en uzak mesafe (metre).</summary>
        public float range = 25f;
        /// <summary>İki atış arasında geçmesi gereken en kısa süre (saniye).</summary>
        public float fireInterval = 0.25f;

        /// <summary>Botun önündeki toplam görüş konisi açısı (derece).</summary>
        [Header("Perception")]
        public float viewAngle = 120f;
        /// <summary>BotSenses'in rakipleri kaç saniyede bir yeniden tarayacağı.</summary>
        public float scanInterval = 0.1f;

        /// <summary>Beceri 0 (x) ile beceri 1 (y) arasındaki tepki süresi aralığı (saniye).</summary>
        [Header("Aim: x = skill 0, y = skill 1 (GDD 8.4)")]
        public Vector2 reactionTime = new Vector2(0.45f, 0.17f);
        /// <summary>Beceri 0 (x) ile beceri 1 (y) arasındaki saniyelik dönüş hızı aralığı (derece/saniye).</summary>
        public Vector2 turnSpeed = new Vector2(180f, 540f);
        /// <summary>Beceri 0 (x) ile beceri 1 (y) arasındaki atış sapma açısı aralığı (derece).</summary>
        public Vector2 aimErrorDeg = new Vector2(6f, 1.5f);

        /// <summary>Son hasardan sonra can yenilenmesinin başlaması için geçmesi gereken saniye süresi.</summary>
        [Header("Regeneration")]
        public float regenDelay = 5f;
        /// <summary>Can yenilenirken saniyede kazanılan can miktarı; 0 ise yenilenme kapalıdır.</summary>
        [Tooltip("Health per second, 0 = off")] public float regenRate = 0f;

        /// <summary>UtilityBrain'in rutin olarak kaç saniyede bir yeni eylem değerlendirmesi yapacağı.</summary>
        [Header("Decision")]
        public float decideInterval = 0.25f;
        /// <summary>Botun iki eylem arasında sürekli gidip gelmemesi için o an sürdürdüğü eyleme eklenen puan bonusu.</summary>
        public float currentBonus = 0.1f;
        /// <summary>Rakip gözden kaybolduktan sonra TimeSinceSeen girdisinin 1'e ulaşması için geçen referans hafıza süresi (saniye).</summary>
        public float memoryDuration = 8f;
    }
}
