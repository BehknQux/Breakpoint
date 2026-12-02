using UnityEngine;

namespace Breakpoint.Telemetry
{
    /// <summary>
    /// Telemetri hattını hızlıca denemek için bağlı olduğu nesneyi çember çizerek döndüren ve düzenli aralıklarla sahte PositionEvent üreten test bileşeni.
    /// Her gönderimde TelemetryService.Emit metodunu çağırarak Kafka akışının çalıştığını doğrular.
    /// </summary>
    // Smoke test: moves the object in a circle and sends a position event at a fixed rate.
    public sealed class TelemetryTestEmitter : MonoBehaviour
    {
        /// <summary>Gönderilen test olaylarına yazılacak sabit maç kimliği.</summary>
        [SerializeField] string matchId = "m_telemetry_test";
        /// <summary>Gönderilen test olaylarına yazılacak sahte bot kimliği.</summary>
        [SerializeField] string playerId = "bot_0001";
        /// <summary>Gönderilen test olaylarına yazılacak takım numarası.</summary>
        [SerializeField] int teamId = 1;
        /// <summary>Saniyede kaç adet PositionEvent gönderileceğini belirler (en az 0.1).</summary>
        [SerializeField, Min(0.1f)] float eventsPerSecond = 5f;
        /// <summary>Test nesnesinin etrafında döndüğü çemberin metre cinsinden yarıçapı.</summary>
        [SerializeField] float radius = 4f;
        /// <summary>Test nesnesinin çember üzerindeki dönme hızı (derece/saniye).</summary>
        [SerializeField] float angularSpeed = 45f;

        /// <summary>Son olay gönderiminden bu yana geçen süreyi biriktiren sayaç.</summary>
        float timer;
        /// <summary>İki gönderim arasındaki yer değiştirmeden hız hesaplamak için saklanan önceki konum.</summary>
        Vector3 lastPosition;
        /// <summary>Start sırasında playerId değerinden türetilen oturum kimliği.</summary>
        string sessionId;

        /// <summary>Başlangıç konumunu kaydeder ve test olaylarında kullanılacak oturum kimliğini oluşturur.</summary>
        void Start()
        {
            lastPosition = transform.position;
            sessionId = $"s_{playerId}_0001";
        }

        /// <summary>Nesneyi çember üzerinde ilerletip döndürür; gönderim aralığı dolduğunda hesaplanan hız ve 100 canla TelemetryService.Emit üzerinden PositionEvent yollar.</summary>
        void Update()
        {
            var angle = Time.time * angularSpeed * Mathf.Deg2Rad;
            transform.position = new Vector3(Mathf.Cos(angle) * radius, transform.position.y, Mathf.Sin(angle) * radius);
            transform.rotation = Quaternion.Euler(0f, -Time.time * angularSpeed, 0f);

            timer += Time.deltaTime;
            var interval = 1f / eventsPerSecond;
            if (timer < interval)
                return;

            var speed = Vector3.Distance(transform.position, lastPosition) / timer;
            lastPosition = transform.position;
            timer = 0f;

            TelemetryService.Emit(new PositionEvent
            {
                match_id = matchId,
                session_id = sessionId,
                player_id = playerId,
                team_id = teamId,
                sim_time = Time.timeAsDouble,
                x = transform.position.x,
                y = transform.position.z,
                yaw = transform.eulerAngles.y,
                speed = speed,
                health = 100f,
            });
        }
    }
}
