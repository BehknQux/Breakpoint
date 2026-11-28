using System;

namespace Breakpoint.Telemetry
{
    // Field names intentionally use snake_case: they are serialized as-is by JsonUtility
    // and must match the event schema consumed by Spark (GDD section 10).
    // Ground-truth values (skill, is_cheater, motivation...) must NEVER appear here (GDD section 9).

    [Serializable]
    public class TelemetryEvent
    {
        public const int CurrentSchemaVersion = 1;

        public string event_id;
        public string event_type;
        public int schema_version = CurrentSchemaVersion;
        public string match_id;
        public string session_id;
        public string player_id;
        public int team_id;
        public double sim_time;

        protected TelemetryEvent(string eventType)
        {
            event_id = Guid.NewGuid().ToString();
            event_type = eventType;
        }
    }

    // E1 - sent periodically per bot
    [Serializable]
    public class PositionEvent : TelemetryEvent
    {
        public float x;
        public float y;
        public float yaw;
        public float speed;
        public float health;

        public PositionEvent() : base(EventTypes.Position) { }
    }

    public static class EventTypes
    {
        public const string Position = "position";
        public const string TargetSpotted = "target_spotted";
        public const string Shot = "shot";
        public const string Damage = "damage";
        public const string Death = "death";
        public const string Respawn = "respawn";
        public const string BlockDestroyed = "block_destroyed";
        public const string Build = "build";
        public const string CoreEvent = "core_event";
        public const string TowerEvent = "tower_event";
        public const string AbilityUsed = "ability_used";
        public const string MatchStart = "match_start";
        public const string MatchEnd = "match_end";
        public const string SessionStart = "session_start";
        public const string SessionEnd = "session_end";
        public const string PlayerQuit = "player_quit";
        public const string PlayerKicked = "player_kicked";
    }
}
