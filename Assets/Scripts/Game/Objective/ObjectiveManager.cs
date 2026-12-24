using System.Collections.Generic;
using System.Linq;
using Breakpoint.Telemetry;
using UnityEngine;

namespace Breakpoint.Game
{
    /// <summary>Çekirdekleri, kuleleri ve takımların görev puanlarını yönetir.</summary>
    // Botların hareketi ve hasarı işlendikten sonra kanalları kontrol et.
    [DefaultExecutionOrder(100)]
    public sealed class ObjectiveManager : MonoBehaviour
    {
        /// <summary>Haritadaki kuleler.</summary>
        public IReadOnlyList<Tower> Towers => towers;
        /// <summary>Yerdeki ve taşınan çekirdekler.</summary>
        public IReadOnlyList<Core> Cores => cores;
        /// <summary>Takımların görev puanları; dizi indisi takım numarasıdır.</summary>
        public float[] TeamPoints { get; private set; }

        /// <summary>Bir karakter çekirdeği kuleye yatırınca tetiklenir.</summary>
        public event System.Action<Character> CoreDeposited;
        /// <summary>Kule çalınınca eski sahip takım ve kalan geri sayımla tetiklenir.</summary>
        public event System.Action<int, float> TowerStolen;
        /// <summary>Her görev adımında ad (pickup, drop, plug, stealstart, steal, stealabort), karakter ve çekirdek ya da kule kimliğiyle tetiklenir; insan kaydı dinler.</summary>
        internal event System.Action<string, Character, int> Happened;

        /// <summary>Maç boyunca yer değiştirebilen kulelerin listesi.</summary>
        readonly List<Tower> towers = new List<Tower>();
        /// <summary>Kuleye yatırılana kadar haritada kalan çekirdekler.</summary>
        readonly List<Core> cores = new List<Core>();
        /// <summary>Karakterleri ve maç saatini sağlayan yönetici.</summary>
        MatchManager match;
        /// <summary>Yeni görev noktalarının seçildiği arena ızgarası.</summary>
        ArenaGrid grid;
        /// <summary>Görev süreleri, puanları ve mesafeleri.</summary>
        GameSettings settings;
        /// <summary>Yeni kule ve çekirdek yerlerini seçen sayı üreteci.</summary>
        System.Random rng;
        /// <summary>Görev nesnelerinin uzağında doğacağı takım merkezleri.</summary>
        Vector3[] avoid;
        /// <summary>Kule sahibinin rengini belirleyen takım materyalleri.</summary>
        Material[] teamMaterials;
        /// <summary>Kulelerdeki bir sonraki kanal sesinin çıkarılacağı zaman.</summary>
        readonly Dictionary<Tower, float> nextChannelSoundAt = new Dictionary<Tower, float>();
        /// <summary>Sıradaki çekirdeğe verilecek kimlik.</summary>
        int nextCoreId;

        /// <summary>Karakterin taşıdığı çekirdeği, eli boşsa null döndürür.</summary>
        public Core CarriedBy(Character c)
        {
            if (c == null) return null;
            foreach (var core in cores)
                if (core.Carrier == c) return core;
            return null;
        }

        /// <summary>Maçın görev puanlarını sıfırlar, kuleleri ve ilk çekirdekleri yerleştirir.</summary>
        public void Init(MatchManager match, ArenaGrid grid, GameSettings settings, System.Random rng, Vector3[] avoid, Material[] teamMaterials)
        {
            this.match = match;
            this.grid = grid;
            this.settings = settings;
            this.rng = rng;
            this.avoid = avoid;
            this.teamMaterials = teamMaterials;
            nextChannelSoundAt.Clear();
            TeamPoints = new float[avoid.Length];

            for (int i = 0; i < settings.towerCount; i++) CreateTower(i, SpawnPoint());

            // Towers are runtime obstacles, so include them in the walkability grid before spawning cores.
            grid.Build();

            for (int i = 0; i < settings.coreCount; i++) SpawnCore();
        }

        /// <summary>Test senaryosu için kuleleri ve çekirdekleri verilen yerlere, verilen sahip ve taşıyıcıyla kurar.</summary>
        public void InitCustom(MatchManager match, ArenaGrid grid, GameSettings settings, System.Random rng, int teamCount, Material[] teamMaterials,
            IReadOnlyList<TowerSpec> towerSpecs, IReadOnlyList<CoreSpec> coreSpecs, IReadOnlyList<Character> spawnedBots)
        {
            this.match = match;
            this.grid = grid;
            this.settings = settings;
            this.rng = rng;
            avoid = System.Array.Empty<Vector3>(); // senaryoda doğuş alanından kaçınma yok
            this.teamMaterials = teamMaterials;
            nextChannelSoundAt.Clear();
            TeamPoints = new float[Mathf.Max(2, teamCount)];

            for (int i = 0; i < (towerSpecs?.Count ?? 0); i++)
            {
                var spec = towerSpecs[i];
                var tower = CreateTower(i, TestScenario.ResolveWalkable(grid, spec.Position));
                if (spec.OwnerTeam >= 0)
                    tower.SetOwner(spec.OwnerTeam, teamMaterials[spec.OwnerTeam], spec.TimeLeft > 0f ? spec.TimeLeft : settings.cashoutTime);
            }

            // Test towers are also created after ArenaGrid.Awake().
            grid.Build();

            for (int i = 0; i < (coreSpecs?.Count ?? 0); i++)
            {
                var spec = coreSpecs[i];
                var core = CreateCore(TestScenario.ResolveWalkable(grid, spec.Position));
                if (spec.CarrierBotIndex >= 0 && spec.CarrierBotIndex < spawnedBots.Count)
                    core.PickUp(spawnedBots[spec.CarrierBotIndex]);
            }
        }

        /// <summary>Verilen yerde boş bir kule kurar.</summary>
        Tower CreateTower(int id, Vector3 position)
        {
            var root = new GameObject($"Tower {id}");
            root.transform.SetParent(transform, false);
            root.transform.position = position;
            var body = CreateVisual(root.transform, PrimitiveType.Cylinder, 1f, new Vector3(1.5f, 1f, 1.5f));
            var collider = root.AddComponent<CapsuleCollider>();
            collider.direction = 1;
            collider.center = Vector3.up;
            collider.radius = 0.75f;
            collider.height = 2f;
            var tower = root.AddComponent<Tower>();
            tower.Init(id, settings.towerRadius, body);
            towers.Add(tower);
            return tower;
        }

        /// <summary>Maç sürerken çekirdekleri, kule kanallarını ve geri sayımı ilerletir.</summary>
        /// <akış>Görev saati</akış>
        void Update()
        {
            // akış soru: Maç durdu mu?
            if (!match.Running) return;

            // akış tekrar: Haritadaki her çekirdek için
            foreach (var core in cores)
            {
                // akış: Çekirdeği işle | Alınır, taşınır ya da düşer
                UpdateCore(core);
            }

            float now = Time.time;
            float dt = Mathf.Min(Time.deltaTime, match.TimeLeft);
            // akış tekrar: Her kule için
            foreach (var tower in towers)
            {
                bool wasOccupied = !tower.IsEmpty;
                // akış: Yatırmayı veya çalmayı ilerlet
                UpdateChannel(tower, now);
                // akış soru: Kulenin sahibi var mı?
                if (!tower.IsEmpty)
                {
                    // akış: Sahibine puan yaz
                    ScoreTower(tower, wasOccupied ? dt : 0f);
                }
            }
        }

        /// <summary>Yerdeki çekirdeği uygun bir karaktere verir veya taşıyan ölünce yere bırakır.</summary>
        /// <akış>Çekirdek al ya da düşür</akış>
        void UpdateCore(Core core)
        {
            // akış soru: Çekirdek yerde mi?
            if (core.OnGround)
            {
                // akış tekrar: Çekirdeği alabilecek birini bulana kadar karakterlere bak
                foreach (var character in match.Characters)
                {
                    // akış soru: Karakter çekirdeği alamaz durumda mı? | Ölü, uzakta ya da eli doluysa geçilir
                    if (!character.Alive || !Within(character.transform.position, core.Position, settings.pickupRadius) || CarriedBy(character) != null)
                        continue;

                    // akış: Çekirdeği al
                    core.PickUp(character);
                    character.Emit(new CoreEvent { action = "picked", core_id = $"core-{core.Id}" });
                    Happened?.Invoke("pickup", character, core.Id);
                    break;
                }
                return;
            }

            var carrier = core.Carrier;
            // akış soru: Taşıyan hâlâ hayatta mı?
            if (carrier.Alive)
            {
                core.FollowCarrier();
                return;
            }

            // akış: Çekirdeği ölüm yerine bırak
            // a jumping human can die in the air, over water or over cover; bots must still reach the core
            Vector3 ground = carrier.transform.position;
            ground.y = 0f;
            core.Drop(grid.NearestWalkable(ground));
            carrier.Emit(new CoreEvent { action = "dropped", core_id = $"core-{core.Id}" });
            Happened?.Invoke("drop", carrier, core.Id);
        }

        /// <summary>Yatırma veya çalma kanalını başlatır, keser ya da tamamlar.</summary>
        /// <akış>Yatır ya da çal</akış>
        void UpdateChannel(Tower tower, float now)
        {
            var character = tower.Channeler;
            // akış soru: Kulede kanal açan kimse yok mu?
            if (character == null)
            {
                // akış: Kulede yatırabilecek ya da çalabilecek birini ara
                character = match.Characters.Find(c => CanChannel(c, tower) && c.LastHitAt < now);
                // akış soru: Uygun karakter yok mu?
                if (character == null) return;
                // akış: Kanalı başlat
                tower.Channeler = character;
                tower.ChannelStartedAt = now;
                if (!tower.IsEmpty) Happened?.Invoke("stealstart", character, tower.Id);
            }
            // akış soru: Kanal bozuldu mu? | Karakter artık kanal açamıyor ya da vuruldu
            else if (!CanChannel(character, tower) || character.LastHitAt >= tower.ChannelStartedAt)
            {
                tower.Channeler = null;
                if (!tower.IsEmpty) Happened?.Invoke("stealabort", character, tower.Id);
                return;
            }

            float duration = tower.IsEmpty ? settings.depositTime : settings.stealTime;
            // akış soru: Kanal hâlâ sürüyor mu?
            if (now - tower.ChannelStartedAt < duration)
            {
                // akış: Kanal sürerken belirli aralıkla kanal sesi çıkar
                if (!nextChannelSoundAt.TryGetValue(tower, out float nextSound) || now >= nextSound)
                {
                    nextChannelSoundAt[tower] = now + 0.5f;
                    PerceptionBus.RaiseSound(tower.Channeler, tower.Position, SoundKind.Channel);
                }
                return;
            }

            int team = character.Team;
            // akış soru: Çekirdek boş kuleye mi yatırılıyor?
            if (tower.IsEmpty)
            {
                // akış: Çekirdeği kuleye koy, geri sayımı başlat
                var core = CarriedBy(character);
                cores.Remove(core);
                Destroy(core.gameObject);
                tower.SetOwner(team, teamMaterials[team], settings.cashoutTime);
                character.Emit(new CoreEvent { action = "deposited", core_id = $"core-{core.Id}" });
                CoreDeposited?.Invoke(character);
                Happened?.Invoke("plug", character, tower.Id);
                return;
            }

            // akış: Geri sayımı koruyup kuleyi rakibe ver
            TowerStolen?.Invoke(tower.OwnerTeam, tower.TimeLeft);
            tower.SetOwner(team, teamMaterials[team], tower.TimeLeft);
            character.Emit(new TowerEvent { action = "stolen", tower_id = $"tower-{tower.Id}", points = 0f });
            Happened?.Invoke("steal", character, tower.Id);
        }

        /// <summary>Karakterin şu an açtığı yatırma ya da çalma kanalının doluluğu (0-1); kanal açmıyorsa 0. Bot puanlaması için.</summary>
        public float ChannelProgress(Character character)
        {
            foreach (var tower in towers)
            {
                if (tower == null || tower.Channeler != character) continue;
                float duration = tower.IsEmpty ? settings.depositTime : settings.stealTime;
                return duration > 0f ? Mathf.Clamp01((Time.time - tower.ChannelStartedAt) / duration) : 1f;
            }
            return 0f;
        }

        /// <summary>Karakterin kule yarıçapında olup kuleye yatırabileceğini veya kuleyi çalabileceğini kontrol eder.</summary>
        bool CanChannel(Character character, Tower tower)
        {
            return character.Alive && Within(character.transform.position, tower.Position, tower.Radius)
                && (tower.IsEmpty ? CarriedBy(character) != null : character.Team != tower.OwnerTeam);
        }

        /// <summary>Kule sahibine geçen sürenin puanını verir ve süre bitince kuleyi yeniler.</summary>
        /// <akış>Kule puanı</akış>
        void ScoreTower(Tower tower, float dt)
        {
            int owner = tower.OwnerTeam;
            // akış: Geri sayım puanını kule sahibine yaz
            if (tower.TimeLeft > 0f)
            {
                float elapsed = Mathf.Min(dt, tower.TimeLeft);
                TeamPoints[owner] += settings.coreValue * (1f - settings.finalShare) / settings.cashoutTime * elapsed;
                tower.Advance(elapsed);
            }

            // akış soru: Geri sayım sürüyor mu?
            if (tower.TimeLeft > 0f) return;

            // akış: Son ödülü ver, kuleyi taşı ve yeni çekirdek bırak
            float points = settings.coreValue * settings.finalShare;
            TeamPoints[owner] += points;
            TelemetryService.Emit(new TowerEvent
            {
                action = "cashed_out",
                tower_id = $"tower-{tower.Id}",
                points = points,
                match_id = match.MatchId,
                session_id = "",
                player_id = "",
                team_id = owner,
                sim_time = match.MatchElapsedTime,
            });
            if (tower.Channeler != null) Happened?.Invoke("stealabort", tower.Channeler, tower.Id); // the countdown ended first
            tower.SetOwner(-1, null, 0f);
            tower.transform.position = SpawnPoint(tower);
            Physics.SyncTransforms();
            grid.Build();
            SpawnCore();
        }

        /// <summary>Yürünebilir bir noktaya yeni bir çekirdek bırakır.</summary>
        void SpawnCore() => CreateCore(SpawnPoint());

        /// <summary>Verilen yerde yeni bir çekirdek kurar.</summary>
        Core CreateCore(Vector3 position)
        {
            int id = nextCoreId++;
            var root = new GameObject($"Core {id}");
            root.transform.SetParent(transform, false);
            root.transform.position = position;
            CreateVisual(root.transform, PrimitiveType.Cube, 0.2f, Vector3.one * 0.4f);
            var core = root.AddComponent<Core>();
            core.Init(id);
            cores.Add(core);
            return core;
        }

        /// <summary>Doğuşlardan ve kulelerden uzak yürünebilir bir yer arar; 50 denemede bulamazsa son yeri verir.</summary>
        Vector3 SpawnPoint(Tower movingTower = null)
        {
            Vector3 point = default;
            float minimum = settings.minSpawnDistance;
            for (int attempt = 0; attempt < 50; attempt++)
            {
                point = grid.RandomWalkablePoint(rng);
                if (avoid.Any(spawn => Within(spawn, point, minimum))) continue;
                if (towers.Any(tower => tower == movingTower ? tower.Position == point : Within(tower.Position, point, minimum))) continue;
                break;
            }
            return point;
        }

        /// <summary>İki konumun yatay mesafesinin yarıçapı aşıp aşmadığını kontrol eder.</summary>
        static bool Within(Vector3 a, Vector3 b, float radius)
        {
            var offset = a - b;
            offset.y = 0f;
            return offset.sqrMagnitude <= radius * radius;
        }

        /// <summary>Yalnızca görsel gövde oluşturur; kule çarpışması kök nesnededir.</summary>
        static Renderer CreateVisual(Transform parent, PrimitiveType shape, float height, Vector3 scale)
        {
            var visual = GameObject.CreatePrimitive(shape);
            var collider = visual.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            visual.transform.SetParent(parent, false);
            visual.transform.localPosition = Vector3.up * height;
            visual.transform.localScale = scale;
            return visual.GetComponent<Renderer>();
        }
    }
}
