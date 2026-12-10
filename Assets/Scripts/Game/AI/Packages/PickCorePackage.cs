using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Yerdeki en yakın çekirdeği almaya giden görev paketi.</summary>
    public sealed class PickCorePackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "pickcore";
        /// <inheritdoc/>
        public override string Label => "Çekirdek al";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Objective;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.ThreatOnly;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Shortest;

        /// <summary>Elde çekirdek yokken ve yerde çekirdek varken çalışabilir.</summary>
        public override bool CanRun(BotContext c) =>
            BotSignals.Carrying(c) < 0.5f && PackageUtil.NearestGroundCore(c) != null;

        /// <summary>En yakın sahipsiz yerdeki çekirdeğe yakınlığa göre puan verir; hepsi sahiplenilmişse ve kalabalıksa puanı düşer.</summary>
        public override float Score(BotContext c)
        {
            float now = Time.time;
            Core core = PickTargetCore(c, now, out bool allClaimed);
            if (core == null) return 0f;
            float dist = PackageUtil.HorizontalDistance(c.Self.transform.position, core.Position);
            float score = 0.5f + 0.5f * Mathf.Clamp01(1f - dist / 40f);
            if (allClaimed) score *= 0.3f;
            int others = TeamBoard.For(c.Self.Team).CountOthers(c.Self, Id, core.Position, 8f, now);
            if (others > 0) score *= Mathf.Pow(0.6f, others);
            return Mathf.Clamp01(score);
        }

        /// <summary>En yakın sahipsiz (yoksa en yakın) yerdeki çekirdeğe doğru yürür.</summary>
        /// <akış>Çekirdek al</akış>
        public override void Tick(BotContext c, float dt)
        {
            c.Intent = new BotIntent { HasIntent = true, Approach = Approach.Travel, MoveGoal = null, WatchPoint = null, Route = RouteStyle.Shortest };
            Core core = PickTargetCore(c, Time.time, out _);
            // akış soru: Yerde çekirdek kalmadı mı?
            if (core == null)
            {
                c.Intent.MoveGoal = null;
                return;
            }

            // akış: Çekirdeğe yürü ve hedef yeri panoya yansıması için kaydet
            c.ObjectivePoint = core.Position;
            c.Intent.MoveGoal = core.Position; c.Intent.Route = Route;
            c.Intent.WatchPoint = null;
        }

        /// <summary>Takım arkadaşınca sahiplenilmemiş en yakın yerdeki çekirdeği döndürür; hepsi sahiplenilmişse en yakınına döner.</summary>
        static Core PickTargetCore(BotContext c, float now, out bool allClaimed)
        {
            allClaimed = false;
            var cores = c.Match.Objective?.Cores;
            if (cores == null) return null;

            TeamBoard board = TeamBoard.For(c.Self.Team);
            Vector3 pos = c.Self.transform.position;
            Core bestUnclaimed = null;
            float bestSqr = float.MaxValue;

            for (int i = 0; i < cores.Count; i++)
            {
                Core core = cores[i];
                if (core == null || !core.OnGround || board.ClaimedByOther(c.Self, core, now)) continue;
                float sqr = PackageUtil.HorizontalSqrDistance(pos, core.Position);
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    bestUnclaimed = core;
                }
            }

            if (bestUnclaimed != null) return bestUnclaimed;
            allClaimed = true;
            return PackageUtil.NearestGroundCore(c);
        }

        /// <summary>Çekirdek alındıysa ya da yerde çekirdek kalmadıysa biter.</summary>
        public override bool Finished(BotContext c) => !CanRun(c);
    }
}
