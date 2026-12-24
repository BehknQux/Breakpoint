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
        public float depositTime = 0f;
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
        /// <summary>Bakılan yöne dik (yana) giderken hız çarpanı; ileri 1, yana bu, geri backpedalSpeed (GDD 8.3.8).</summary>
        public float strafeSpeed = 0.85f;
        /// <summary>Bakılan yönün tersine (geri) giderken hız çarpanı.</summary>
        public float backpedalSpeed = 0.7f;

        /// <summary>İsabet eden her tüfek atışının hedeften düşürdüğü can miktarı.</summary>
        [Header("Weapon (Rifle, hitscan)")]
        public float damage = 10f;
        /// <summary>Silah atışlarının ulaştığı en uzak mesafe (metre).</summary>
        public float range = 45f;
        /// <summary>İki atış arasında geçmesi gereken en kısa süre (saniye, ~600 RPM tam otomatik).</summary>
        public float fireInterval = 0.1f;
        /// <summary>Vuruş bölgesine göre hasar çarpanları.</summary>
        public float headDamageMultiplier = 2f;
        public float torsoDamageMultiplier = 1f;
        public float limbDamageMultiplier = 0.75f;

        /// <summary>İlk mermilerin her birinin namluyu yukarı kaldırdığı açı (derece, ±%15 oynar).</summary>
        [Header("Recoil")]
        public float recoilPitch = 0.6f;
        /// <summary>Kaç mermi düz yukarı tırmandırır; sonrasında namlu sağa sola salınır.</summary>
        public int recoilClimbShots = 8;
        /// <summary>Tırmanış bittikten sonra her merminin eklediği açı ve bir taramada toplam tırmanışın üst sınırı (derece).</summary>
        public float recoilLatePitch = 0.1f;
        public float recoilMaxClimb = 6f;
        /// <summary>Uzun taramada sağa sola salınımın genliği (derece).</summary>
        public float recoilYaw = 1.6f;
        /// <summary>Sürekli ateşte her atışın dağılıma eklediği ve dağılımın ulaşabileceği en yüksek açı (derece).</summary>
        public float spreadPerShot = 0.16f;
        public float spreadMax = 2.5f;
        /// <summary>Tetik bırakılınca tepme ve dağılımın toparlanma hızı (derece/saniye).</summary>
        public float recoilRecovery = 20f;
        /// <summary>Beceri 0 (x) / 1 (y): dikey tepmenin ne kadarını bastırdığı (0-1).</summary>
        public Vector2 recoilControl = new Vector2(0.6f, 0.95f);
        /// <summary>Beceri 0 (x) / 1 (y): taramaya başladıktan kaç saniye sonra aşağı çekmeye başladığı.</summary>
        public Vector2 recoilDelay = new Vector2(0.3f, 0.12f);

        /// <summary>Botun önündeki toplam görüş konisi açısı (derece).</summary>
        [Header("Perception")]
        /// <summary>Botların düşmanları görebildiği en uzak mesafe (metre).</summary>
        public float sightRange = 55f;
        public float viewAngle = 80f; // matches the bot camera's horizontal view (GDD 8.3.1)
        /// <summary>BotSenses'in rakipleri kaç saniyede bir yeniden tarayacağı.</summary>
        public float scanInterval = 0.1f;
        /// <summary>Fark etme çubuğunun taban dolum hızı (saniyede); diğer çarpanlarla çarpılır (GDD 8.3.1).</summary>
        public float noticeBaseRate = 5f;
        /// <summary>Düşman görüşten çıkınca fark etme çubuğunun saniyede boşalma miktarı.</summary>
        public float noticeDecayRate = 0.5f;
        /// <summary>Kart eminliğinin solma süresi: eminlik = başlangıç × e^(−t / bu).</summary>
        public float memoryFadeTime = 5f;
        /// <summary>Kartın olası alan yarıçapının saniyede büyüme miktarı (metre).</summary>
        public float memoryAreaGrowth = 2.5f;
        /// <summary>Eminlik bunun altına düşünce kart unutulur.</summary>
        public float memoryForgetBelow = 0.15f;

        /// <summary>Seslerin duyulabildiği en uzak mesafe (metre): ateş, adım, kanal.</summary>
        [Header("Hearing (GDD 8.3.1-2)")]
        public float gunfireRange = 40f;
        public float footstepRange = 8f;
        public float channelRange = 15f;
        /// <summary>Hareket eden karakterin kaç saniyede bir adım sesi çıkardığı.</summary>
        public float footstepInterval = 0.4f;
        /// <summary>Önceliğe göre duyma eşiği (ses şiddeti 0-1): hayatta kal / görev / savaş.</summary>
        public float hearThresholdSurvive = 0.1f;
        public float hearThresholdObjective = 0.3f;
        public float hearThresholdFight = 0.5f;
        /// <summary>Mermi atış hattına bu mesafeden yakın geçerse "yakından geçti" sayılır (metre).</summary>
        public float nearMissDistance = 1.5f;

        /// <summary>Takım bilgisinin arkadaşlara ulaşma gecikmesi (saniye, x–y arası rastgele).</summary>
        [Header("Team sharing (GDD 8.3.1)")]
        public Vector2 teamShareDelay = new Vector2(0.5f, 1f);
        /// <summary>Her arkadaşın bilgiyi alma olasılığı.</summary>
        public float teamShareChance = 0.8f;


        /// <summary>Beceri 0 (x) ile beceri 1 (y) arasındaki tepki süresi aralığı (saniye).</summary>
        /// <summary>Botların acemi seviyesinde (beceri 0–0.3) doğma oranı.</summary>
        [Header("Personality (GDD 8.3.10)")]
        /// <summary>True ise yontem bazli bot davranis ve agirlik ayrimlari calisir; false iken tum botlar standart davranis kullanir.</summary>
        public bool enableMethods = false;
        /// <summary>True ise kule/çekirdek görev paketleri çalışır; false iken saf çatışma modu (yalnızca Savaş, Hayatta Kal ve düşman arama) çalışır.</summary>
        public bool enableObjective = false;
        public float tierNoviceShare = 0.3f;
        /// <summary>Botların pro seviyesinde (beceri 0.7–1) doğma oranı; kalanı orta (0.3–0.7).</summary>
        public float tierProShare = 0.2f;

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
        /// <summary>Zil çalmasa da öncelik ve paketin yeniden düşünülme aralığı (saniye, GDD 8.3.5).</summary>
        public float priorityBackupInterval = 1f;
        public float packageBackupInterval = 0.65f;
        /// <summary>Bir önceliğe geçen botun en az kalma süresi (vurulma bozar).</summary>
        public float minPriorityStay = 1f;
        /// <summary>Paket kalma direnci (öncelik direnci amaca göre BotPackages.PriorityStay'de).</summary>
        public float packageStay = 0.11f;
        /// <summary>Öncelik ve paket puanlarına eklenen ± rastgelelik.</summary>
        public float decisionNoise = 0.04f;
        /// <summary>Rakip gözden kaybolduktan sonra TimeSinceSeen girdisinin 1'e ulaşması için geçen referans hafıza süresi (saniye).</summary>
        public float memoryDuration = 8f;
    }
}
