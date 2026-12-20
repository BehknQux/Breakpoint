using UnityEngine;

namespace Breakpoint.Telemetry
{
    /// <summary>
    /// Sahnedeki tekil Kafka bağlantısını yöneten servis bileşeni; diğer scriptlerden önce (-1000 sırasıyla) uyanır.
    /// Başlangıçta KafkaNativeLoader ile yerel kütüphaneyi yükleyip TelemetryClient açar; diğer bileşenler olay göndermek için TelemetryService.Emit çağırır.
    /// </summary>
    // Scene-level owner of the Kafka connection. Other components call TelemetryService.Emit(...).
    [DefaultExecutionOrder(-1000)]
    public sealed class TelemetryService : MonoBehaviour
    {
        /// <summary>Bağlanılacak Kafka sunucusunun adres ve portu (varsayılan localhost:9092).</summary>
        [SerializeField] string bootstrapServers = "localhost:9092";
        /// <summary>Oyun telemetri olaylarının yazılacağı Kafka konu (topic) adı.</summary>
        [SerializeField] string topic = "game-events";
        /// <summary>Telemetri gönderimini sahne ayarından tamamen açıp kapatmaya yarayan anahtar.</summary>
        [SerializeField] bool telemetryEnabled = true;

        /// <summary>Oyun boyunca gönderilmek üzere kuyruğa verilen toplam olay sayısı (Inspector izleme alanı).</summary>
        [Header("Runtime (read only)")]
        [SerializeField] long emitted;
        /// <summary>Kafka'ya ulaştığı onaylanan toplam olay sayısı (Inspector izleme alanı).</summary>
        [SerializeField] long delivered;
        /// <summary>Teslim sırasında hata alan toplam olay sayısı (Inspector izleme alanı).</summary>
        [SerializeField] long failed;
        /// <summary>Kuyruğa alınamayıp düşürülen toplam olay sayısı (Inspector izleme alanı).</summary>
        [SerializeField] long dropped;

        /// <summary>Sahnede aktif olan tek TelemetryService örneğine her yerden erişim sağlar.</summary>
        public static TelemetryService Instance { get; private set; }

        /// <summary>Asıl Kafka üretimini ve arka plan gönderimini yürüten TelemetryClient nesnesi.</summary>
        TelemetryClient client;

        /// <summary>Bu servis üzerinden şimdiye kadar Emit ile iletilen toplam olay sayısını döndürür.</summary>
        public long Emitted => emitted;
        /// <summary>Kafka'ya teslim edilen olay sayısını istemciden okur; bağlı değilse 0 döndürür.</summary>
        public long Delivered => client?.Delivered ?? 0;
        /// <summary>Teslimi başarısız olan olay sayısı.</summary>
        public long Failed => client?.Failed ?? failed;
        /// <summary>Kuyruğa alınamadan düşürülen olay sayısı.</summary>
        public long Dropped => client?.Dropped ?? dropped;
        /// <summary>Aktif bir TelemetryClient örneğinin hazır olup olmadığını bildirir.</summary>
        public bool IsConnected => client != null;

        /// <summary>Olaylara damgalanan dünya kimliği ve simülasyon günü.</summary>
        string worldId;
        int simDay;

        /// <summary>Configure ile verilen ayarlar; servis henüz yoksa Awake uygular.</summary>
        static string configuredServers, configuredTopic;
        static bool? configuredEnabled;

        /// <summary>Sonraki olaylara yazılacak dünya kimliğini ve simülasyon gününü ayarlar; servis oluşturulmuş olmalıdır.</summary>
        public static void SetWorldContext(string worldId, int simDay)
        {
            if (Instance == null) return;
            Instance.worldId = worldId;
            Instance.simDay = simDay;
        }

        /// <summary>Kafka adresini, konusunu ve açık/kapalı durumunu değiştirir; servis çalışıyorsa yeniden bağlanır.</summary>
        public static void Configure(string bootstrapServers, string topic, bool enabled)
        {
            configuredServers = bootstrapServers;
            configuredTopic = topic;
            configuredEnabled = enabled;
            if (Instance == null) return;

            Instance.client?.Dispose();
            Instance.client = null;
            Instance.Connect();
        }

        /// <summary>Kuyruktaki olayların teslimini bekler ve sayaçları günceller.</summary>
        public static void Flush(int timeoutMs = 10000)
        {
            var service = Instance;
            if (service == null || service.client == null)
                return;

            service.client.Flush(timeoutMs);
            service.Update();
        }

        /// <summary>Tekil örnek kontrolünü yapar; telemetri açıksa ve KafkaNativeLoader başarılıysa TelemetryClient bağlantısını başlatır.</summary>
        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            ReadCommandLine();
            Connect();
        }

        /// <summary>--kafka, --topic ve --no-kafka argümanlarını sahne ayarlarının üstüne yazar.</summary>
        void ReadCommandLine()
        {
            string[] args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--no-kafka") telemetryEnabled = false;
                else if (args[i] == "--kafka" && i + 1 < args.Length) bootstrapServers = args[++i];
                else if (args[i] == "--topic" && i + 1 < args.Length) topic = args[++i];
            }
        }

        /// <summary>Telemetri açıksa ve yerel kütüphane yüklenebiliyorsa TelemetryClient kurar.</summary>
        void Connect()
        {
            bootstrapServers = configuredServers ?? bootstrapServers;
            topic = configuredTopic ?? topic;
            telemetryEnabled = configuredEnabled ?? telemetryEnabled;

            if (!telemetryEnabled || !KafkaNativeLoader.EnsureLoaded())
                return;

            client = new TelemetryClient(bootstrapServers, topic);
            Debug.Log($"[Telemetry] Producer ready: {bootstrapServers} -> {topic}");
        }

        /// <summary>Verilen telemetri olayını aktif TelemetryClient üzerinden Kafka kuyruğuna gönderir ve sayaç artırır; servis kapalıysa sessizce atlar.</summary>
        public static void Emit(TelemetryEvent e)
        {
            var service = Instance;
            if (service == null || service.client == null)
                return;

            if (string.IsNullOrEmpty(e.world_id)) e.world_id = service.worldId;
            if (e.sim_day == 0) e.sim_day = service.simDay;
            service.client.Emit(e);
            service.emitted++;
        }

        /// <summary>Inspector'da canlı takip edilebilmesi için istemcinin teslim, hata ve düşürme sayaçlarını her kare günceller.</summary>
        void Update()
        {
            if (client == null)
                return;

            delivered = client.Delivered;
            failed = client.Failed;
            dropped = client.Dropped;
        }

        /// <summary>Oyun kapanırken veya sahne yeniden yüklenirken librdkafka iş parçacıklarının asılı kalmaması için istemciyi boşaltıp kapatır ve özeti loglar.</summary>
        // Dispose before domain reload / quit so librdkafka threads don't outlive Play mode.
        void OnDestroy()
        {
            if (Instance == this)
                Instance = null;

            if (client == null)
                return;

            client.Dispose();
            Debug.Log($"[Telemetry] Producer closed. Emitted {emitted}, delivered {client.Delivered}, failed {client.Failed}, dropped {client.Dropped}");
            client = null;
        }
    }
}
