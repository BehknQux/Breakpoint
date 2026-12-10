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

        /// <summary>Yakında yeni vurulmuş arkadaş ya da duyulan bir yardım çağrısı varsa çalışabilir.</summary>
        public override bool CanRun(BotContext c) => TryHelpPoint(c, out _);

        /// <summary>Sabit yardım puanı (0.7); 15 m içinde aynı işi yapan arkadaşlar başına ×1.1 (en fazla ×1.3) artar.</summary>
        public override float Score(BotContext c)
        {
            if (!TryHelpPoint(c, out Vector3 spot)) spot = c.Self.transform.position;
            int allies = TeamBoard.For(c.Self.Team).CountOthers(c.Self, Id, spot, 15f, Time.time);
            float mult = Mathf.Min(1.3f, Mathf.Pow(1.1f, allies));
            return Mathf.Clamp01(0.7f * mult);
        }

        /// <summary>Vurulan en yakın takım arkadaşına, yoksa yardım çağrısının yerine yürür.</summary>
        /// <akış>Dosta yardım</akış>
        public override void Tick(BotContext c, float dt)
        {
            c.Intent = new BotIntent { HasIntent = true, Approach = Approach.Cautious, MoveGoal = null, WatchPoint = null, Route = RouteStyle.Shortest };
            // akış soru: Yardım edilecek yer yok mu?
            if (!TryHelpPoint(c, out Vector3 point))
            {
                c.Intent.MoveGoal = null;
                return;
            }

            // akış: Dosta doğru yürü ve hedef yeri panoya yansıması için kaydet
            c.ObjectivePoint = point;
            c.Intent.MoveGoal = point; c.Intent.Route = Route;
            c.Intent.WatchPoint = null;
        }

        /// <summary>Vurulan takım arkadaşının 5 metre içine girildiyse ya da gidilecek yer kalmadıysa biter.</summary>
        public override bool Finished(BotContext c) => PackageUtil.NearestAlly(c, 5f, 0f, 2f) != null || !TryHelpPoint(c, out _);

        /// <summary>Önce 25 m içinde son 2 saniyede vurulan arkadaş, yoksa telsizden gelen yardım çağrısı.</summary>
        static bool TryHelpPoint(BotContext c, out Vector3 point)
        {
            Character ally = PackageUtil.NearestAlly(c, 25f, 0f, 2f);
            if (ally != null)
            {
                point = ally.transform.position;
                return true;
            }
            bool called = TowerWatch.TryHelpCall(c, out TeamEvent e);
            point = e.Position;
            return called;
        }
    }
}
