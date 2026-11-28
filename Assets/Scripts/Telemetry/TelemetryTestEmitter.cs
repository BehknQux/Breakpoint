using UnityEngine;

namespace Breakpoint.Telemetry
{
    // Smoke test: moves the object in a circle and sends a position event at a fixed rate.
    public sealed class TelemetryTestEmitter : MonoBehaviour
    {
        [SerializeField] string matchId = "m_telemetry_test";
        [SerializeField] string playerId = "bot_0001";
        [SerializeField] int teamId = 1;
        [SerializeField, Min(0.1f)] float eventsPerSecond = 5f;
        [SerializeField] float radius = 4f;
        [SerializeField] float angularSpeed = 45f;

        float timer;
        Vector3 lastPosition;
        string sessionId;

        void Start()
        {
            lastPosition = transform.position;
            sessionId = $"s_{playerId}_0001";
        }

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
