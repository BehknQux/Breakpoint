using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Rakip gözden kaybolduğunda botu onun son görüldüğü konuma götüren takip eylemi.
    /// UtilityBrain tarafından seçilir; rota çizmek için BotMover'ı, o yöne bakmak için BotAim'i kullanır.
    /// </summary>
    [CreateAssetMenu(menuName = "Breakpoint/Actions/Chase")]
    public sealed class ChaseAction : BotAction
    {
        /// <summary>Şu an görünür hedef yokken ama hafızada son görülen bir konum varken bu eyleme izin verir.</summary>
        public override bool CanRun(BotContext c) => !c.HasTarget && c.HasLastSeen;

        /// <summary>Botu rakibin son görüldüğü noktaya doğru yürütüp o yöne baktırır; 1 metre mesafeye ulaşınca hafızadaki bu konumu silip durur.</summary>
        /// <akış>Kovala</akış>
        public override void Tick(BotContext c, float dt)
        {
            // akış soru: Son görüldüğü yer yok mu?
            if (!c.HasLastSeen) return;
            Vector3 dest = c.LastSeenPosition.Value;
            Vector3 d = dest - c.Self.transform.position;
            d.y = 0f;
            // akış soru: Son görüldüğü yere vardı mı? | 1 metreden yakınsa vardı sayılır
            if (d.sqrMagnitude <= 1f)
            {
                // akış: Orayı unut ve dur | Kart da silinir, yoksa sonraki taramada aynı yer geri gelir
                // shortcut: Faz 3'te Search paketi gelince boş yeri arama haritasına yazacak
                c.Memory.ForgetNear(dest, 1.5f);
                c.LastSeenPosition = null;
                c.Mover.Stop();
                return;
            }

            // akış: Oraya yürü
            c.Mover.MoveTo(dest);
            // akış: O yöne bak
            c.Aim.LookTowards(dest, dt);
        }
    }
}
