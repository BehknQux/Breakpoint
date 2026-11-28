using UnityEngine;

namespace Breakpoint.Telemetry
{
    // Scene-level owner of the Kafka connection. Other components call TelemetryService.Emit(...).
    [DefaultExecutionOrder(-1000)]
    public sealed class TelemetryService : MonoBehaviour
    {
        [SerializeField] string bootstrapServers = "localhost:9092";
        [SerializeField] string topic = "game-events";
        [SerializeField] bool telemetryEnabled = true;

        [Header("Runtime (read only)")]
        [SerializeField] long emitted;
        [SerializeField] long delivered;
        [SerializeField] long failed;
        [SerializeField] long dropped;

        public static TelemetryService Instance { get; private set; }

        TelemetryClient client;

        public long Emitted => emitted;
        public long Delivered => client?.Delivered ?? 0;
        public bool IsConnected => client != null;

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

        public static void Emit(TelemetryEvent e)
        {
            var service = Instance;
            if (service == null || service.client == null)
                return;

            service.client.Emit(e);
            service.emitted++;
        }

        void Update()
        {
            if (client == null)
                return;

            delivered = client.Delivered;
            failed = client.Failed;
            dropped = client.Dropped;
        }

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
