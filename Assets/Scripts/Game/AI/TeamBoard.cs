using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Telsizden yapılabilecek takım çağrıları.</summary>
    public enum TeamEventKind { AllGood, NeedHelp, TowerUnderAttack, Pushing, Retreating }

    /// <summary>Tek bir telsiz çağrısı: gönderen, konum, zaman, duyulma ve geçerlilik anı; yardım çağrısında bilinen düşman.</summary>
    public struct TeamEvent
    {
        public TeamEventKind Kind;
        public Character Sender;
        public Vector3 Position;
        public float Time, VisibleAt, ExpiresAt;
        public Character Enemy;
        public Vector3 EnemyPosition;
    }

    /// <summary>
    /// Tek bir takımın ortak karar panosu (GDD 8.3.11).
    /// Her bot yaptığı işi ve hedef yerini telsiz gecikmesiyle panoya yazar; diğer botlar sahiplenme, kalabalık ve boşluk için burayı okur.
    /// </summary>
    public sealed class TeamBoard
    {
        struct Slot
        {
            public bool Valid;
            public string PackageId;
            public Vector3 Spot;
            public float VisibleAt;
        }

        sealed class BotEntry
        {
            public Character Bot;
            public Slot Active;
            public Slot Pending;
        }

        static readonly Dictionary<int, TeamBoard> Boards = new Dictionary<int, TeamBoard>();

        readonly Dictionary<Character, BotEntry> entries = new Dictionary<Character, BotEntry>();
        readonly Dictionary<(Character bot, Core core), float> reclaimBlockedUntil = new Dictionary<(Character, Core), float>();

        readonly List<TeamEvent> events = new List<TeamEvent>();

        TeamBoard() { }

        /// <summary>Çağrıyı telsiz gecikmesiyle yayınlar; aynı kişinin süren aynı çağrısı tazelenir, duyulma anı geri atılmaz.</summary>
        public void Raise(TeamEvent e, float now, float delay, float duration)
        {
            e.Time = now;
            e.VisibleAt = now + delay;
            for (int i = events.Count - 1; i >= 0; i--)
            {
                TeamEvent old = events[i];
                bool same = old.Sender == e.Sender && old.Kind == e.Kind;
                if (same && now < old.ExpiresAt) e.VisibleAt = Mathf.Min(e.VisibleAt, old.VisibleAt);
                if (same || now >= old.ExpiresAt) events.RemoveAt(i);
            }
            e.ExpiresAt = Mathf.Max(now, e.VisibleAt) + duration;
            events.Add(e);
        }

        /// <summary>Askerin duyduğu, başkasına ait en yakın geçerli çağrıyı verir; beceri düştükçe çağrı daha geç fark edilir.</summary>
        public bool TryRead(Character asker, TeamEventKind kind, float skill, float now, out TeamEvent found, float maxDist = float.MaxValue)
        {
            found = default;
            float lag = Mathf.Lerp(1.5f, 0f, skill);
            float bestSqr = float.MaxValue;
            foreach (TeamEvent e in events)
            {
                if (e.Kind != kind || e.Sender == asker || e.Sender == null || !e.Sender.Alive) continue;
                if (now < e.VisibleAt + lag || now >= e.ExpiresAt) continue;
                float sqr = PackageUtil.HorizontalSqrDistance(asker.transform.position, e.Position);
                if (sqr >= bestSqr || Mathf.Sqrt(sqr) > maxDist) continue;
                bestSqr = sqr;
                found = e;
            }
            return bestSqr < float.MaxValue;
        }

        /// <summary>Takımda süren (henüz duyulmamış olsa da) bir çağrı var mı.</summary>
        public bool HasActive(TeamEventKind kind, float now)
        {
            foreach (TeamEvent e in events)
                if (e.Kind == kind && now < e.ExpiresAt && e.Sender != null && e.Sender.Alive) return true;
            return false;
        }

        /// <summary>Verilen takımın ortak panosunu döndürür; yoksa oluşturur.</summary>
        public static TeamBoard For(int team)
        {
            if (!Boards.TryGetValue(team, out TeamBoard board))
            {
                board = new TeamBoard();
                Boards[team] = board;
            }
            return board;
        }

        /// <summary>Maç başında tüm takımların pano kayıtlarını temizler.</summary>
        public static void ClearAll()
        {
            foreach (var board in Boards.Values)
            {
                board.entries.Clear();
                board.reclaimBlockedUntil.Clear();
                board.events.Clear();
            }
            Boards.Clear();
        }

        /// <summary>Ölen botun kaydını siler; yeniden doğunca eski işi (ör. çekirdek sahipliği) panoda kalmasın.</summary>
        public void Remove(Character bot)
        {
            entries.Remove(bot);
            events.RemoveAll(e => e.Sender == bot);
        }

        /// <summary>Botun şu anki paketini ve hedef yerini panoya yazar; kayıt gecikme süresi dolunca diğerlerine görünür.</summary>
        /// <akış>Panoya yaz</akış>
        public void Post(Character bot, string packageId, Vector3 spot, float now, float delay = 0.5f)
        {
            if (bot == null || string.IsNullOrEmpty(packageId)) return;

            if (!entries.TryGetValue(bot, out BotEntry entry))
            {
                entry = new BotEntry { Bot = bot };
                entries[bot] = entry;
            }

            Promote(entry, now);

            // akış soru: Aynı paket ve yaklaşık aynı yer zaten beklemede mi?
            if (entry.Pending.Valid && entry.Pending.PackageId == packageId &&
                PackageUtil.HorizontalSqrDistance(entry.Pending.Spot, spot) <= 0.25f)
            {
                return;
            }
            // akış soru: Aynı paket ve yaklaşık aynı yer zaten yayında mı?
            if (!entry.Pending.Valid && entry.Active.Valid && entry.Active.PackageId == packageId &&
                PackageUtil.HorizontalSqrDistance(entry.Active.Spot, spot) <= 0.25f)
            {
                return;
            }

            entry.Pending = new Slot
            {
                Valid = true,
                PackageId = packageId,
                Spot = spot,
                VisibleAt = now + Mathf.Max(0f, delay),
            };
        }

        /// <summary>Görünür kayıtlardan asker dışında aynı paketi hedef yerin radius metre içinde yapan canlı bot sayısını döndürür.</summary>
        public int CountOthers(Character asker, string packageId, Vector3 spot, float radius, float now)
        {
            float radSqr = radius * radius;
            int count = 0;

            foreach (var entry in entries.Values)
            {
                if (entry.Bot == null || entry.Bot == asker || !entry.Bot.Alive) continue;
                Promote(entry, now);
                if (!entry.Active.Valid || entry.Active.PackageId != packageId) continue;
                if (PackageUtil.HorizontalSqrDistance(entry.Active.Spot, spot) <= radSqr)
                    count++;
            }
            return count;
        }

        /// <summary>Verilen iki paketten birini hedef yerin radius metre içinde yapan en az bir canlı görünür kayıt varsa true döndürür.</summary>
        public bool HasVisibleAny(Vector3 spot, float radius, float now, string packageIdA, string packageIdB)
        {
            float radSqr = radius * radius;
            foreach (var entry in entries.Values)
            {
                if (entry.Bot == null || !entry.Bot.Alive) continue;
                Promote(entry, now);
                if (!entry.Active.Valid) continue;
                if (entry.Active.PackageId != packageIdA && entry.Active.PackageId != packageIdB) continue;
                if (PackageUtil.HorizontalSqrDistance(entry.Active.Spot, spot) <= radSqr)
                    return true;
            }
            return false;
        }

        /// <summary>Başka bir canlı takım arkadaşı bu çekirdeği sahiplenmişse ve asker ondan çok daha yakın değilse true döndürür.</summary>
        /// <akış>Çekirdek başkasının mı?</akış>
        public bool ClaimedByOther(Character asker, Core core, float now)
        {
            if (asker == null || core == null) return false;

            Vector3 corePos = core.Position;
            Character owner = null;
            float ownerDistSqr = float.MaxValue;

            // akış tekrar: Görünür kayıtlarda bu çekirdeğin 2 m yakınında "pickcore" yapan en yakın canlı arkadaşı bul
            foreach (var entry in entries.Values)
            {
                if (entry.Bot == null || entry.Bot == asker || !entry.Bot.Alive) continue;
                Promote(entry, now);
                if (!entry.Active.Valid || entry.Active.PackageId != "pickcore") continue;
                if (PackageUtil.HorizontalSqrDistance(entry.Active.Spot, corePos) > 4f) continue;

                float dSqr = PackageUtil.HorizontalSqrDistance(entry.Bot.transform.position, corePos);
                if (dSqr < ownerDistSqr)
                {
                    ownerDistSqr = dSqr;
                    owner = entry.Bot;
                }
            }

            // akış soru: Çekirdeği sahiplenen başka biri yok mu?
            if (owner == null) return false;

            // akış soru: Askerin yakın zamanda devrettiği sahipliği 2 sn içinde geri alması engelli mi?
            if (reclaimBlockedUntil.TryGetValue((asker, core), out float blockedUntil) && now < blockedUntil)
                return true;

            float askerDist = PackageUtil.HorizontalDistance(asker.transform.position, corePos);
            float ownerDist = Mathf.Sqrt(ownerDistSqr);
            // akış soru: İsteyen bot mevcut sahipten yarı yarıya daha mı yakın?
            if (askerDist < ownerDist * 0.5f)
            {
                // akış: Sahiplik el değiştirir; eski sahip 2 sn boyunca geri alamaz
                reclaimBlockedUntil[(owner, core)] = now + 2f;
                return false;
            }
            return true;
        }

        /// <summary>Gecikme süresi dolmuş bekleyen kaydı görünür alana taşır.</summary>
        static void Promote(BotEntry entry, float now)
        {
            if (entry.Pending.Valid && now >= entry.Pending.VisibleAt)
            {
                entry.Active = entry.Pending;
                entry.Pending.Valid = false;
            }
        }
    }
}
