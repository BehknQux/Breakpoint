using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Botu tehdit altındayken rakibin görüş hattı dışındaki bir siper noktasına kaçıran eylem.
    /// UtilityBrain bunu seçtiğinde ArenaGrid'den saklanma noktası ister, BotMover ile oraya gider ve BotAim ile etrafı izler.
    /// </summary>
    [CreateAssetMenu(menuName = "Breakpoint/Actions/Flee")]
    public sealed class FleeAction : BotAction
    {
        /// <summary>Hafızada kaçılacak bir tehdit konumu bulunduğu sürece kaçma eyleminin seçilebilmesini sağlar.</summary>
        public override bool CanRun(BotContext c) => c.HasLastSeen;

        /// <summary>Kaçış başladığında önceki saklanma noktasını temizler ve bir sonraki karede hemen yeni siper aranmasını sağlar.</summary>
        public override void Enter(BotContext c)
        {
            c.HidePoint = null;
            c.NextHideSearch = 0f;
        }

        /// <summary>Her 0.5 saniyede saklanma noktasının hâlâ tehditten gizli olup olmadığını denetler, değilse ArenaGrid'den yenisini bulup BotMover ile oraya yönlendirir. Yürürken gidiş yönüne, durduğunda ise tehdide doğru bakar.</summary>
        /// <akış>Kaç</akış>
        public override void Tick(BotContext c, float dt)
        {
            // akış soru: Tehdidin son görüldüğü yer yok mu?
            if (!c.HasLastSeen) return;
            Vector3 threat = c.LastSeenPosition.Value;
            float now = Time.time;

            // akış soru: Siperi kontrol etme vakti mi? | Yarım saniyede bir
            if (now >= c.NextHideSearch)
            {
                c.NextHideSearch = now + 0.5f;
                // akış soru: Siper yok ya da düşman orayı görüyor mu?
                if (!c.HidePoint.HasValue || c.Grid.LineOfSight(c.HidePoint.Value, threat))
                {
                    // akış: Düşmanın göremediği bir nokta ara
                    bool found = c.Grid.TryFindHidingPoint(c.Self.transform.position, threat, out Vector3 hide);
                    // akış soru: Bulundu mu?
                    if (found)
                    {
                        // akış: Yeni siper burası
                        c.HidePoint = hide;
                    }
                    else
                    {
                        // akış: Siper yok, dur
                        c.HidePoint = null;
                        c.Mover.Stop();
                    }
                }
            }

            // akış: Sipere yürü
            if (c.HidePoint.HasValue) c.Mover.MoveTo(c.HidePoint.Value);

            // akış soru: Hâlâ yolda mı?
            if (c.Mover.HasPath)
                // akış: Gittiği yöne bak
                c.Aim.LookTowards(c.Mover.NextPoint, dt);
            else
                // akış: Düşmanın olduğu yöne bak
                c.Aim.LookTowards(threat, dt);
        }
    }
}
