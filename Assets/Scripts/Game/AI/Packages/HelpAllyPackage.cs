using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Yakında vurulmuş bir takım arkadaşının yardımına koşan savaş paketi.</summary>
    public sealed class HelpAllyPackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "helpally";
        /// <inheritdoc/>
        public override string Label => "Dosta yardım";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Fight;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.Free;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Shortest;

        /// <summary>25 m içinde son 2 saniyede vurulmuş canlı takım arkadaşı varsa çalışabilir.</summary>
        public override bool CanRun(BotContext c) => PackageUtil.NearestAlly(c, 25f, 0f, 2f) != null;

        /// <summary>Sabit yardım puanı (0.7).</summary>
        public override float Score(BotContext c) => 0.7f;

        /// <summary>Vurulan en yakın takım arkadaşına yürür.</summary>
        public override void Tick(BotContext c, float dt)
        {
            Character ally = PackageUtil.NearestAlly(c, 25f, 0f, 2f);
            // akış soru: Yardım edilecek arkadaş yok mu?
            if (ally == null)
            {
                c.Mover.Stop();
                return;
            }

            // akış: Dosta doğru yürü
            c.Mover.MoveTo(ally.transform.position, Route);
            c.LookPoint = null;
        }

        /// <summary>Vurulan takım arkadaşının 5 metre içine girildiyse biter.</summary>
        public override bool Finished(BotContext c) => PackageUtil.NearestAlly(c, 5f, 0f, 2f) != null;
    }
}
