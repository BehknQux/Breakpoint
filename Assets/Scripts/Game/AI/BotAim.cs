using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Botun nişan alma, dönme ve ateş etme merkezi; Character.TurnTowards ile Character.Fire'ı çağıran tek sınıftır.
    /// UtilityBrain tarafından oluşturulur ve AttackAction, ChaseAction, FleeAction, DoObjectiveAction eylemlerince kullanılır.
    /// </summary>
    // Sole caller of Character.TurnTowards and Character.Fire.
    public sealed class BotAim
    {
        /// <summary>Botun 0 ile 1 arasındaki gerçek beceri seviyesi; tepki süresi, dönüş hızı ve nişan hatasını belirler ama telemetriye hiç gönderilmez.</summary>
        public float Skill { get; } // ground truth, never emitted

        /// <summary>Döndürülecek ve ateş ettirilecek bot gövdesi.</summary>
        readonly Character self;
        /// <summary>Tepki süresi, dönüş hızı, sapma ve ateş aralığı gibi nişan parametrelerini sağlayan ayar varlığı.</summary>
        readonly GameSettings settings;
        /// <summary>Bot hileliyse nişan ve tepki çarpanlarını uygulamak için kullanılan isteğe bağlı Cheat profili.</summary>
        readonly Cheat cheat;
        /// <summary>Bot içi küçük sapmalar ve atış dağılımı üretmek için kullanılan bota özel rastgele sayı üreteci.</summary>
        readonly System.Random rng;
        /// <summary>Botun beceri seviyesi ve %10 kişisel gürültüyle hesaplanmış temel tepki süresi, dönüş hızı ve nişan sapma açısı.</summary>
        readonly float baseReaction, baseTurnSpeed, baseAimError;

        /// <summary>Yeni bir hedef ilk kez görüldüğünde bunu fark edip tepki gürültüsünü yenilemek için tutulan son görülme zamanı.</summary>
        float lastSeenSince = float.NaN;
        /// <summary>Her yeni hedef tespitinde tepki süresine eklenen ±%15'lik rastgele çarpan; botun hep aynı milisaniyede ateş etmesini önler.</summary>
        float acquisitionNoise = 1f;
        /// <summary>Bir sonraki atışın yapılabileceği en erken oyun zamanı; ateş hızını sınırlar.</summary>
        float nextFire;
        /// <summary>Son atışın oyun zamanı; ilk atışa kadar negatif sonsuzdur.</summary>
        internal float LastFireTime { get; private set; } = float.NegativeInfinity;
        /// <summary>En son isabet eden atışın vurduğu karakter.</summary>
        public Character LastHit;
        /// <summary>En son isabet eden atışın oyun zamanı.</summary>
        public float LastHitTime = float.NegativeInfinity;
        readonly Dictionary<Character, float> lastHitByTarget = new Dictionary<Character, float>();

        /// <summary>Botun beceri değerini GameSettings aralıklarına yerleştirir ve her değerin üstüne ±%10 kişisel fark ekleyerek nişan profilini hazırlar.</summary>
        public BotAim(Character self, GameSettings settings, Cheat cheat, float skill, System.Random rng)
        {
            this.self = self;
            this.settings = settings;
            this.cheat = cheat;
            Skill = skill;
            this.rng = rng;

            // Per-bot noise on top of skill, so equal skill does not mean identical bots.
            baseReaction = Mathf.Lerp(settings.reactionTime.x, settings.reactionTime.y, skill) * Noise(0.1f);
            baseTurnSpeed = Mathf.Lerp(settings.turnSpeed.x, settings.turnSpeed.y, skill) * Noise(0.1f);
            baseAimError = Mathf.Lerp(settings.aimErrorDeg.x, settings.aimErrorDeg.y, skill) * Noise(0.1f);
        }

        /// <summary>Botu hedefe doğru döndürür; kalan açı 3 dereceden azsa, tepki süresi dolduysa ve silah hazırsa Gauss dağılımlı sapma ekleyerek ateş eder. Aktif bir Cheat varsa dönüş, tepki ve hata çarpanlarını uygular.</summary>
        public void AimAndFire(Character target, float seenSince, float dt) => AimAndFire(target, seenSince, dt, 1f);

        /// <summary>Hedefe dönüp ateş ederken nişan sapmasına verilen çarpanı da uygular.</summary>
        /// <akış>Nişan al, ateş et</akış>
        public void AimAndFire(Character target, float seenSince, float dt, float errorScale)
        {
            float now = Time.time;
            bool cheating = cheat != null && cheat.IsOn(now);
            float turnSpeed = baseTurnSpeed * (cheating ? cheat.turnScale : 1f);
            float reaction = baseReaction * (cheating ? cheat.reactionScale : 1f);
            float aimError = baseAimError * (cheating ? cheat.errorScale : 1f) * errorScale;

            // akış soru: Hedefi yeni mi gördü?
            if (seenSince != lastSeenSince)
            {
                // akış: Bu seferki tepki süresini belirle | Her yeni görüşte biraz farklı, insan gibi
                lastSeenSince = seenSince;
                acquisitionNoise = Noise(0.15f);
            }

            // akış: Hedefe doğru dön | Kendi dönüş hızıyla, hileciyse daha hızlı
            float remaining = self.TurnTowards(YawTo(target.transform.position), turnSpeed, dt);
            // akış soru: Hedefe dönük, tepki süresi geçmiş ve silah hazır mı?
            if (remaining < 3f && now >= seenSince + reaction * acquisitionNoise && now >= nextFire)
            {
                nextFire = now + settings.fireInterval;
                // akış: Ateş et | Atış hedefin biraz etrafına dağılır
                LastFireTime = now;
                Character hit = self.Fire(self.Yaw + Gaussian() * aimError, target);
                // akış soru: Atış bir karaktere isabet etti mi?
                if (hit != null)
                {
                    LastHit = hit;
                    LastHitTime = now;
                    lastHitByTarget[hit] = now;
                }
            }
        }

        /// <summary>Verilen karaktere belirtilen andan beri isabet eden bir atış olup olmadığını söyler.</summary>
        internal bool HitSince(Character target, float since) =>
            lastHitByTarget.TryGetValue(target, out float hitTime) && hitTime >= since;

        /// <summary>Ateş etmeden botun yüzünü verilen dünya noktasına doğru kendi dönüş hızıyla çevirir; 0.05 metreden yakın noktalarda gereksiz dönüşü atlar.</summary>
        public void LookTowards(Vector3 point, float dt)
        {
            Vector3 d = point - self.transform.position;
            d.y = 0f;
            if (d.sqrMagnitude < 0.05f * 0.05f) return;
            float turnSpeed = baseTurnSpeed * (cheat != null && cheat.IsOn(Time.time) ? cheat.turnScale : 1f);
            self.TurnTowards(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, turnSpeed, dt);
        }

        /// <summary>Botun konumundan verilen hedef noktasına yatay düzlemde bakmak için gereken derece cinsinden yaw açısını hesaplar.</summary>
        float YawTo(Vector3 p)
        {
            Vector3 d = p - self.transform.position;
            return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

        /// <summary>1 etrafında verilen oran kadar aşağı veya yukarı rastgele bir çarpan döndürür.</summary>
        float Noise(float spread) => 1f + (float)(rng.NextDouble() * 2 - 1) * spread;

        /// <summary>Box-Muller yöntemiyle ortalaması 0, standart sapması 1 olan normal dağılımlı sayı üretir; atışların merkeze yakın ama hafif dağınık gitmesini sağlar.</summary>
        float Gaussian()
        {
            double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
            return (float)(System.Math.Sqrt(-2.0 * System.Math.Log(u1)) * System.Math.Cos(2.0 * System.Math.PI * u2));
        }
    }
}
