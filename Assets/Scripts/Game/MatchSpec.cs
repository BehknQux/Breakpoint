using System;

namespace Breakpoint.Game
{
    // Field names are snake_case on purpose: JsonUtility reads and writes them as-is (manager <-> Unity contract).

    /// <summary>Yöneticinin gönderdiği tek maç tanımı; cmd doluysa maç değil işçi komutudur (flush, quit).</summary>
    [Serializable]
    public class MatchSpec
    {
        public string cmd;
        public string world_id;
        public int sim_day;
        public int match_order;
        public string match_id;
        public int seed;
        /// <summary>0 veya altı: GameSettings değeri kullanılır.</summary>
        public float match_duration_s;
        /// <summary>0 veya altı: GameSettings değeri kullanılır.</summary>
        public float tower_countdown_s;
        /// <summary>JSON'da alan yoksa true kalır.</summary>
        public bool enable_objective = true;
        /// <summary>Negatif: GameSettings değeri kullanılır; 0: konum olayı gönderilmez.</summary>
        public float position_hz = -1f;
        public PlayerSpec[] players;
    }

    /// <summary>Maça girecek tek botun tanımı. Kişilik değerleri yalnızca bot kurulurken kullanılır, telemetriye yazılmaz.</summary>
    [Serializable]
    public class PlayerSpec
    {
        public string player_id;
        public string session_id;
        public int team_id;
        public float skill;
        public string goal;
        public string method;
        public float motivation = 1f;
        public float patience = 0.5f;
        public float focus = 0.5f;
        public float competitiveness = 0.5f;

        /// <summary>goal metnini büyük/küçük harfe bakmadan çözer; geçersizse Aggressive.</summary>
        public Goal ToGoal() => Parse(goal, Goal.Aggressive);

        /// <summary>method metnini büyük/küçük harfe bakmadan çözer; geçersizse Straight.</summary>
        public Method ToMethod() => Parse(method, Method.Straight);

        static T Parse<T>(string text, T fallback) where T : struct =>
            Enum.TryParse(text, true, out T value) && Enum.IsDefined(typeof(T), value) ? value : fallback;
    }

    /// <summary>Biten maçın yöneticiye dönen özeti; scores dizi indisi takım numarasıdır.</summary>
    [Serializable]
    public class MatchResult
    {
        public string match_id;
        public string world_id;
        public int sim_day;
        public int winner_team;
        public int[] scores;
        public float duration_s;
        public float wall_seconds;
        public long events_emitted;
        public PlayerMatchResult[] players;
    }

    /// <summary>Tek oyuncunun maç toplamları.</summary>
    [Serializable]
    public class PlayerMatchResult
    {
        public string player_id;
        public int team_id;
        public int kills;
        public int deaths;
        public int damage_dealt;
        public int cores_deposited;
        public int towers_lost_late;
    }

    /// <summary>flush komutunun yanıtı.</summary>
    [Serializable]
    public class WorkerAck
    {
        public bool ok;
        public string cmd;
        public long emitted;
        public long delivered;
        public long failed;
        public long dropped;
    }
}
