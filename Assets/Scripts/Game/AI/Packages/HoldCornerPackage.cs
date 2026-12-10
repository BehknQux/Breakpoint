using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Pusu ve kule nöbeti paketlerinin ortak kuralları: duvara bakmama, sabır ve yardım çağrısı.</summary>
    static class TowerWatch
    {
        /// <summary>Bakılan yönde bu kadar metre açık olmalı.</summary>
        const float OpenDistance = 3f;

        /// <summary>İstenen yön açıksa o noktayı, duvarsa ona en yakın açık yönü döndürür.</summary>
        public static Vector3 Look(ArenaGrid grid, Vector3 from, Vector3 desired)
        {
            Vector3 dir = desired - from;
            dir.y = 0f;
            dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.forward;
            if (grid.LineOfSight(from, from + dir * OpenDistance)) return desired;
            Vector3 bestDir = dir;
            float bestClear = 0f;
            for (int i = 1; i <= 15; i++)
            {
                float angle = (i + 1) / 2 * 22.5f * (i % 2 == 0 ? -1f : 1f);
                Vector3 turned = Quaternion.Euler(0f, angle, 0f) * dir;
                if (grid.LineOfSight(from, from + turned * OpenDistance)) return from + turned * 10f;
                for (float d = 2f; d > bestClear; d -= 0.5f)
                {
                    if (grid.LineOfSight(from, from + turned * d))
                    {
                        bestClear = d;
                        bestDir = turned;
                        break;
                    }
                }
            }
            return bestClear > 0f ? from + bestDir * 10f : desired;
        }

        /// <summary>Kulenin dibinde, verilen yöne bakan açık nokta. Kule hücresi engel olduğu için görüş merkeze değil buraya ölçülür.</summary>
        public static Vector3 Beside(ArenaGrid grid, Vector3 towerPos, Vector3 toward)
        {
            Vector3 dir = toward - towerPos;
            dir.y = 0f;
            dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.forward;
            return grid.NearestWalkable(towerPos + dir * 2f);
        }

        /// <summary>Kule çalınıyor, yakınında görülen düşman var ya da takım saldırı bildirdi.</summary>
        public static bool UnderAttack(BotContext c, Tower tower)
        {
            if (tower.Channeler != null) return true;
            float now = Time.time;
            foreach (EnemyCard card in c.Memory.Cards)
                if (card.Source == SenseKind.Sight && now - card.UpdatedAt <= 5f &&
                    PackageUtil.HorizontalSqrDistance(card.Position, tower.Position) <= 12f * 12f) return true;
            return TeamBoard.For(c.Self.Team).TryRead(c.Self, TeamEventKind.TowerUnderAttack, c.Aim.Skill, now, out TeamEvent e)
                && PackageUtil.HorizontalSqrDistance(e.Position, tower.Position) <= 1f;
        }

        /// <summary>Botun nöbet tuttuğu kule: 16 m içindeki kendi kulesi ve pusucu ya da kule/köşe paketinde olmak.</summary>
        static Tower Post(BotContext c)
        {
            string id = c.Package?.Id;
            if ((c.Settings == null || !c.Settings.enableMethods || c.Personality.Method != Method.Ambusher) && id != "defendtower" && id != "guardfromafar" && id != "holdcorner") return null;
            Tower tower = PackageUtil.NearestTower(c, TowerFilter.Own);
            return tower != null && PackageUtil.HorizontalSqrDistance(c.Self.transform.position, tower.Position) <= 16f * 16f ? tower : null;
        }

        /// <summary>Uzaktaki arkadaşın yardım çağrısı; acemi yalnızca yakındakileri umursar.</summary>
        public static bool TryHelpCall(BotContext c, out TeamEvent e) =>
            TeamBoard.For(c.Self.Team).TryRead(c.Self, TeamEventKind.NeedHelp, c.Aim.Skill, Time.time, out e, Mathf.Lerp(20f, 45f, c.Aim.Skill))
            && PackageUtil.HorizontalSqrDistance(c.Self.transform.position, e.Position) > 5f * 5f;

        /// <summary>Yardım çağrısı var ve nöbet kulesi sakin: nöbetçi kuleyi bırakabilir.</summary>
        public static bool CalledAway(BotContext c, Tower tower, out TeamEvent e) =>
            TryHelpCall(c, out e) && !UnderAttack(c, tower);

        /// <summary>Nöbetçi yerinde sabırla bekliyor mu. Pro sese kanmaz, orta çok yakın sese, acemi daha uzaktaki sese de çıkar.</summary>
        public static bool IsPatient(BotContext c, out Tower tower)
        {
            tower = Post(c);
            float now = Time.time;
            if (tower == null || c.HasTarget || (c.Self.LastHitAt > 0f && now - c.Self.LastHitAt < 2f)) return false;
            if (UnderAttack(c, tower) || TryHelpCall(c, out _)) return false;
            float lure = c.Aim.Skill >= 0.7f ? 0f : c.Aim.Skill >= 0.3f ? 6f : 15f;
            foreach (EnemyCard card in c.Memory.Cards)
                if (card.Source == SenseKind.Hearing && PackageUtil.HorizontalSqrDistance(c.Self.transform.position, card.Position) < lure * lure) return false;
            return true;
        }
    }

    /// <summary>Görünür hedef yokken düşmanın son bilinen yerini 8-15 m mesafeden gözetleyen pusu paketi.</summary>
    public sealed class HoldCornerPackage : BotPackage
    {
        /// <inheritdoc/>
        public override string Id => "holdcorner";
        /// <inheritdoc/>
        public override string Label => "Köşe tut";
        /// <inheritdoc/>
        public override Priority Priority => Priority.Fight;
        /// <inheritdoc/>
        public override FireRule FireRule => FireRule.ExpectedSpot;
        /// <inheritdoc/>
        public override RouteStyle Route => RouteStyle.Covered;

        /// <summary>Hafızada kart varken ve görünür hedef yokken çalışabilir.</summary>
        // the enemy stepping out of the held corner keeps the package, so the ambush shot is fired from here
        public override bool CanRun(BotContext c) => c.Memory.Cards.Count > 0 && (!c.HasTarget || IsExpectedSpot(c, c.Target));

        /// <summary>Kart eminliği düştükçe pusu kurma eğilimi artar; aynı yerde kalabalık varsa puanı düşer.</summary>
        public override float Score(BotContext c)
        {
            float score = 0.25f + 0.20f * (1f - BotSignals.Confidence(c));
            EnemyCard card = PackageUtil.BestCard(c);
            Vector3 spot = c.HidePoint ?? card?.Position ?? c.Self.transform.position;
            int others = TeamBoard.For(c.Self.Team).CountOthers(c.Self, Id, spot, 8f, Time.time);
            if (others > 0) score *= Mathf.Pow(0.6f, others);
            if (TowerWatch.IsPatient(c, out _)) score = Mathf.Max(score, 0.7f);
            else if (TowerWatch.TryHelpCall(c, out _)) score *= 0.3f;
            return Mathf.Clamp01(score);
        }

        /// <summary>Başlangıçta siper noktasını sıfırlar.</summary>
        public override void Enter(BotContext c)
        {
            c.HidePoint = null;
            c.NextHideSearch = 0f;
        }

        /// <summary>Kartın yerini 8-15 m uzaktan gözetleyen bir köşe seçer; gerekirse eski siper aramasına döner.</summary>
        /// <akış>Köşe tut</akış>
        public override void Tick(BotContext c, float dt)
        {
            c.Intent = new BotIntent { HasIntent = true, Approach = Approach.HoldAngle, MoveGoal = null, WatchPoint = null, Route = RouteStyle.Covered };
            EnemyCard card = PackageUtil.BestCard(c);
            // akış soru: Kart yok mu?
            if (card == null) return;

            Vector3 enemyPos = card.Position;
            Vector3 selfPos = c.Self.transform.position;
            // akış soru: Sakin kule nöbetinde mi? | Öyleyse düşmanın peşine değil kulenin yaklaşma açısına yerleş
            if (TowerWatch.IsPatient(c, out Tower post))
                enemyPos = TowerWatch.Beside(c.Grid, post.Position, enemyPos);
            Vector3 watchPoint = TowerWatch.Look(c.Grid, selfPos, enemyPos);
            float now = Time.time;
            if (now >= c.NextHideSearch || !c.HidePoint.HasValue)
            {
                c.NextHideSearch = now + 0.5f;
                // akış soru: Seçilen nokta yok ya da gözetleme bandı ve siper dışına mı çıktı?
                if (!c.HidePoint.HasValue || !IsValidCorner(c, c.HidePoint.Value, enemyPos))
                {
                    var query = new SpotQuery
                    {
                        Anchor = enemyPos, MinDist = 8f, MaxDist = 15f, Watch = enemyPos,
                        Hidden = 0.6f, Sees = 1f, Near = 0.3f
                    };
                    // akış: Gizli köşe yoksa gizlilikten vazgeç, görüşten vazgeçme
                    bool found = SpotPicker.TryPick(c, query, out Vector3 hide);
                    if (!found)
                    {
                        query.Hidden = 0f; query.MinDist = 3f; query.MaxDist = 20f;
                        found = SpotPicker.TryPick(c, query, out hide);
                    }
                    if (found)
                    {
                        c.HidePoint = hide;
                    }
                    else
                    {
                        c.HidePoint = null;
                        c.Intent.MoveGoal = null;
                    }
                }
            }

            // akış: Seçilen köşeye git, varınca dur
            if (c.HidePoint.HasValue)
            {
                if (PackageUtil.HorizontalSqrDistance(selfPos, c.HidePoint.Value) <= 1f)
                {
                    c.Intent.MoveGoal = null;
                    c.Intent.WatchPoint = watchPoint;
                }
                else
                {
                    c.Intent.MoveGoal = c.HidePoint.Value;
                    c.Intent.Route = Route;
                    c.Intent.WatchPoint = null;
                }
            }
            else
            {
                c.Intent.MoveGoal = null;
                c.Intent.WatchPoint = watchPoint;
            }
        }

        /// <summary>Yalnızca gözetlenen yeri 3-20 m uzaktan gerçekten gören noktaları geçerli sayar.</summary>
        static bool IsValidCorner(BotContext c, Vector3 point, Vector3 enemyPos)
        {
            float sqr = PackageUtil.HorizontalSqrDistance(point, enemyPos);
            return sqr >= 3f * 3f && sqr <= 20f * 20f && c.Grid.LineOfSight(point, enemyPos);
        }

        /// <summary>Düşman, en emin kartın konumuna 6 metreden yakınsa beklenen yerdedir.</summary>
        public override bool IsExpectedSpot(BotContext c, Character enemy)
        {
            if (enemy == null) return false;
            EnemyCard card = PackageUtil.BestCard(c);
            return card != null && PackageUtil.HorizontalSqrDistance(enemy.transform.position, card.Position) < 6f * 6f;
        }
    }
}
