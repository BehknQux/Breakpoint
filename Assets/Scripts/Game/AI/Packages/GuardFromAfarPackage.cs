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
            Tower tower = PackageUtil.NearestTower(c, TowerFilter.Own);
            // akış soru: Takımın kulesi yok mu?
            if (tower == null)
            {
                c.Mover.Stop();
                return;
            }

            Vector3 towerPos = tower.Position;
            c.LookPoint = towerPos;

            // akış soru: Geçerli bir gözetleme noktası yok ve arama zamanı geldi mi?
            // the search is costly, so a failed one waits a second before trying again
            if (!IsValidGuardSpot(c, c.ObjectivePoint, towerPos) && Time.time >= c.NextHideSearch)
            {
                c.NextHideSearch = Time.time + 1f;
                var query = new SpotQuery
                {
                    Anchor = towerPos, MinDist = 8f, MaxDist = 15f, Watch = towerPos,
                    Hidden = 0.7f, Sees = 1f, Near = 0.3f
                };
                if (SpotPicker.TryPick(c, query, out Vector3 spot))
                {
                    c.ObjectivePoint = spot;
                }
                else
                {
                    c.ObjectivePoint = null;
                    // akış tekrar: Ortak seçici aday bulamadıysa eski aramayı en fazla 20 kez dene
                    for (int i = 0; i < 20; i++)
                    {
                        Vector3 candidate = c.Grid.RandomWalkablePoint(c.Rng);
                        if (IsValidGuardSpot(c, candidate, towerPos))
                        {
                            c.ObjectivePoint = candidate;
                            break;
                        }
                    }
                }
            }

            // akış soru: Gözetleme noktası bulunamadı mı?
            if (!c.ObjectivePoint.HasValue)
            {
                c.Mover.Stop();
                return;
            }

            // akış soru: Gözetleme noktasına vardı mı?
            if (PackageUtil.HorizontalSqrDistance(c.Self.transform.position, c.ObjectivePoint.Value) <= 1f)
            {
                c.Mover.Stop();
            }
            else
            {
                c.Mover.MoveTo(c.ObjectivePoint.Value, Route);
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

        /// <summary>Aday noktanın kuleye 8-15 m uzaklıkta olup kuleyi gördüğünü denetler.</summary>
        static bool IsValidGuardSpot(BotContext c, Vector3? point, Vector3 towerPos)
        {
            if (!point.HasValue) return false;
            float sqr = PackageUtil.HorizontalSqrDistance(point.Value, towerPos);
            return sqr >= 8f * 8f && sqr <= 15f * 15f && c.Grid.LineOfSight(point.Value, towerPos);
        }
    }
}
