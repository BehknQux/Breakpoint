using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Breakpoint.Telemetry;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>
    /// Tek bir maçın yaşam döngüsünü yönetir: 4 takımdaki botları oluşturup doğuş alanlarına yerleştirir, ölenleri yeniden doğurur ve süre bitince maçı sonlandırır.
    /// Her bot için Character ve UtilityBrain kurar; BotSenses rakipleri bulmak için buradaki Characters listesini okur.
    /// </summary>
    // Runs one match: spawns 4 teams of bots at their spawn pads, respawns the dead, ends on time.
    // Maçı kapatmadan önce görev puanının son karesini işle.
    [DefaultExecutionOrder(200)]
    public sealed class MatchManager : MonoBehaviour
    {
        /// <summary>Maç süresi, takım başı bot sayısı ve silah dengesi gibi kuralları sağlayan ayar varlığı.</summary>
        [SerializeField] GameSettings settings;
        /// <summary>Doğuş noktalarını hücreye çevirmek ve takımlar arası ulaşılabilirliği doğrulamak için kullanılan harita ızgarası.</summary>
        [SerializeField] ArenaGrid grid;
        /// <summary>4 takımın 3x3 metrelik doğuş alanlarının merkez konumları; dizi indisi takım numarasıdır.</summary>
        [SerializeField] Transform[] teamSpawns = new Transform[4]; // 3x3 pads, index = team
        /// <summary>Her takımın botlarını sahnede renkle ayırt etmek için kullanılan materyaller.</summary>
        [SerializeField] Material[] teamMaterials = new Material[4];
        /// <summary>Oluşturulan tüm botların UtilityBrain bileşenlerine verilecek ortak eylem varlıkları.</summary>
        [SerializeField] BotAction[] actions;
        /// <summary>Botlara sırayla dağıtılacak kişilik profilleri.</summary>
        [SerializeField] BotProfile[] profiles;

        /// <summary>Atanırsa yalnızca T1-1 botuna verilen hile profili; boş bırakılırsa maçta hileci bulunmaz.</summary>
        [Header("Cheat")]
        [Tooltip("Given to bot T1-1. Empty = no cheater.")]
        [SerializeField] Cheat cheat;

        /// <summary>Maçın bitmesine kalan saniye; Inspector'dan izlenir ve Update içinde geri sayılır.</summary>
        [Header("Runtime (read only)")]
        [SerializeField] float timeLeft;
        /// <summary>Her takımın maç boyunca rakip takımlardan aldığı toplam öldürme sayısı.</summary>
        [SerializeField] int[] teamKills = new int[4];

        /// <summary>Maçtaki tüm bot karakterlerinin canlı listesi; BotSenses düşman tararken burayı dolaşır.</summary>
        public readonly List<Character> Characters = new List<Character>();
        /// <summary>Bu maçı diğerlerinden ayıran benzersiz GUID kimliği.</summary>
        public string MatchId { get; private set; }
        /// <summary>Maçın şu an aktif olarak devam edip etmediğini bildirir; false olunca bot beyinleri durur.</summary>
        public bool Running { get; private set; }
        /// <summary>Maçın bitmesine kalan süreyi saniye cinsinden dışarıya verir.</summary>
        public float TimeLeft => timeLeft;
        /// <summary>Takımların öldürme sayıları (indeks = takım); geliştirici paneli skor göstermek için okur.</summary>
        public int[] TeamKills => teamKills;
        /// <summary>Maçın kulelerini, çekirdeklerini ve görev puanlarını yönetir.</summary>
        public ObjectiveManager Objective { get; private set; }

        /// <summary>Bot becerileri, tohumları ve doğuş konumları için maç genelinde kullanılan rastgele sayı üreteci.</summary>
        System.Random rng;
        /// <summary>Eksik profil adı uyarısının maç başına yalnızca bir kez yazılması için tutulan küme.</summary>
        readonly HashSet<string> warnedMissingProfiles = new HashSet<string>();

        /// <summary>Eylem ve profil atamalarını doğruladıktan sonra maç kimliğini üretir, doğuş alanlarının bağlantısını kontrol eder, tüm botları yaratır ve geri sayımı başlatır.</summary>
        /// <akış>Maç başlar</akış>
        void Start()
        {
            // akış soru: Ayarlar eksik mi? | İşler ve kişilikler atanmamışsa maç başlamaz
            if (actions == null || actions.Length == 0 || profiles == null || profiles.Length == 0)
            {
                Debug.LogError("[Match] Assign actions and profiles on MatchManager before starting.");
                return;
            }
            MatchId = Guid.NewGuid().ToString();
            TeamBoard.ClearAll(); SearchMap.ClearAll();
            rng = new System.Random(settings.seed != 0 ? settings.seed : Environment.TickCount);
            // The Arena scene has no TelemetryService object; create one so every match streams to Kafka.
            if (TelemetryService.Instance == null) new GameObject("Telemetry").AddComponent<TelemetryService>();
            // akış: Doğuş alanları birbirine ulaşıyor mu, kontrol et
            CheckSpawnsConnected();
            // akış tekrar: Her takımın her botu için
            for (int team = 0; team < teamSpawns.Length; team++)
            for (int i = 0; i < settings.botsPerTeam; i++)
                // akış: Botu yarat | Gövde, beyin ve kişilik takılır
                CreateBot(team, i);
            // akış: Kuleleri ve çekirdekleri yerleştir
            Objective = new GameObject("Objective").AddComponent<ObjectiveManager>();
            Objective.transform.SetParent(transform, true);
            Objective.Init(this, grid, settings, rng, teamSpawns.Select(spawn => spawn.position).ToArray(), teamMaterials);
            EmitMatchEvent(new MatchStartEvent
            {
                map = gameObject.scene.name,
                teams = teamSpawns.Length,
                players = Characters.Select(c => c.PlayerId).ToArray(),
                loadouts = Characters.Select(_ => "rifle").ToArray(),
                ab_group = "",
            });
            // akış: Herkesi doğuş alanına koy
            foreach (var c in Characters) c.Respawn(SpawnPoint(c.Team), FacingCenter(c.Team)); // after match_start
            // akış: Geri sayımı başlat
            timeLeft = settings.matchDuration;
            Running = true;
        }

        /// <summary>Maç sürerken kalan süreyi düşürür; süre sıfırlanınca maçı durdurup takım skorlarını konsola yazar.</summary>
        /// <akış>Maç saati</akış>
        void Update()
        {
            // akış soru: Maç durdu mu?
            if (!Running) return;
            // akış: Kalan süreyi azalt
            timeLeft -= Time.deltaTime;
            // akış soru: Süre bitti mi?
            if (timeLeft <= 0f)
            {
                // akış: Maçı bitir, kazananı seç | En çok puanı alan takım kazanır
                timeLeft = 0f;
                Running = false;
                int[] scores = Objective.TeamPoints.Select(Mathf.RoundToInt).ToArray();
                int best = scores.Max();
                EmitMatchEvent(new MatchEndEvent
                {
                    winner_team = best > 0 && scores.Count(score => score == best) == 1 ? Array.IndexOf(scores, best) : -1, // -1 = draw
                    scores = scores,
                    duration = settings.matchDuration,
                });
                Debug.Log($"[Match] {MatchId} ended. Kills per team: {string.Join(", ", teamKills)}. Points per team: {string.Join(", ", scores)}");
            }
        }

        /// <summary>Kapsül gövdesi, yön gösteren burun küpü, Character ve UtilityBrain bileşenleriyle tek bir bot kurup takım doğuş alanında hayata geçirir. İlk takımın ilk botuna (T1-1) atanmışsa Cheat profilini verir.</summary>
        void CreateBot(int team, int index)
        {
            var root = new GameObject($"Bot T{team + 1}-{index + 1}");
            var col = root.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0f, 0.8f, 0f); col.height = 1.6f; col.radius = 0.35f;

            var bodyMesh = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Destroy(bodyMesh.GetComponent<Collider>());
            bodyMesh.transform.SetParent(root.transform, false);
            bodyMesh.transform.localPosition = new Vector3(0f, 0.8f, 0f);
            bodyMesh.transform.localScale = new Vector3(0.7f, 0.8f, 0.7f);
            bodyMesh.GetComponent<Renderer>().sharedMaterial = teamMaterials[team];

            var nose = GameObject.CreatePrimitive(PrimitiveType.Cube); // shows facing direction
            Destroy(nose.GetComponent<Collider>());
            nose.transform.SetParent(root.transform, false);
            nose.transform.localPosition = new Vector3(0f, Character.EyeHeight, 0.4f);
            nose.transform.localScale = new Vector3(0.15f, 0.15f, 0.3f);
            nose.GetComponent<Renderer>().sharedMaterial = teamMaterials[team];

            var character = root.AddComponent<Character>();
            character.Init(team, $"bot-{team + 1}-{index + 1}", settings, MatchId);
            character.Died += OnDied;

            var personality = BotPersonality.Roll(rng, settings);
            string goalName = personality.Goal.ToString();
            var profile = profiles.FirstOrDefault(p => p != null && p.name == goalName);
            if (profile == null)
            {
                if (warnedMissingProfiles.Add(goalName))
                    Debug.LogWarning($"[Match] BotProfile '{goalName}' not found; falling back to '{profiles[0].name}'.");
                profile = profiles[0];
            }
            var cheatOrNull = team == 0 && index == 0 ? cheat : null;
            int seed = rng.Next();
            var brain = root.AddComponent<UtilityBrain>();
            brain.Init(character, this, grid, settings, actions, profile, cheatOrNull, personality, seed);
            Characters.Add(character);
        }

        /// <summary>Maça ait (oyuncuya ait olmayan) olayı gönderir: player_id boş, team_id -1.</summary>
        void EmitMatchEvent(TelemetryEvent e)
        {
            e.match_id = MatchId; e.session_id = ""; e.player_id = ""; e.team_id = -1;
            e.sim_time = Time.timeAsDouble;
            TelemetryService.Emit(e);
        }

        /// <summary>Bir karakter öldüğünde rakip takımın skorunu artırır ve kurban için gecikmeli yeniden doğuş başlatır.</summary>
        /// <akış>Ölüm ve yeniden doğuş</akış>
        void OnDied(Character victim, Character killer)
        {
            // akış soru: Rakip takım mı öldürdü? | Öyleyse öldüren takımın skoru artar
            if (killer != null && killer.Team != victim.Team) teamKills[killer.Team]++;
            // akış: Gecikmeli yeniden doğuşu başlat | Süre dolunca kendi doğuş alanına döner
            StartCoroutine(RespawnLater(victim));
        }

        /// <summary>Ayarlanan yeniden doğuş süresi kadar bekler ve maç hâlâ sürüyorsa botu kendi takımının doğuş alanında tekrar oyuna sokar.</summary>
        IEnumerator RespawnLater(Character c)
        {
            yield return new WaitForSeconds(settings.respawnDelay);
            if (Running) c.Respawn(SpawnPoint(c.Team), FacingCenter(c.Team));
        }

        /// <summary>Takımın doğuş merkezi etrafındaki 3x3 hücrelik alandan rastgele bir hücre merkezi döndürür.</summary>
        Vector3 SpawnPoint(int team)
        {
            Vector2Int cell = grid.Cell(teamSpawns[team].position);
            return ArenaGrid.Center(cell.x + rng.Next(-1, 2), cell.y + rng.Next(-1, 2));
        }

        /// <summary>Verilen takımın doğuş noktasından arena merkezine doğru bakan derece cinsinden yaw açısını hesaplar.</summary>
        float FacingCenter(int team)
        {
            Vector3 d = new Vector3(grid.Size / 2f, 0f, grid.Size / 2f) - teamSpawns[team].position;
            return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

        /// <summary>Harita düzenlemesiyle bir takımın duvarla kapalı kalıp kalmadığını anlamak için 1. takım doğuşundan diğer takımlara A* yolu arar ve ulaşılamıyorsa hata yazar.</summary>
        // Self-check: a map edit that walls a team in would silently break the match.
        void CheckSpawnsConnected()
        {
            var path = new List<Vector3>();
            for (int t = 1; t < teamSpawns.Length; t++)
                if (!grid.FindPath(teamSpawns[0].position, teamSpawns[t].position, path))
                    Debug.LogError($"[Match] Team {t + 1} spawn is not reachable from team 1 spawn. Check the Arena layout.");
        }
    }
}
