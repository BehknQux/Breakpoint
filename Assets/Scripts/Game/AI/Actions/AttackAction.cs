using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Görüşteki rakibe ateş ederken botu sağa sola kaydırarak (strafe) hareketli tutan saldırı eylemi.
    /// UtilityBrain bu eylemi seçtiğinde hareket için BotMover'ı, nişan ve ateş için BotAim'i çağırır.
    /// </summary>
    [CreateAssetMenu(menuName = "Breakpoint/Actions/Attack")]
    public sealed class AttackAction : BotAction
    {
        /// <summary>Sadece canlı ve görünür bir hedef varken bu eylemin seçilebilmesini sağlar.</summary>
        public override bool CanRun(BotContext c) => c.HasTarget;

        /// <summary>Botu hedefe dik yönde 0.6 hız çarpanıyla sağa sola kaydırır ve her 0.5-1.3 saniyede ya da engele takılınca yön değiştirir. Aynı anda BotAim üzerinden hedefe nişan alıp ateş eder.</summary>
        /// <akış>Saldır</akış>
        public override void Tick(BotContext c, float dt)
        {
            // akış soru: Hedef yok mu?
            if (!c.HasTarget) return;

            float now = Time.time;
            // akış soru: Sağa-sola kayma süresi doldu mu?
            if (now >= c.StrafeUntil)
            {
                // akış: Yön değiştir | 0.5 ile 1.3 saniye arası rastgele bir süre sonra yine değişir
                c.StrafeSide = -c.StrafeSide;
                c.StrafeUntil = now + 0.5f + (float)c.Rng.NextDouble() * 0.8f;
            }

            Vector3 toTarget = c.Target.transform.position - c.Self.transform.position;
            toTarget.y = 0f;
            // akış: Hedefin yanına doğru kay | Duvara takılırsa öbür yöne döner
            if (toTarget.sqrMagnitude > 0.0001f)
            {
                Vector3 dir = new Vector3(-toTarget.z, 0f, toTarget.x) * c.StrafeSide;
                if (!c.Mover.MoveDirection(dir, 0.6f, dt))
                    c.StrafeSide = -c.StrafeSide;
            }

            // akış: Nişan al, ateş et
            c.Aim.AimAndFire(c.Target, c.SeenSince, dt);
        }
    }
}
