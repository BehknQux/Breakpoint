using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Botun ana görevini yapan eylem; acil bir çatışma işi yokken seçilir.
    /// Çekirdek taşırken boş veya rakip kuleye, taşımıyorken yerdeki çekirdeğe, rakip kuleye ya da kendi kulesine gider; görev yoksa rastgele yürür.
    /// </summary>
    [CreateAssetMenu(menuName = "Breakpoint/Actions/DoObjective")]
    public sealed class DoObjectiveAction : BotAction
    {
        enum TowerFilter { Empty, Enemy, Own }

        /// <summary>Her koşulda true döndürerek botun yapacak başka bir şeyi kalmadığında ana görevine dönebilmesini garanti eder.</summary>
        public override bool CanRun(BotContext c) => true;

        /// <summary>Görev yöneticisi varsa çekirdek veya kule hedeflerine yönlendirir, yoksa haritada rastgele yürütür.</summary>
        /// <akış>Görev</akış>
        public override void Tick(BotContext c, float dt)
        {
            var obj = c.Match.Objective;
            // akış soru: Görev sistemi aktif mi?
            if (obj == null)
            {
                // akış: Görev yoksa rastgele yürü
                Wander(c, dt);
                return;
            }

            Vector3 pos = c.Self.transform.position;
            int team = c.Self.Team;
            Tower targetTower = null;

            // akış soru: Bot çekirdek taşıyor mu?
            if (obj.CarriedBy(c.Self) != null)
            {
                // akış: En yakın boş kuleyi, yoksa rakip kuleyi seç
                targetTower = NearestTower(obj.Towers, pos, team, TowerFilter.Empty)
                    ?? NearestTower(obj.Towers, pos, team, TowerFilter.Enemy);
            }
            else
            {
                // akış: Yerdeki en yakın çekirdeği ara
                Core groundCore = NearestGroundCore(obj.Cores, pos);
                // akış soru: Yerde alınacak çekirdek var mı?
                if (groundCore != null)
                {
                    c.ObjectivePoint = groundCore.Position;
                    // akış: Çekirdeğe yürü
                    MoveTowards(c, groundCore.Position, dt);
                    return;
                }

                // akış: En yakın rakip kuleyi, yoksa kendi kulemizi seç
                targetTower = NearestTower(obj.Towers, pos, team, TowerFilter.Enemy)
                    ?? NearestTower(obj.Towers, pos, team, TowerFilter.Own);
            }

            // akış soru: Gidilecek kule var mı?
            if (targetTower == null)
            {
                // akış: Hedef kule yoksa rastgele yürü
                Wander(c, dt);
                return;
            }

            float stopRadius = targetTower.Radius * 0.7f;
            // akış soru: Bot kulenin yeterince içinde mi? | Yarıçapın %70'i içindeyse durup bekler
            if (HorizontalSqrDistance(pos, targetTower.Position) <= stopRadius * stopRadius)
            {
                // akış: Kule içinde dur ve bekle
                c.Mover.Stop();
                c.ObjectivePoint = targetTower.Position;
                return;
            }

            c.ObjectivePoint = targetTower.Position;
            // akış: Hedef kuleye yürü
            MoveTowards(c, targetTower.Position, dt);
        }

        /// <summary>Görev noktası yoksa veya ona 1 metre yaklaşıldıysa rastgele yeni bir yürünür nokta seçip botu oraya yönlendirir.</summary>
        /// <akış>Rastgele dolaş</akış>
        static void Wander(BotContext c, float dt)
        {
            // akış soru: Gidecek nokta yok mu, ya da oraya vardı mı? | 1 metreden yakınsa vardı sayılır
            if (!c.ObjectivePoint.HasValue || HorizontalSqrDistance(c.Self.transform.position, c.ObjectivePoint.Value) <= 1f)
            {
                // akış: Haritada rastgele yeni bir nokta seç
                c.ObjectivePoint = c.Grid.RandomWalkablePoint(c.Rng);
                c.Mover.Stop();
            }

            // akış: Oraya yürü
            MoveTowards(c, c.ObjectivePoint.Value, dt);
        }

        /// <summary>Botu hedef konuma yürütür; yol bulunamazsa görev noktasını sıfırlar, yol varken gideceği yöne baktırır.</summary>
        /// <akış>Hedefe yürü</akış>
        static void MoveTowards(BotContext c, Vector3 target, float dt)
        {
            // akış: Oraya yürü
            c.Mover.MoveTo(target);
            // akış soru: Yol bulunamadı mı?
            if (c.Mover.Failed)
            {
                // akış: Noktayı unut | Bir sonraki karede yenisi seçilir
                c.ObjectivePoint = null;
                return;
            }

            // akış soru: Yolda mı?
            if (c.Mover.HasPath)
                // akış: Gittiği yöne bak
                c.Aim.LookTowards(c.Mover.NextPoint, dt);
        }

        /// <summary>Verilen filtreye uyan en yakın kuleyi yatay mesafeye göre bulur.</summary>
        static Tower NearestTower(IReadOnlyList<Tower> towers, Vector3 pos, int myTeam, TowerFilter filter)
        {
            if (towers == null) return null;
            Tower best = null;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < towers.Count; i++)
            {
                Tower t = towers[i];
                if (t == null) continue;
                bool match = filter switch
                {
                    TowerFilter.Empty => t.IsEmpty,
                    TowerFilter.Enemy => t.OwnerTeam >= 0 && t.OwnerTeam != myTeam,
                    TowerFilter.Own => t.OwnerTeam == myTeam,
                    _ => false
                };
                if (!match) continue;
                float sqr = HorizontalSqrDistance(pos, t.Position);
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = t;
                }
            }
            return best;
        }

        /// <summary>Yerde duran en yakın çekirdeği yatay mesafeye göre bulur.</summary>
        static Core NearestGroundCore(IReadOnlyList<Core> cores, Vector3 pos)
        {
            if (cores == null) return null;
            Core best = null;
            float bestSqr = float.MaxValue;
            for (int i = 0; i < cores.Count; i++)
            {
                Core core = cores[i];
                if (core == null || !core.OnGround) continue;
                float sqr = HorizontalSqrDistance(pos, core.Position);
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = core;
                }
            }
            return best;
        }

        /// <summary>Yüksekliği yoksayarak iki nokta arasındaki yatay mesafenin karesini hesaplar; karekök almadan hızlı menzil kontrolü yapar.</summary>
        static float HorizontalSqrDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
