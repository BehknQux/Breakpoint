using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Çekirdek taşıyan takım arkadaşının çevresinde kendi yerini alıp onu koruyan görev paketi.</summary>
    public sealed class EscortPackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "koru";
        /// <inheritdoc/>
        public override string Label => "Koru";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Objective;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.Free;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Shortest;

        /// <summary>Koruma yerlerinin taşıyanın gidiş yönüne göre açıları: önce ön çapraz, sonra karşı arka çapraz.</summary>
        static readonly float[] SlotAngles = { 40f, -130f, -40f, 130f };
        const float SlotDistance = 4.5f;

        /// <summary>Kendi eli boşken bir takım arkadaşı çekirdek taşıyorsa çalışabilir.</summary>
        public override bool CanRun(BotContext c) =>
            BotSignals.Carrying(c) < 0.5f && PackageUtil.TeamCarrier(c) != null;

        /// <summary>Taşımayla aynı sabit puan (0.9); arkadaş taşırken çekirdek almanın yerini tutar.</summary>
        public override float Score(BotContext c) => 0.9f;

        /// <summary>Başlangıçta önceki paketin hedef yerini temizler.</summary>
        public override void Enter(BotContext c) => c.ObjectivePoint = null;

        /// <summary>Taşıyanın çevresindeki kendi yerine yürür; vardıysa durup dışarıyı gözetler.</summary>
        /// <akış>Koru</akış>
        public override void Tick(BotContext c, float dt)
        {
            c.Intent = new BotIntent { HasIntent = true, Approach = Approach.Cautious, MoveGoal = null, WatchPoint = null, Route = Route };
            Character carrier = PackageUtil.TeamCarrier(c);
            // akış soru: Taşıyan arkadaş kalmadı mı?
            if (carrier == null) return;

            // akış soru: Koruma yeri 2 metreden fazla kaydı mı? | Kaymadıysa eski yer kalır, bot her adımda hedef değiştirmez
            Vector3 slot = Slot(c, carrier);
            if (!c.ObjectivePoint.HasValue || PackageUtil.HorizontalSqrDistance(c.ObjectivePoint.Value, slot) > 2f * 2f)
                c.ObjectivePoint = slot;

            Vector3 self = c.Self.transform.position;
            // akış soru: Yerine vardı mı?
            if (PackageUtil.HorizontalSqrDistance(self, c.ObjectivePoint.Value) > 1f)
            {
                c.Intent.MoveGoal = c.ObjectivePoint;
                return;
            }

            // akış: En emin düşman kartına, kart yoksa taşıyandan dışarı doğru bak
            Vector3 outward = self + (self - carrier.transform.position).normalized * 10f;
            c.Intent.WatchPoint = TowerWatch.Look(c.Grid, self, PackageUtil.BestCard(c)?.Position ?? outward);
        }

        /// <summary>Taşıyan öldüğünde, çekirdeği yatırdığında ya da bot kendisi çekirdek aldığında biter.</summary>
        public override bool Finished(BotContext c) => !CanRun(c);

        /// <summary>Botun takım sırasına düşen, taşıyanın gördüğü yürünür yer; dar yerde yaklaşır, koridorda öne ya da arkaya geçer.</summary>
        /// <akış>Koruma yerini seç</akış>
        static Vector3 Slot(BotContext c, Character carrier)
        {
            int index = 0;
            foreach (var mate in c.Match.Characters)
            {
                if (mate == c.Self) break;
                if (mate != null && mate != carrier && mate.Alive && mate.Team == c.Self.Team) index++;
            }

            Vector3 center = carrier.transform.position;
            Tower tower = PackageUtil.NearestTower(c, TowerFilter.Empty, center);
            Vector3 ahead = tower != null ? tower.Position - center : carrier.transform.forward;
            ahead.y = 0f;
            ahead.Normalize();

            float angle = SlotAngles[index % SlotAngles.Length];
            // akış tekrar: Önce kendi açısı, sonra düz ön ya da arka için | 4,5 metreden başlayıp taşıyana yaklaş
            foreach (float a in new[] { angle, Mathf.Abs(angle) < 90f ? 0f : 180f })
            for (float d = SlotDistance; d >= 1.5f; d -= 1f)
            {
                Vector3 point = center + Quaternion.Euler(0f, a, 0f) * ahead * d;
                Vector2Int cell = c.Grid.Cell(point);
                if (c.Grid.IsWalkable(cell.x, cell.y) && c.Grid.LineOfSight(center, point)) return point;
            }
            return center;
        }
    }
}
