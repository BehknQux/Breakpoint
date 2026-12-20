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
        /// <summary>Bot prefabı; atanmamışsa veya batch modda kapsül fallback kullanılır.</summary>
        [SerializeField] GameObject botPrefab;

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

        /// <summary>Botun takımı skorca belirgin biçimde geride mi (rekabetçilik kancası için).</summary>
        public bool IsTeamLosing(int team)
        {
            float[] points = Objective != null ? Objective.TeamPoints : null;
            bool scored = false;
            if (points != null)
            {
                for (int i = 0; i < points.Length; i++)
                    if (points[i] != 0f) scored = true;
                if (team >= 0 && team < points.Length)
                    for (int i = 0; i < points.Length; i++)
                        if (i != team && points[i] > points[team] + 150f) return true;
            }
            // Görev puanı işlemiyorsa (görev kapalı ya da henüz kimse puan almadı) öldürme farkına bak.
            if (Objective != null && scored) return false;
            if (team < 0 || team >= teamKills.Length) return false;
            for (int i = 0; i < teamKills.Length; i++)
                if (i != team && teamKills[i] > teamKills[team] + 3) return true;
            return false;
        }

        /// <summary>Süren maçın kural ayarları.</summary>
        public GameSettings Settings => activeSettings != null ? activeSettings : settings;
        /// <summary>Maçın harita ızgarası.</summary>
        public ArenaGrid Grid => grid;

        /// <summary>Ölen botların yeniden doğup doğmayacağı; test senaryoları kapatabilir.</summary>
        bool respawnEnabled = true;

        /// <summary>Bot becerileri, tohumları ve doğuş konumları için maç genelinde kullanılan rastgele sayı üreteci.</summary>
        System.Random rng;

        /// <summary>False ise sahne açılınca normal maç başlamaz.</summary>
        public bool AutoStartNormalMatch { get; set; } = true;
        /// <summary>Spec ile başlatılan maç bitince sonucu bildirir.</summary>
        public event Action<MatchResult> MatchFinished;
        /// <summary>Spec maçında sim_time maç başından, diğerlerinde oyun başından sayılır.</summary>
        public double MatchElapsedTime => matchStartTime > 0d ? Math.Max(0d, Time.timeAsDouble - matchStartTime) : Time.timeAsDouble;

        /// <summary>Süren maçın ayarları: normal maçta settings, spec maçında onun çalışma kopyası.</summary>
        GameSettings activeSettings;
        /// <summary>Süren spec maçı; normal maç ve senaryoda null.</summary>
        MatchSpec currentSpec;
        double matchStartTime;
        System.Diagnostics.Stopwatch matchWallClock;
        long emittedAtStart;
        /// <summary>Spec maçının oyuncu toplamları, spec.players sırasıyla.</summary>
        readonly List<PlayerMatchResult> playerResults = new List<PlayerMatchResult>();
        readonly Dictionary<Character, PlayerMatchResult> resultByCharacter = new Dictionary<Character, PlayerMatchResult>();
        readonly Dictionary<Character, float> damageByCharacter = new Dictionary<Character, float>();

        /// <summary>Komut satırında --queue veya --worker-port varsa ekransız yürütücüyü ekler.</summary>
        void Awake()
        {
            activeSettings = settings;
            if (!HeadlessMatchRunner.Requested) return;
            AutoStartNormalMatch = false;
            gameObject.AddComponent<HeadlessMatchRunner>();
        }

        /// <summary>Sahne açılınca normal maçı başlatır.</summary>
        void Start()
        {
            if (AutoStartNormalMatch && GetComponent<HeadlessMatchRunner>() == null) StartNormalMatch();
        }

        /// <summary>Maç kimliğini üretir, doğuş alanlarının bağlantısını kontrol eder, tüm botları yaratır ve geri sayımı başlatır.</summary>
        /// <akış>Maç başlar</akış>
        public void StartNormalMatch()
        {
            ClearMatch();
            RestoreArenaBlocks();
            respawnEnabled = true;
            MatchId = Guid.NewGuid().ToString();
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

        /// <summary>Spec'teki oyuncu ve kurallarla maçı kurar; GameSettings varlığı değiştirilmez, kopyası kullanılır.</summary>
        public void StartMatchFromSpec(MatchSpec spec)
        {
            ClearMatch();
            RestoreArenaBlocks();
            respawnEnabled = true;
            currentSpec = spec;

            activeSettings = Instantiate(settings);
            if (spec.match_duration_s > 0f) activeSettings.matchDuration = spec.match_duration_s;
            if (spec.tower_countdown_s > 0f) activeSettings.cashoutTime = spec.tower_countdown_s;
            activeSettings.enableObjective = spec.enable_objective;
            if (spec.position_hz >= 0f) activeSettings.positionEventsPerSecond = spec.position_hz;
            BotPackages.MethodsEnabled = activeSettings.enableMethods;

            MatchId = string.IsNullOrEmpty(spec.match_id) ? Guid.NewGuid().ToString() : spec.match_id;
            rng = new System.Random(spec.seed != 0 ? spec.seed : Environment.TickCount);
            if (TelemetryService.Instance == null) new GameObject("Telemetry").AddComponent<TelemetryService>();
            TelemetryService.SetWorldContext(spec.world_id ?? "", spec.sim_day);
            matchStartTime = Time.timeAsDouble;
            matchWallClock = System.Diagnostics.Stopwatch.StartNew();
            emittedAtStart = TelemetryService.Instance?.Emitted ?? 0;

            CheckSpawnsConnected();
            foreach (var player in spec.players) CreateSpecBot(player);

            Objective = new GameObject("Objective").AddComponent<ObjectiveManager>();
            Objective.transform.SetParent(transform, true);
            Objective.Init(this, grid, activeSettings, rng, teamSpawns.Select(spawn => spawn.position).ToArray(), teamMaterials);
            Objective.CoreDeposited += OnCoreDeposited;
            Objective.TowerStolen += OnTowerStolen;

            EmitMatchEvent(new MatchStartEvent
            {
                map = gameObject.scene.name,
                teams = teamSpawns.Length,
                players = Characters.Select(c => c.PlayerId).ToArray(),
                loadouts = Characters.Select(_ => "rifle").ToArray(),
                ab_group = "",
            });
            foreach (var c in Characters) c.Respawn(SpawnPoint(c.Team), FacingCenter(c.Team)); // after match_start
            timeLeft = activeSettings.matchDuration;
            Running = true;
        }

        /// <summary>Spec'teki oyuncu için gövde, beyin ve kişilik kurar; maç toplamlarını dinlemeye başlar.</summary>
        void CreateSpecBot(PlayerSpec player)
        {
            int team = Mathf.Clamp(player.team_id, 0, teamSpawns.Length - 1);
            int index = Characters.Count(c => c.Team == team);
            string playerId = string.IsNullOrEmpty(player.player_id) ? $"bot-{team + 1}-{index + 1}" : player.player_id;
            var character = CreateBody(team, index, playerId, player.session_id);
            if (!character.TryGetComponent(out UtilityBrain brain)) brain = character.gameObject.AddComponent<UtilityBrain>();

            float skill = Mathf.Clamp01(player.skill);
            SkillTier tier = skill < 0.3f ? SkillTier.Novice : skill < 0.7f ? SkillTier.Mid : SkillTier.Pro;
            var personality = new BotPersonality(tier, skill, player.ToGoal(), player.ToMethod(),
                player.motivation, player.patience, player.focus, player.competitiveness);
            brain.Init(character, this, grid, activeSettings, null, personality, rng.Next());
            Characters.Add(character);

            var result = new PlayerMatchResult { player_id = playerId, team_id = team };
            playerResults.Add(result);
            resultByCharacter[character] = result;
            character.Damaged += OnSpecDamaged;
            character.Died += OnSpecDied;
        }

        /// <summary>Rakibe verilen hasarı saldıranın toplamına ekler.</summary>
        void OnSpecDamaged(Character victim, Character attacker, float amount)
        {
            if (!Running || attacker == null || attacker.Team == victim.Team || !resultByCharacter.ContainsKey(attacker)) return;
            damageByCharacter.TryGetValue(attacker, out float total);
            damageByCharacter[attacker] = total + amount;
        }

        /// <summary>Ölümü kurbana, rakip öldürmeyi katile yazar.</summary>
        void OnSpecDied(Character victim, Character killer)
        {
            if (!Running) return;
            if (resultByCharacter.TryGetValue(victim, out var dead)) dead.deaths++;
            if (killer != null && killer.Team != victim.Team && resultByCharacter.TryGetValue(killer, out var winner)) winner.kills++;
        }

        void OnCoreDeposited(Character character)
        {
            if (resultByCharacter.TryGetValue(character, out var result)) result.cores_deposited++;
        }

        /// <summary>Kule geri sayımın sonuna doğru çalınırsa eski sahip takımın her oyuncusuna towers_lost_late yazar.</summary>
        void OnTowerStolen(int previousOwnerTeam, float remaining)
        {
            if (remaining > Mathf.Min(15f, activeSettings.cashoutTime * 0.35f)) return;
            foreach (var result in playerResults)
                if (result.team_id == previousOwnerTeam) result.towers_lost_late++;
        }

        /// <summary>Biten spec maçının özetini hazırlar.</summary>
        MatchResult BuildResult(int winnerTeam, int[] scores)
        {
            foreach (var pair in damageByCharacter)
                resultByCharacter[pair.Key].damage_dealt = Mathf.RoundToInt(pair.Value);
            return new MatchResult
            {
                match_id = MatchId,
                world_id = currentSpec.world_id ?? "",
                sim_day = currentSpec.sim_day,
                winner_team = winnerTeam,
                scores = scores,
                duration_s = activeSettings.matchDuration,
                wall_seconds = (float)matchWallClock.Elapsed.TotalSeconds,
                events_emitted = (TelemetryService.Instance?.Emitted ?? 0) - emittedAtStart,
                players = playerResults.ToArray(),
            };
        }

        /// <summary>Süren maçı ya da senaryoyu botları, görev nesneleri ve takım hafızasıyla birlikte siler.</summary>
        public void ClearMatch()
        {
            StopAllCoroutines();
            Running = false;
            // Destroy kare sonunda işler; eski botlar bu karede çalışmasın ve ışına takılmasın diye önce kapat.
            // PerceptionBus.Clear çağrılmaz: beyinler OnDestroy'da kendi aboneliklerini bırakır.
            foreach (var c in Characters)
                if (c != null) { c.gameObject.SetActive(false); Destroy(c.gameObject); }
            Characters.Clear();
            if (Objective != null) { Objective.gameObject.SetActive(false); Destroy(Objective.gameObject); }
            Objective = null;
            TeamBoard.ClearAll(); SearchMap.ClearAll();
            Array.Clear(teamKills, 0, teamKills.Length);

            if (activeSettings != null && activeSettings != settings) Destroy(activeSettings);
            activeSettings = settings;
            currentSpec = null;
            matchStartTime = 0d;
            playerResults.Clear(); resultByCharacter.Clear(); damageByCharacter.Clear();
            TelemetryService.SetWorldContext("", 0);
        }

        /// <summary>Senaryo için kurulan test odasının kökü.</summary>
        GameObject testRoomRoot;
        /// <summary>Test odası açıkken gizlenen arena engelleri ("Blocks").</summary>
        GameObject hiddenBlocks;

        /// <summary>Arena engellerini gizleyip 24x24 m'lik (20..44) test odasını kurar; FullArena normal arenaya döner.</summary>
        void SetupTestRoom(TestRoomLayout layout)
        {
            if (layout == TestRoomLayout.FullArena) { RestoreArenaBlocks(); return; }
            // DestroyImmediate: Destroy kare sonuna kalır ve eski duvarlar yeni ızgaraya girer.
            if (testRoomRoot != null) DestroyImmediate(testRoomRoot);
            if (hiddenBlocks == null) hiddenBlocks = GameObject.Find("Blocks");
            if (hiddenBlocks != null) hiddenBlocks.SetActive(false);

            testRoomRoot = new GameObject("TestRoom");
            AddWall(19.5f, 32f, 1f, 26f);
            AddWall(44.5f, 32f, 1f, 26f);
            AddWall(32f, 19.5f, 26f, 1f);
            AddWall(32f, 44.5f, 26f, 1f);
            switch (layout)
            {
                case TestRoomLayout.CenterCover:
                    AddWall(32f, 29f, 2f, 2f);
                    AddWall(32f, 35f, 2f, 2f);
                    break;
                case TestRoomLayout.CornerWall:
                    AddWall(32f, 32f, 6f, 1f);
                    AddWall(29.5f, 29.5f, 1f, 6f);
                    break;
                case TestRoomLayout.SplitWall:
                    AddWall(32f, 32f, 1f, 10f);
                    break;
            }
            Physics.SyncTransforms();
            grid.SetPlayableBounds(20, 20, 44, 44);
        }

        /// <summary>Test odasına 2.5 m yüksekliğinde bir duvar bloğu ekler.</summary>
        void AddWall(float x, float z, float sizeX, float sizeZ)
        {
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.transform.SetParent(testRoomRoot.transform, false);
            wall.transform.position = new Vector3(x, 1.25f, z);
            wall.transform.localScale = new Vector3(sizeX, 2.5f, sizeZ);
        }

        /// <summary>Test odasını siler, arena engellerini geri açar ve ızgarayı tüm arena için yeniden kurar.</summary>
        void RestoreArenaBlocks()
        {
            if (testRoomRoot != null) { DestroyImmediate(testRoomRoot); testRoomRoot = null; }
            if (hiddenBlocks != null) hiddenBlocks.SetActive(true);
            Physics.SyncTransforms();
            grid.ClearPlayableBounds();
        }

        /// <summary>Süren maçı silip verilen test senaryosunu kurar. match_start olayı gönderilmez; maç kimliği "test-" ile başlar.</summary>
        public void StartScenario(TestScenario scenario)
        {
            ClearMatch();
            SetupTestRoom(scenario.RoomLayout);
            MatchId = "test-" + scenario.Id + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            respawnEnabled = scenario.RespawnEnabled;
            rng = new System.Random(scenario.Seed != 0 ? scenario.Seed : 42);

            foreach (var spec in scenario.Bots)
            {
                int index = Characters.Count(c => c.Team == spec.Team);
                var character = CreateBody(spec.Team, index, string.IsNullOrEmpty(spec.Id) ? $"bot-{spec.Team + 1}-{index + 1}" : spec.Id);
                if (spec.Mode == BotMode.Active)
                {
                    if (!character.TryGetComponent(out UtilityBrain brain)) brain = character.gameObject.AddComponent<UtilityBrain>();
                    brain.Init(character, this, grid, settings, null, spec.CreatePersonality(), rng.Next());
                }
                else if (spec.Mode == BotMode.DummyPeriodicFire)
                    character.gameObject.AddComponent<DummyBotDriver>().Init(character, this, spec.FireInterval, spec.FireTargetBotIndex);
                Characters.Add(character);
                character.Respawn(TestScenario.ResolveWalkable(grid, spec.Position), spec.Yaw);
                if (spec.HealthRatio < 1f) character.SetHealth(settings.maxHealth * spec.HealthRatio, spec.MarkRecentHit);
            }

            Objective = new GameObject("Objective").AddComponent<ObjectiveManager>();
            Objective.transform.SetParent(transform, true);
            Objective.InitCustom(this, grid, settings, rng, teamSpawns.Length, teamMaterials, scenario.Towers, scenario.Cores, Characters);
            scenario.OnSetup?.Invoke(this, grid);
            timeLeft = scenario.Duration > 0f ? scenario.Duration : 120f;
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
                int winner = best > 0 && scores.Count(score => score == best) == 1 ? Array.IndexOf(scores, best) : -1; // -1 = draw
                EmitMatchEvent(new MatchEndEvent
                {
                    winner_team = winner,
                    scores = scores,
                    duration = Settings.matchDuration,
                });
                Debug.Log($"[Match] {MatchId} ended. Kills per team: {string.Join(", ", teamKills)}. Points per team: {string.Join(", ", scores)}");
                if (currentSpec != null) MatchFinished?.Invoke(BuildResult(winner, scores));
            }
        }

        /// <summary>Normal maç için gövdeyi kurup UtilityBrain ve rastgele kişilik takar. İlk takımın ilk botuna (T1-1) atanmışsa Cheat profilini verir.</summary>
        void CreateBot(int team, int index)
        {
            var character = CreateBody(team, index, $"bot-{team + 1}-{index + 1}");
            if (!character.TryGetComponent(out UtilityBrain brain)) brain = character.gameObject.AddComponent<UtilityBrain>();

            var personality = BotPersonality.Roll(rng, settings);
            var cheatOrNull = team == 0 && index == 0 ? cheat : null;
            int seed = rng.Next();
            brain.Init(character, this, grid, settings, cheatOrNull, personality, seed);
            Characters.Add(character);
        }

        /// <summary>Prefabdan (yoksa kapsül ve burun küpünden) beyinsiz bir bot gövdesi kurar ve ölümünü dinler.</summary>
        Character CreateBody(int team, int index, string playerId, string sessionId = null)
        {
            GameObject root;
            Character character;
            BotAnimator botAnimator = null;
            // ?? kullanılmaz: Unity'de eksik bileşen editörde "sahte null" dönebilir.
            if (botPrefab != null && !Application.isBatchMode)
            {
                root = Instantiate(botPrefab);
                root.name = $"Bot T{team + 1}-{index + 1}";
                // Takım rengi gövde yüzeyine; o isimde parça yoksa tüm modele. Tüfek çubuğu skinned olmadığı için etkilenmez.
                var skins = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                var surfaces = skins.Where(r => r.name.Contains("Alpha_Surface")).ToArray();
                foreach (var r in surfaces.Length > 0 ? surfaces : skins) r.sharedMaterial = teamMaterials[team];
                var animator = root.GetComponentInChildren<Animator>();
                var rifleStick = root.transform.Find("RifleStick");

                if (!root.TryGetComponent(out character)) character = root.AddComponent<Character>();
                character.Init(team, playerId, Settings, MatchId, teamMaterials[team], sessionId, matchStartTime);
                if (animator != null)
                {
                    if (!root.TryGetComponent(out botAnimator)) botAnimator = root.AddComponent<BotAnimator>();
                    botAnimator.Init(character, animator, rifleStick);
                }
            }
            else
            {
                root = new GameObject($"Bot T{team + 1}-{index + 1}");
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

                character = root.AddComponent<Character>();
                character.Init(team, playerId, Settings, MatchId, teamMaterials[team], sessionId, matchStartTime);
            }
            if (!Application.isBatchMode)
            {
                if (!root.TryGetComponent(out ShotEffects effects)) effects = root.AddComponent<ShotEffects>();
                effects.Init(character, botAnimator, teamMaterials[team] != null ? teamMaterials[team].color : Color.white);
            }
            character.Died += OnDied;
            return character;
        }

        /// <summary>Maça ait (oyuncuya ait olmayan) olayı gönderir: player_id boş, team_id -1.</summary>
        void EmitMatchEvent(TelemetryEvent e)
        {
            e.match_id = MatchId; e.session_id = ""; e.player_id = ""; e.team_id = -1;
            e.sim_time = MatchElapsedTime;
            TelemetryService.Emit(e);
        }

        /// <summary>Bir karakter öldüğünde rakip takımın skorunu artırır ve kurban için gecikmeli yeniden doğuş başlatır.</summary>
        /// <akış>Ölüm ve yeniden doğuş</akış>
        void OnDied(Character victim, Character killer)
        {
            // akış soru: Rakip takım mı öldürdü? | Öyleyse öldüren takımın skoru artar
            if (killer != null && killer.Team != victim.Team) teamKills[killer.Team]++;
            // akış: Gecikmeli yeniden doğuşu başlat | Süre dolunca kendi doğuş alanına döner
            if (respawnEnabled) StartCoroutine(RespawnLater(victim));
        }

        /// <summary>Ayarlanan yeniden doğuş süresi kadar bekler ve maç hâlâ sürüyorsa botu kendi takımının doğuş alanında tekrar oyuna sokar.</summary>
        IEnumerator RespawnLater(Character c)
        {
            yield return new WaitForSeconds(Settings.respawnDelay);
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
