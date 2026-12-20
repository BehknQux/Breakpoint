using System;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Senaryodaki botun nasıl sürüleceği: tam beyin, hareketsiz manken ya da aralıkla ateş eden manken.</summary>
    public enum BotMode { Active, DummyIdle, DummyPeriodicFire }

    /// <summary>Senaryonun oynanacağı alan: tüm arena ya da test odasının iç engel düzeni.</summary>
    public enum TestRoomLayout { FullArena, Open, CenterCover, CornerWall, SplitWall }

    /// <summary>Senaryodaki tek bir botun takımı, yeri, kişiliği ve başlangıç durumu.</summary>
    public sealed class BotSpec
    {
        public int Team;
        public string Id;
        public Vector3 Position;
        public float Yaw;
        public BotMode Mode = BotMode.Active;
        public SkillTier Tier = SkillTier.Mid;
        public float Skill = 0.55f;
        public Goal Goal = Goal.Aggressive;
        public Method Method = Method.Straight;
        public float HealthRatio = 1f;
        public bool MarkRecentHit;
        public float FireInterval = 1.2f;
        public int FireTargetBotIndex = -1;

        public BotPersonality CreatePersonality() => new BotPersonality(Tier, Skill, Goal, Method);
    }

    /// <summary>Senaryodaki kule; OwnerTeam -1 ise boş, TimeLeft 0 ise tam geri sayım.</summary>
    public sealed class TowerSpec
    {
        public Vector3 Position;
        public int OwnerTeam = -1;
        public float TimeLeft;
    }

    /// <summary>Senaryodaki çekirdek; CarrierBotIndex -1 ise yerde durur.</summary>
    public sealed class CoreSpec
    {
        public Vector3 Position;
        public int CarrierBotIndex = -1;
    }

    /// <summary>Bakış/yönelme senaryolarının kabul sınırları.</summary>
    public sealed class OrientationLimits
    {
        public Approach? ExpectedApproach;
        public float MaxWallStareRatio;
        public int MaxYawWhipCount;
        public float MaxWalkLookMismatchRatio;
        public int MaxPackageSwitches;
        public int MaxGoalJumps;
        public bool RequireCornerReveal;
    }

    /// <summary>Arena sahnesinde tek tıkla kurulan izole bot testi.</summary>
    public sealed class TestScenario
    {
        public string Id;
        public string Category;
        public string Name;
        public string Description;
        public int WatchBotIndex;
        public bool RespawnEnabled;
        public float Duration = 120f;
        public int Seed = 42;
        public BotSpec[] Bots = Array.Empty<BotSpec>();
        public TowerSpec[] Towers = Array.Empty<TowerSpec>();
        public CoreSpec[] Cores = Array.Empty<CoreSpec>();
        /// <summary>Kurulum bittikten sonra, maç başlamadan hemen önce çağrılır.</summary>
        public Action<MatchManager, ArenaGrid> OnSetup;
        public TestRoomLayout RoomLayout = TestRoomLayout.CenterCover;
        /// <summary>Otomatik testin izlenen botta görmeyi beklediği paket kimlikleri.</summary>
        public string[] ExpectedPackages = Array.Empty<string>();
        public bool ExpectShots;
        public float MinDistanceMoved;
        public float MinFirstSightDistance;
        public bool RequireCoverFromEnemies;
        /// <summary>Otomatik testin senaryoyu izleyeceği saniye.</summary>
        public float TestDuration = 12f;
        public OrientationLimits Orientation;

        /// <summary>İstenen noktanın hücresi yürünürse merkezini, değilse halka halka genişleyerek en yakın yürünür hücrenin merkezini döndürür.</summary>
        public static Vector3 ResolveWalkable(ArenaGrid grid, Vector3 desired)
        {
            if (grid == null) return desired;
            Vector2Int c = grid.Cell(desired);
            if (grid.IsWalkable(c.x, c.y)) return ArenaGrid.Center(c.x, c.y);

            // Harita dışındaki istekler de bulunsun diye yarıçap sınırı uzaklığa göre büyür
            int limit = grid.Size + Mathf.Max(Mathf.Abs(c.x), Mathf.Abs(c.y));
            for (int r = 1; r <= limit; r++)
            {
                Vector3 best = default;
                float bestSqr = float.MaxValue;
                for (int dx = -r; dx <= r; dx++)
                for (int dz = -r; dz <= r; dz++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != r || !grid.IsWalkable(c.x + dx, c.y + dz)) continue;
                    Vector3 p = ArenaGrid.Center(c.x + dx, c.y + dz);
                    float sqr = (p.x - desired.x) * (p.x - desired.x) + (p.z - desired.z) * (p.z - desired.z);
                    if (sqr < bestSqr) { bestSqr = sqr; best = p; }
                }
                if (bestSqr < float.MaxValue) return best;
            }
            return desired;
        }
    }
}
