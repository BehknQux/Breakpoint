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
    /// Her bot yaptığı işi ve hedef yerini telsiz gecikmesiyle panoya yazar; diğer botlar kalabalık ve boşluk için burayı okur. Takımın hedef çekirdeği de burada, gecikmesiz tutulur.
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
        Core targetCore;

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
                board.targetCore = null;
                board.events.Clear();
            }
            Boards.Clear();
        }

        /// <summary>Ölen botun kaydını siler; yeniden doğunca eski işi panoda kalmasın.</summary>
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

        /// <summary>Takımın tek hedef çekirdeği: canlı üyelere toplam uzaklığı en az olan yerdeki çekirdek. Hedef yerde kaldıkça ancak en az %25 yakını onun yerini alır.</summary>
        /// <akış>Takımın hedef çekirdeği</akış>
        public Core TargetCore(BotContext c)
        {
            var cores = c.Match.Objective?.Cores;
            if (cores == null) return null;

            Core best = null;
            float bestSum = float.MaxValue, currentSum = float.MaxValue;
            // akış tekrar: Yerdeki her çekirdek için | Canlı takım üyelerinin uzaklıklarını topla
            foreach (Core core in cores)
            {
                if (core == null || !core.OnGround) continue;
                float sum = 0f;
                foreach (var mate in c.Match.Characters)
                    if (mate != null && mate.Alive && mate.Team == c.Self.Team)
                        sum += PackageUtil.HorizontalDistance(mate.transform.position, core.Position);
                if (core == targetCore) currentSum = sum;
                if (sum >= bestSum) continue;
                bestSum = sum;
                best = core;
            }

            // akış soru: Eski hedef artık yerde değil mi, ya da yenisi en az %25 daha mı yakın?
            if (currentSum == float.MaxValue || bestSum <= currentSum * 0.75f) targetCore = best;
            return targetCore;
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
