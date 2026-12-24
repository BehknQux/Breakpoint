using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Botun 3D nişan (yaw + pitch), tepme kontrolü, tetik disiplini ve ateş merkezi; Character.TurnTowards ile Character.Fire'ı çağıran tek sınıftır.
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

        /// <summary>Namlunun dikey açısı (derece, yukarı pozitif); yatay açı gövdenin Yaw'ıdır.</summary>
        public float Pitch { get; private set; }
        /// <summary>Tepme ve bastırma dahil anlık bakış açısı (FPS kamerasının gördüğü gerçek namlu yönü).</summary>
        public float ViewYaw => self.Yaw + viewSide;
        public float ViewPitch => Pitch + viewUp - pullDown + punch;

        /// <summary>Silahın biriken tepmesi (yukarı, yana), bu taramada tırmandığı toplam açı ve dağılımı.</summary>
        float kickUp, kickSide, climbed, bloom;
        /// <summary>Tepmenin birkaç kareye yayılmış görünen hali ve her atışın kısa ekran vuruşu.</summary>
        float viewUp, viewSide, punch;
        /// <summary>Elin aşağı bastırması.</summary>
        float pullDown;
        /// <summary>Tırmanışın ne kadarının bastırıldığı, elin harekete geçme gecikmesi ve çekiş hızı (derece/saniye).</summary>
        readonly float control, pullDelay, pullSpeed;
        /// <summary>Tetik bırakılmadan (toparlanmadan) atılan mermi sayısı ve ilkinin zamanı.</summary>
        int sprayShots;
        float sprayStart;
        const float PunchDegrees = 0.35f, PunchFade = 18f, ViewSmoothing = 28f, SwingPerShot = 0.45f;
        /// <summary>Seride kalan mermi ve yeni serinin başlayabileceği an.</summary>
        int burstLeft;
        float burstResumeAt;
        /// <summary>Hedefin elde kalan (gecikmeli) hız tahmini.</summary>
        Character tracked;
        Vector3 trackedPos, trackedVel;
        int trackedFrame = -1;

        /// <summary>Heves kaybı (1 - heves) ve bunun odak eksikliğiyle ölçeklenmiş hali; heves 1 iken ikisi de 0'dır.</summary>
        readonly float motivationDrop, unfocus;

        /// <summary>Botu insan oynuyor: AimAndFire ve LookTowards hiçbir şey yapmaz, gövdeyi yalnızca Drive çevirir ve ateşler.</summary>
        internal bool Human;
        /// <summary>İnsan oynarken botun bakmak isteyeceği yer; kayıt insanın baktığı yerle karşılaştırır.</summary>
        internal Vector3 WantedLook;

        /// <summary>Tam hevesli (etkisiz) nişan profili kurar.</summary>
        public BotAim(Character self, GameSettings settings, Cheat cheat, float skill, System.Random rng)
            : this(self, settings, cheat, skill, rng, 1f, 0.5f)
        {
        }

        /// <summary>Botun beceri değerini GameSettings aralıklarına yerleştirir ve her değerin üstüne ±%10 kişisel fark ekleyerek nişan profilini hazırlar.</summary>
        public BotAim(Character self, GameSettings settings, Cheat cheat, float skill, System.Random rng, float motivation, float focus)
        {
            motivationDrop = 1f - Mathf.Clamp01(motivation);
            unfocus = motivationDrop * (1f - Mathf.Clamp01(focus));
            this.self = self;
            this.settings = settings;
            this.cheat = cheat;
            Skill = skill;
            this.rng = rng;

            // Per-bot noise on top of skill, so equal skill does not mean identical bots.
            baseReaction = Mathf.Lerp(settings.reactionTime.x, settings.reactionTime.y, skill) * Noise(0.1f);
            baseTurnSpeed = Mathf.Lerp(settings.turnSpeed.x, settings.turnSpeed.y, skill) * Noise(0.1f);
            baseAimError = Mathf.Lerp(settings.aimErrorDeg.x, settings.aimErrorDeg.y, skill) * Noise(0.1f);
            control = Mathf.Clamp01(Mathf.Lerp(settings.recoilControl.x, settings.recoilControl.y, skill) * Noise(0.1f));
            pullDelay = Mathf.Lerp(settings.recoilDelay.x, settings.recoilDelay.y, skill) * Noise(0.2f);
            pullSpeed = Mathf.Lerp(8f, 16f, skill) * Noise(0.15f);
        }

        /// <summary>Botu hedefe doğru döndürür; hedef kabaca nişandaysa, tepki süresi dolduysa, silah hazırsa ve seri izin veriyorsa tepme ve dağılımla ateş eder. Aktif bir Cheat varsa dönüş, tepki ve hata çarpanlarını uygular.</summary>
        public void AimAndFire(Character target, float seenSince, float dt) => AimAndFire(target, seenSince, dt, 1f);

        /// <summary>Hedefe dönüp ateş ederken nişan sapmasına verilen çarpanı da uygular.</summary>
        /// <akış>Nişan al, ateş et</akış>
        public void AimAndFire(Character target, float seenSince, float dt, float errorScale)
        {
            if (Human) { WantedLook = target.transform.position; return; }
            float now = Time.time;
            bool cheating = cheat != null && cheat.IsOn(now);
            float turnSpeed = baseTurnSpeed * (cheating ? cheat.turnScale : 1f);
            float reaction = baseReaction * (cheating ? cheat.reactionScale : 1f);
            if (unfocus > 0f)
            {
                reaction *= 1f + 0.85f * unfocus;
                turnSpeed *= 1f - 0.45f * unfocus;
            }

            // akış soru: Hedefi yeni mi gördü?
            if (seenSince != lastSeenSince)
            {
                // akış: Bu seferki tepki süresini belirle | Her yeni görüşte biraz farklı, insan gibi
                lastSeenSince = seenSince;
                acquisitionNoise = Noise(0.15f);
            }

            Settle(now, dt);
            // akış: Hedefin gidişini izle | Yön değişimini geç fark eder, pro biraz önüne, acemi gerisine nişan alır
            Vector3 to = Track(target, dt) + Vector3.up * AimHeight() - self.Eye;
            float distance = new Vector2(to.x, to.z).magnitude;
            // akış: Namluyu yatay ve dikey hedefe çevir | Kendi dönüş hızıyla, hileciyse daha hızlı
            float remaining = self.TurnTowards(Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, turnSpeed, dt);
            Pitch = Mathf.MoveTowards(Pitch, Mathf.Atan2(to.y, distance) * Mathf.Rad2Deg, turnSpeed * 0.5f * dt);
            // akış: Tepmeyi bastır | Kısa bir gecikmeden sonra namluyu aşağı çeker; sağa sola kaymayı kovalamaz
            Compensate(now, dt);

            // Wide for novices, tight for pros; never tighter than the body itself looks at this distance.
            float tolerance = Mathf.Max(Mathf.Lerp(15f, 4f, Skill), Mathf.Atan2(0.3f, distance) * Mathf.Rad2Deg);
            if (unfocus > 0f) tolerance *= 1f + 0.55f * unfocus;
            // akış soru: Hedef kabaca nişanda, tepki süresi geçmiş, silah hazır ve seri arası bitmiş mi?
            if (remaining < tolerance && now >= seenSince + reaction * acquisitionNoise && now >= nextFire && now >= burstResumeAt)
            {
                // akış soru: Yeni bir seri mi başlıyor? (Yakında başlayan tarama hedef uzaklaşınca kontrollü taramaya döner)
                if (burstLeft <= 0 || now - LastFireTime > 1f)
                    burstLeft = BurstLength(distance);
                nextFire = now + settings.fireInterval;
                if (sprayShots++ == 0) sprayStart = now;
                // akış: Ateş et | Tepme ve dağılım atışı nişandan saptırır
                float cheatScale = cheating ? cheat.errorScale : 1f;
                float sigma = (baseAimError * 0.5f + bloom) * cheatScale * errorScale;
                if (unfocus > 0f) sigma *= 1f + 0.90f * unfocus;
                LastFireTime = now;
                Character hit = self.Fire(ViewYaw + Gaussian() * sigma, target, ViewPitch + Gaussian() * sigma);
                // akış: Silah geri teper | İlk mermiler yukarı tırmandırır, sonra namlu sağa sola salınır
                Kick(cheatScale);
                // akış soru: Seri bitti mi?
                if (--burstLeft <= 0)
                    // akış: Kısa nefes ver, tepme toparlansın
                    burstResumeAt = unfocus > 0f
                        ? now + Mathf.Lerp(0.4f, 0.25f, Skill) * Noise(0.15f) * (1f + 0.50f * unfocus)
                        : now + Mathf.Lerp(0.4f, 0.25f, Skill) * Noise(0.15f);
                // akış soru: Atış bir karaktere isabet etti mi?
                if (hit != null)
                {
                    LastHit = hit;
                    LastHitTime = now;
                    lastHitByTarget[hit] = now;
                }
            }
        }

        /// <summary>Bir merminin tepmesini ve dağılımını ekler.</summary>
        void Kick(float scale)
        {
            float rise = Mathf.Min((sprayShots <= settings.recoilClimbShots ? settings.recoilPitch : settings.recoilLatePitch) * Noise(0.15f) * scale,
                                   Mathf.Max(0f, settings.recoilMaxClimb - climbed));
            climbed += rise;
            kickUp += rise;
            kickSide = sprayShots <= settings.recoilClimbShots
                ? kickSide + (Noise(1f) - 1f) * 0.1f * scale
                : settings.recoilYaw * Mathf.Sin((sprayShots - settings.recoilClimbShots) * SwingPerShot) * scale;
            punch += PunchDegrees * scale;
            bloom = Mathf.Min(settings.spreadMax, bloom + settings.spreadPerShot);
        }

        /// <summary>İnsanın fare hareketi (derece, yukarı pozitif) ve tetiğiyle gövdeyi çevirir, botla aynı tepme ve dağılımla ateş eder.</summary>
        internal void Drive(Vector2 look, bool trigger, float dt)
        {
            float now = Time.time;
            self.TurnTowards(self.Yaw + look.x, 360f, 1f); // instant
            // as RecoilRange: pulling down eats the recoil first, so releasing does not drop below where you started
            float eaten = look.y < 0f ? Mathf.Min(-look.y, kickUp) : 0f;
            kickUp -= eaten;
            Pitch = Mathf.Clamp(Pitch - pullDown + look.y + eaten, -80f, 80f);
            pullDown = 0f; // what the bot was holding down at takeover is now plain pitch
            Settle(now, dt);
            if (!trigger || now < nextFire) return;

            nextFire = now + settings.fireInterval;
            if (sprayShots++ == 0) sprayStart = now;
            LastFireTime = now;
            Character hit = self.Fire(ViewYaw + Gaussian() * bloom, null, ViewPitch + Gaussian() * bloom);
            Kick(1f);
            if (hit == null) return;
            LastHit = hit;
            LastHitTime = now;
            lastHitByTarget[hit] = now;
        }

        /// <summary>Taramalı tüfek seri uzunluğu: yalnız acemi kesintisiz tarar; diğerleri yakında 10-18, orta 6-10, pro ortada 5-8, uzakta 4-6 mermi tarar (tek tek sıkma yok).</summary>
        int BurstLength(float distance)
        {
            if (Skill < 0.3f) return int.MaxValue;
            if (distance < 10f) return rng.Next(10, 19);
            if (Skill < 0.7f) return rng.Next(6, 11);
            return distance < 16f ? rng.Next(5, 9) : rng.Next(4, 7);
        }

        /// <summary>Nişan alınan yükseklik (ayaktan metre): acemi gövde ortası, orta üst gövde, pro kafa hizası.</summary>
        float AimHeight() => Skill < 0.3f ? 0.8f : Skill < 0.7f ? 1.1f : Mathf.Lerp(1.22f, 1.4f, (Skill - 0.7f) / 0.3f);

        /// <summary>Hedefin konumunu, tepki süresi kadar geriden gelen hız tahminiyle kaydırır; ani dönüşte nişan taşar, sonra toparlar.</summary>
        Vector3 Track(Character target, float dt)
        {
            Vector3 pos = target.transform.position;
            if (target != tracked || Time.frameCount - trackedFrame > 1)
            {
                if (target != tracked) { burstLeft = 0; burstResumeAt = 0f; }
                tracked = target;
                trackedVel = Vector3.zero;
            }
            else if (dt > 0f)
            {
                Vector3 velocity = Vector3.ClampMagnitude((pos - trackedPos) / dt, settings.moveSpeed * 2f);
                trackedVel = Vector3.Lerp(trackedVel, velocity, 1f - Mathf.Exp(-dt / baseReaction));
            }
            trackedPos = pos;
            trackedFrame = Time.frameCount;
            return pos + trackedVel * Mathf.Lerp(-0.12f, 0.04f, Skill);
        }

        /// <summary>Bakış emri yokken de tepmeyi toparlar.</summary>
        public void TickSettle(float now, float dt) => Settle(now, dt);

        /// <summary>Tepmeyi görünen açıya yayar; tetik bırakılmışsa tepme, dağılım ve bastırmayı toparlar.</summary>
        void Settle(float now, float dt)
        {
            if (now - LastFireTime > settings.fireInterval * 1.2f)
            {
                float back = settings.recoilRecovery * dt;
                kickUp = Mathf.MoveTowards(kickUp, 0f, back);
                kickSide = Mathf.MoveTowards(kickSide, 0f, back);
                climbed = Mathf.MoveTowards(climbed, 0f, back);
                bloom = Mathf.MoveTowards(bloom, 0f, back);
                if (climbed == 0f) sprayShots = 0;
            }
            float blend = 1f - Mathf.Exp(-ViewSmoothing * dt);
            viewUp = Mathf.Lerp(viewUp, kickUp, blend);
            viewSide = Mathf.Lerp(viewSide, kickSide, blend);
            punch *= Mathf.Exp(-PunchFade * dt);
            // the hand never ends up below where it started once the muzzle settles
            pullDown = Mathf.Min(pullDown, viewUp);
        }

        /// <summary>Gecikme dolunca namluyu yükseldiği kadar aşağı çeker; beceri yüksekse erken, hızlı ve tama yakın.</summary>
        void Compensate(float now, float dt)
        {
            if (sprayShots == 0 || now - sprayStart < pullDelay) return;
            pullDown = Mathf.MoveTowards(pullDown, viewUp * control, pullSpeed * dt);
        }

        /// <summary>Verilen karaktere belirtilen andan beri isabet eden bir atış olup olmadığını söyler.</summary>
        internal bool HitSince(Character target, float since) =>
            lastHitByTarget.TryGetValue(target, out float hitTime) && hitTime >= since;

        /// <summary>Ateş etmeden botun yüzünü verilen dünya noktasına doğru kendi dönüş hızıyla çevirir; hedefe 18° kala yavaşlar, 3.5°'den küçük farkta ve 0.05 metreden yakın noktalarda dönmez.</summary>
        public void LookTowards(Vector3 point, float dt)
        {
            if (Human) { WantedLook = point; return; }
            Settle(Time.time, dt);
            Vector3 d = point - self.transform.position;
            d.y = 0f;
            if (d.sqrMagnitude < 0.05f * 0.05f) return;
            float turnSpeed = baseTurnSpeed * (cheat != null && cheat.IsOn(Time.time) ? cheat.turnScale : 1f);
            if (unfocus > 0f) turnSpeed *= 1f - 0.45f * unfocus;
            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float remaining = Mathf.Abs(Mathf.DeltaAngle(self.Yaw, yaw));
            if (remaining >= 3.5f) // deadzone: no twitching on tiny corrections
                self.TurnTowards(yaw, turnSpeed * Mathf.Clamp(remaining / 18f, 0.2f, 1f), dt);

            // Crosshair placement: pros hold head height, novices let the muzzle sag and wander.
            float height = Mathf.Lerp(0.85f, Character.EyeHeight, Skill);
            float ready = Mathf.Atan2(height - Character.EyeHeight, Mathf.Max(6f, d.magnitude)) * Mathf.Rad2Deg
                          + (Mathf.PerlinNoise(Time.time * 0.25f, baseReaction * 100f) - 0.5f) * 5f * (1f - Skill);
            Pitch = Mathf.MoveTowards(Pitch, ready, Mathf.Lerp(20f, 180f, Skill) * dt);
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
