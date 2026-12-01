using UnityEngine;

namespace Breakpoint.Game
{
    // Per-bot blackboard and memory; actions read and write this instead of storing state on shared assets.
    public sealed class BotContext
    {
        public readonly Character Self;
        public readonly MatchManager Match;
        public readonly GameSettings Settings;
        public readonly ArenaGrid Grid;
        public readonly BotMover Mover;
        public readonly BotAim Aim;
        public readonly System.Random Rng;

        public Character Target;
        public float SeenSince;
        public Vector3? LastSeenPosition;
        public float LastSeenTime;
        public Vector3? PatrolPoint;
        public Vector3? HidePoint;
        public float NextHideSearch;
        public float StrafeSide = 1f; // 1 or -1
        public float StrafeUntil;

        public bool HasTarget => Target != null && Target.Alive;
        public bool HasLastSeen => LastSeenPosition.HasValue;
        public float Health => Self.Health;
        public float MaxHealth => Settings.maxHealth;
        public float TargetDistance => HasTarget ? Vector3.Distance(Self.transform.position, Target.transform.position) : Range;
        public float Range => Settings.range;
        public float TimeSinceSeen => HasLastSeen ? Time.time - LastSeenTime : 999f;

        public BotContext(
            Character self,
            MatchManager match,
            GameSettings settings,
            ArenaGrid grid,
            BotMover mover,
            BotAim aim,
            System.Random rng)
        {
            Self = self;
            Match = match;
            Settings = settings;
            Grid = grid;
            Mover = mover;
            Aim = aim;
            Rng = rng;
        }

        public void ClearMemory()
        {
            Target = null;
            SeenSince = 0f;
            LastSeenPosition = null;
            LastSeenTime = 0f;
            PatrolPoint = null;
            HidePoint = null;
            NextHideSearch = 0f;
            StrafeSide = 1f;
            StrafeUntil = 0f;
        }
    }
}
