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

        /// <summary>En yakın yerdeki çekirdeğe olan yakınlığa göre 0.5-1.0 arası puan verir.</summary>
        public override float Score(BotContext c)
        {
            Core core = PackageUtil.NearestGroundCore(c);
            if (core == null) return 0f;
            float dist = PackageUtil.HorizontalDistance(c.Self.transform.position, core.Position);
            return Mathf.Clamp01(0.5f + 0.5f * Mathf.Clamp01(1f - dist / 40f));
        }

        /// <summary>En yakın yerdeki çekirdeğe doğru yürür.</summary>
        public override void Tick(BotContext c, float dt)
        {
            Core core = PackageUtil.NearestGroundCore(c);
            // akış soru: Yerde çekirdek kalmadı mı?
            if (core == null)
            {
                c.Mover.Stop();
                return;
            }

            // akış: Çekirdeğe yürü
            c.Mover.MoveTo(core.Position, Route);
            c.LookPoint = null;
        }

        /// <summary>Çekirdek alındıysa ya da yerde çekirdek kalmadıysa biter.</summary>
        public override bool Finished(BotContext c) => !CanRun(c);
    }
}
