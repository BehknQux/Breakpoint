using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Takımının kulesini 8-15 m uzaktan gözetleyip kuleye girenlere ateş eden görev paketi.</summary>
    public sealed class GuardFromAfarPackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "guardfromafar";
        /// <inheritdoc/>
        public override string Label => "Uzaktan koru";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Objective;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.ExpectedSpot;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Covered;

        /// <summary>Takımın tuttuğu en az bir kule varsa çalışabilir.</summary>
        public override bool CanRun(BotContext c) => PackageUtil.NearestTower(c, TowerFilter.Own) != null;

        /// <summary>Sabit gözetleme puanı (0.3); kuleyi koruyan yoksa +0.3, aynı kulede kalabalık varsa düşer.</summary>
        public override float Score(BotContext c)
        {
            Tower tower = PackageUtil.NearestTower(c, TowerFilter.Own);
            if (tower == null) return 0f;
            float now = Time.time;
            float score = 0.3f;
            TeamBoard board = TeamBoard.For(c.Self.Team);
            if (!board.HasVisibleAny(tower.Position, 15f, now, "defendtower", "guardfromafar")) score += 0.3f;
            int others = board.CountOthers(c.Self, Id, tower.Position, 8f, now);
            if (others > 0) score *= Mathf.Pow(0.6f, others);
            return Mathf.Clamp01(score);
        }

        /// <summary>Başlangıçta gözetleme noktasını temizler.</summary>
        public override void Enter(BotContext c) => c.ObjectivePoint = null;

        /// <summary>Kuleye 8-15 m uzakta ve kuleyi gören bir nokta seçer, oraya gidip durur, kuleye bakar.</summary>
        /// <akış>Uzaktan koru</akış>
        public override void Tick(BotContext c, float dt)
        {
            c.Intent = new BotIntent { HasIntent = true, Approach = Approach.HoldAngle, MoveGoal = null, WatchPoint = null, Route = RouteStyle.Covered };
            Tower tower = PackageUtil.NearestTower(c, TowerFilter.Own);
            // akış soru: Takımın kulesi yok mu?
            if (tower == null)
            {
                c.Intent.MoveGoal = null;
                return;
            }

            // akış soru: Kule sakinken takım yardım mı istiyor? | Kuleyi bırakıp yardıma git
            if (TowerWatch.CalledAway(c, tower, out TeamEvent call))
            {
                c.ObjectivePoint = call.Position;
                c.Intent.MoveGoal = call.Position; c.Intent.Route = RouteStyle.Shortest;
                c.Intent.WatchPoint = null;
                return;
            }

            Vector3 towerPos = tower.Position;
            // Yaklaşma koridoru: en emin kartın yönü, kart yoksa arena ortası
            float half = c.Grid.Size * 0.5f;
            Vector3 approach = PackageUtil.BestCard(c)?.Position ?? new Vector3(half, 0f, half);
            Vector3 watch = TowerWatch.Beside(c.Grid, towerPos, approach);
            c.Intent.WatchPoint = TowerWatch.Look(c.Grid, c.Self.transform.position, watch);

            // akış soru: Geçerli bir gözetleme noktası yok ve arama zamanı geldi mi?
            // the search is costly, so a failed one waits a second before trying again
            if (!IsValidGuardSpot(c, c.ObjectivePoint, towerPos) && Time.time >= c.NextHideSearch)
            {
                c.NextHideSearch = Time.time + 1f;
                var query = new SpotQuery
                {
                    Anchor = towerPos, MinDist = 8f, MaxDist = 15f, Watch = watch,
                    Hidden = 0.7f, Sees = 1f, Near = 0.3f
                };
                bool found = SpotPicker.TryPick(c, query, out Vector3 spot);
                // akış: Gizli açı yoksa daha geniş halkada kuleyi gören açık bir açı ara
                if (!found)
                {
                    query.Hidden = 0f; query.MinDist = 4f;
                    found = SpotPicker.TryPick(c, query, out spot);
                }
                c.ObjectivePoint = found ? spot : (Vector3?)null;
            }

            // akış soru: Gözetleme noktası bulunamadı mı?
            if (!c.ObjectivePoint.HasValue)
            {
                c.Intent.MoveGoal = null;
                return;
            }

            // akış soru: Gözetleme noktasına vardı mı?
            if (PackageUtil.HorizontalSqrDistance(c.Self.transform.position, c.ObjectivePoint.Value) <= 1f)
            {
                c.Intent.MoveGoal = null;
            }
            else
            {
                c.Intent.MoveGoal = c.ObjectivePoint.Value;
                c.Intent.Route = Route;
                c.Intent.WatchPoint = null;
                if (c.Mover.Failed)
                    c.ObjectivePoint = null;
            }
        }

        /// <summary>Takımın kulesi kalmadığında biter.</summary>
        public override bool Finished(BotContext c) => !CanRun(c);

        /// <summary>Düşman takımın kendi kulesinin yarıçapı içindeyse beklenen yerdedir.</summary>
        public override bool IsExpectedSpot(BotContext c, Character enemy)
        {
            if (enemy == null) return false;
            var obj = c.Match.Objective;
            if (obj == null || obj.Towers == null) return false;

            int myTeam = c.Self.Team;
            Vector3 enemyPos = enemy.transform.position;
            for (int i = 0; i < obj.Towers.Count; i++)
            {
                Tower t = obj.Towers[i];
                if (t == null || t.OwnerTeam != myTeam) continue;
                if (PackageUtil.HorizontalSqrDistance(enemyPos, t.Position) <= t.Radius * t.Radius)
                    return true;
            }
            return false;
        }

        /// <summary>Aday noktanın kuleye 4-15 m uzaklıkta olup kulenin dibini gördüğünü denetler.</summary>
        static bool IsValidGuardSpot(BotContext c, Vector3? point, Vector3 towerPos)
        {
            if (!point.HasValue) return false;
            float sqr = PackageUtil.HorizontalSqrDistance(point.Value, towerPos);
            return sqr >= 4f * 4f && sqr <= 15f * 15f && c.Grid.LineOfSight(point.Value, TowerWatch.Beside(c.Grid, towerPos, point.Value));
        }
    }
}
