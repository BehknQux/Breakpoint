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
        /// <summary>Aktif bir TelemetryClient örneğinin hazır olup olmadığını bildirir.</summary>
        public bool IsConnected => client != null;

        /// <summary>Tekil örnek kontrolünü yapar; telemetri açıksa ve KafkaNativeLoader başarılıysa TelemetryClient bağlantısını başlatır.</summary>
        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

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
