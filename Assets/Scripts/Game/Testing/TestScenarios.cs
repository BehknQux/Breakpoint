namespace Breakpoint.Game
{
    /// <summary>Oyun botları ve temel mekanikler için izole test senaryoları.</summary>
    public static class TestScenarios
    {
        public static readonly TestScenario[] All =
        {
            Scenario("attack_peek_showcase", "Savaş", "Siperden Peek (1v1)", "Pro bot köşe siperinden çık-vur-gir (peek) döngüsünü gösterir.",
                Bot(0, "T1", 28, 35, 90, skill: 0.9f, goal: Goal.Aggressive),
                DummyFire(1, "T2", 38, 35, 270, 0, 1.2f))
                .Expect(TestRoomLayout.CenterCover, new[] { "attack" }, shots: true, duration: 15f),
            Scenario("attack_straight", "Savaş", "Saldırı (Dümdüz)", "Botlar karşılıklı saldırır.",
                Bot(0, "T1", 25, 32, 90), Bot(1, "T2", 38, 32, 270))
                .Expect(TestRoomLayout.Open, new[] { "attack" }, shots: true),
            Scenario("attack_shadow", "Savaş", "Saldırı (Gölge)", "Gölge botu atıştan sonra yer değiştirip ateş kilidini dener.",
                Bot(0, "T1", 25, 32, 90, method: Method.Shadow), Dummy(1, "T2", 38, 32, 270))
                .Expect(TestRoomLayout.CenterCover, new[] { "attack" }, shots: true),
            Scenario("goto_enemy", "Savaş", "Düşmana Git", "Bot duvar arkasında sesini duyduğu düşmana yaklaşır.",
                Bot(0, "T1", 24, 32, 90), DummyFire(1, "T2", 40, 32, 270, -1, 0.8f))
                .Expect(TestRoomLayout.SplitWall, new[] { "gotoenemy" }),
            Scenario("hold_corner", "Savaş", "Köşe Tut", "Pusucu duvar arkasındaki sese karşı köşeyi tutup bekler.",
                Bot(0, "T1", 26, 26, 45, goal: Goal.Aggressive, method: Method.Ambusher),
                DummyFire(1, "T2", 38, 36, 225, -1, 1.0f))
                .Expect(TestRoomLayout.CornerWall, new[] { "holdcorner" }),
            Scenario("help_ally", "Savaş", "Dosta Yardım", "Bot yaralı takım arkadaşına saldıran düşmana yönelir.",
                Bot(0, "T1-1", 24, 32, 90), Bot(0, "T1-2", 31, 32, 90, health: 0.45f, hit: true),
                DummyFire(1, "T2-1", 38, 32, 270, 1, 1.0f))
                .Expect(TestRoomLayout.Open, new[] { "helpally", "attack" }, shots: true),
            Scenario("search", "Savaş", "Ara", "Bot görünür düşman yokken rakibini arar.",
                Bot(0, "T1", 25, 32, 90), Dummy(1, "T2", 39, 32, 270))
                .Expect(TestRoomLayout.SplitWall, new[] { "search" }, duration: 15f),
            Scenario("flee", "Hayatta Kalma", "Kaç", "Yaralı bot tehlikeden uzaklaşır.",
                Bot(0, "T1", 28, 32, 90, goal: Goal.Cautious, health: 0.25f, hit: true),
                Bot(1, "T2", 36, 32, 270))
                .Expect(TestRoomLayout.CenterCover, new[] { "flee", "hideandheal" }),
            Scenario("retreat_fighting", "Hayatta Kalma", "Vuruşarak Çekil", "Bot geri çekilirken düşmana ateş eder.",
                Bot(0, "T1", 28, 32, 90, goal: Goal.Cautious, method: Method.HitAndRun, health: 0.45f, hit: true),
                Bot(1, "T2", 37, 32, 270))
                .Expect(TestRoomLayout.CenterCover, new[] { "retreatfighting", "attack" }, shots: true),
            Scenario("fallback_allies", "Hayatta Kalma", "Dostlara Çekil", "Yaralı bot gerideki takım arkadaşlarına çekilir.",
                Bot(0, "T1-1", 32, 34, 30, goal: Goal.Cautious, health: 0.35f, hit: true),
                Dummy(0, "T1-2", 24, 24, 0), Dummy(0, "T1-3", 26, 24, 0), Bot(1, "T2-1", 36, 40, 210))
                .Expect(TestRoomLayout.CenterCover, new[] { "fallbacktoallies", "flee" }),
            Scenario("hide_and_heal", "Hayatta Kalma", "Saklan ve İyileş", "Bot ateş altındayken saklanıp iyileşmeye çalışır.",
                Bot(0, "T1", 26, 32, 90, goal: Goal.Cautious, health: 0.30f, hit: true),
                DummyFire(1, "T2", 36, 38, 240, 0, 1.5f))
                .Expect(TestRoomLayout.SplitWall, new[] { "hideandheal", "flee" }),
            Scenario("multi_threat_hide", "Hayatta Kalma", "Çoklu Tehditte Saklan", "Yaralı bot iki farklı açıdan gelen tehditlerin ikisine de kapalı siper bulur.",
                Bot(0, "T1", 29, 36, 64, goal: Goal.Cautious, health: 0.25f, hit: true),
                DummyFire(1, "T2-1", 38, 35, 276, 0, 2.5f), DummyFire(1, "T2-2", 32, 42, 207, 0, 2.8f))
                .Expect(TestRoomLayout.CenterCover, new[] { "flee", "hideandheal" }, cover: true)
                .CheckOrientation(new OrientationLimits
                {
                    MaxWallStareRatio = 0.15f, MaxYawWhipCount = int.MaxValue, MaxWalkLookMismatchRatio = 1f,
                    MaxPackageSwitches = int.MaxValue, MaxGoalJumps = int.MaxValue
                }),
            Scenario("open_no_cover_fight", "Hayatta Kalma", "Sipersiz Hareketli Savunma", "Yaralı bot açık alanda 3 metreden fazla hareket eder ve ateş eder.",
                Bot(0, "T1", 28, 32, 90, goal: Goal.Cautious, health: 0.45f, hit: true),
                DummyFire(1, "T2", 39, 32, 270, 0, 2.5f))
                .Expect(TestRoomLayout.Open, System.Array.Empty<string>(), shots: true, minDistance: 3f),
            Scenario("retreat_to_cover", "Hayatta Kalma", "Siper Arkasına Çekilerek Savaş", "Yaralı bot ateş edip yakındaki siperin arkasına çekilir.",
                Bot(0, "T1", 29, 36, 95, goal: Goal.Cautious, method: Method.HitAndRun, health: 0.55f, hit: true),
                DummyFire(1, "T2", 40, 35, 275, 0, 2.5f))
                .Expect(TestRoomLayout.CenterCover, new[] { "retreatfighting", "flee" }, shots: true, cover: true),
            Scenario("long_range_sight_fire", "Savaş", "Uzak Mesafede Gör ve Ateş Et", "Bot açık arenada 38 metre uzaktaki rakibini fark eder ve ateş eder.",
                Bot(0, "T1", 13, 32, 90), Dummy(1, "T2", 51, 32, 270))
                .Expect(TestRoomLayout.Open, System.Array.Empty<string>(), shots: true, minFirstSightDistance: 25f),
            Scenario("core_chain", "Görev", "Çekirdek Al-Taşı-Yatır", "Toplayıcı yerdeki çekirdeği alıp boş kuleye taşır.",
                Bot(0, "T1", 24, 32, 90, goal: Goal.Collector),
                cores: new[] { Core(30, 32) }, towers: new[] { Tower(38, 32, -1) })
                .Expect(TestRoomLayout.Open, new[] { "pickcore", "carry", "deposit" }, duration: 15f),
            Scenario("steal_tower", "Görev", "Kule Çal", "Toplayıcı rakip kulenin süresini ele geçirmeye çalışır.",
                Bot(0, "T1", 25, 32, 90, goal: Goal.Collector), towers: new[] { Tower(36, 32, 1, 45) })
                .Expect(TestRoomLayout.Open, new[] { "steal" }),
            Scenario("defend_tower", "Görev", "Kule Savun", "Toplayıcı kendi kulesini yaklaşan düşmana karşı savunur.",
                Bot(0, "T1", 26, 32, 90, goal: Goal.Collector),
                Bot(1, "T2", 40, 32, 270, goal: Goal.Collector), tower1: Tower(31, 32, 0, 45))
                .Expect(TestRoomLayout.Open, new[] { "defendtower", "attack" }),
            Scenario("guard_afar", "Görev", "Uzaktan Gözetle", "Pusucu kendi kulesini uzaktan gözetler.",
                Bot(0, "T1", 24, 32, 90, goal: Goal.Collector, method: Method.Ambusher),
                Dummy(1, "T2", 42, 42, 0), tower1: Tower(34, 32, 0, 60))
                .Expect(TestRoomLayout.CenterCover, new[] { "guardfromafar" }),
            Scenario("carrier_vs_defend", "Görev", "Taşıyıcı vs Kule Savun", "Taşıyıcı boş kuleye ilerlerken düşman kendi kulesini savunur.",
                Bot(0, "T1", 32, 32, 90, goal: Goal.Collector), Bot(1, "T2", 22, 32, 90, goal: Goal.Collector),
                towers: new[] { Tower(39, 32, -1), Tower(25, 32, 0, 40) }, cores: new[] { Core(32, 32, 0) })
                .Expect(TestRoomLayout.Open, new[] { "carry", "deposit" }),
            Scenario("sound_and_hit", "Mekanik", "Ses ve Arkadan Hasar", "Bot arkasından gelen atış ve hasara tepki verir.",
                Bot(0, "T1", 32, 32, 0, goal: Goal.Cautious), DummyFire(1, "T2", 32, 26, 0, 0, 1.5f))
                .Expect(TestRoomLayout.Open, new[] { "attack", "flee", "retreatfighting" }),
            Scenario("friendly_fire_2v2", "Mekanik", "2v2 Yakın Çatışma", "İki takım yakın mesafede çatışırken dost ateşi gözlenir.",
                Bot(0, "T1-1", 25, 32, 90), Bot(0, "T1-2", 29, 32, 90),
                Bot(1, "T2-1", 39, 31, 270), Bot(1, "T2-2", 39, 33, 270))
                .Expect(TestRoomLayout.Open, new[] { "attack" }, shots: true),
            Scenario("team_core_share", "Mekanik", "Takım Çekirdek Paylaşımı", "Takım toplayıcıları çekirdeği alıp boş kuleye taşır.",
                Bot(0, "T1-1", 24, 30, 90, goal: Goal.Collector), Bot(0, "T1-2", 24, 34, 90, goal: Goal.Collector),
                Bot(1, "T2-1", 41, 41, 225), cores: new[] { Core(33, 32) }, towers: new[] { Tower(41, 32, -1) })
                .Expect(TestRoomLayout.Open, new[] { "pickcore", "carry", "deposit" }),
            Scenario("escort_carrier", "Görev", "Taşıyanı Koru", "Arkadaşı çekirdeği taşırken bot ikinci çekirdeğe gitmez, taşıyanın yanında yürür.",
                Bot(0, "T1-1", 20, 28, 90, goal: Goal.Collector), Bot(0, "T1-2", 24, 32, 90, goal: Goal.Collector),
                cores: new[] { Core(24, 32, 1), Core(22, 22) }, towers: new[] { Tower(44, 32, -1) })
                .Expect(TestRoomLayout.Open, new[] { "koru" }),
            Scenario("attack_ambusher", "Savaş", "Saldırı (Pusucu)", "Pusucu bot siper/köşe kullanarak saldırır.",
                Bot(0, "T1", 26, 26, 45, goal: Goal.Aggressive, method: Method.Ambusher), Bot(1, "T2", 38, 38, 225))
                .Expect(TestRoomLayout.CornerWall, new[] { "attack", "holdcorner" }, shots: true),
            Scenario("attack_hitandrun", "Savaş", "Saldırı (Vur-Kaç)", "Vur-kaç botu tam canlıyken çatışma ritmini dener.",
                Bot(0, "T1", 25, 32, 90, goal: Goal.Aggressive, method: Method.HitAndRun), Bot(1, "T2", 38, 32, 270))
                .Expect(TestRoomLayout.CenterCover, new[] { "attack", "retreatfighting" }, shots: true),
            Scenario("skill_novice_vs_pro", "Savaş", "Acemi vs Pro", "Acemi bot ile pro bot açık alanda karşılaşır.",
                Bot(0, "T1-Acemi", 25, 32, 90, tier: SkillTier.Novice, skill: 0.15f), Bot(1, "T2-Pro", 38, 32, 270, tier: SkillTier.Pro, skill: 0.90f))
                .Expect(TestRoomLayout.Open, new[] { "attack" }, shots: true),
            Scenario("outnumbered_1v2", "Savaş", "1v2 Yakın Çatışma", "Tek bot iki yakın düşman arasında hedef değişimi yapar.",
                Bot(0, "T1", 25, 32, 90), Bot(1, "T2-1", 37, 30, 270), Bot(1, "T2-2", 37, 34, 270))
                .Expect(TestRoomLayout.Open, new[] { "attack", "flee", "retreatfighting" }, shots: true),
            Scenario("flee_no_cover", "Hayatta Kalma", "Sipersiz Kaçış", "Hiç siper yokken düşük canlı bot donmadan tepki verir.",
                Bot(0, "T1", 28, 32, 90, goal: Goal.Cautious, health: 0.20f, hit: true), Bot(1, "T2", 36, 32, 270))
                .Expect(TestRoomLayout.Open, new[] { "flee", "retreatfighting" }),
            Scenario("retreat_mid_hp", "Hayatta Kalma", "Orta Canda Vur-Kaç", "Yüzde 60 candaki vur-kaç botu ateş ederek çekilir.",
                Bot(0, "T1", 28, 32, 90, goal: Goal.Cautious, method: Method.HitAndRun, health: 0.60f, hit: true), Bot(1, "T2", 37, 32, 270))
                .Expect(TestRoomLayout.CenterCover, new[] { "retreatfighting", "attack" }, shots: true),
            Scenario("heal_under_pressure", "Hayatta Kalma", "Baskı Altında İyileş", "Yaralı bot köşe arkasında iyileşirken üstüne gelen rakibe tepki verir.",
                Bot(0, "T1", 26, 26, 45, goal: Goal.Cautious, health: 0.30f, hit: true), Bot(1, "T2", 38, 38, 225))
                .Expect(TestRoomLayout.CornerWall, new[] { "hideandheal", "flee", "retreatfighting" }),
            Scenario("steal_contested", "Görev", "Savunulan Kuleyi Çal", "Toplayıcı savunmacı bulunan rakip kuleye yaklaşır.",
                Bot(0, "T1", 24, 32, 90, goal: Goal.Collector), Bot(1, "T2", 38, 32, 270, goal: Goal.Collector), tower1: Tower(36, 32, 1, 45))
                .Expect(TestRoomLayout.Open, new[] { "steal", "attack" }),
            Scenario("steal_expiring_tower", "Görev", "Süresi Dolan Kule", "Kalan süresi çalma süresinden kısa kulede davranış gözlenir.",
                Bot(0, "T1", 25, 32, 90, goal: Goal.Collector), tower1: Tower(36, 32, 1, 2.5f))
                .Expect(TestRoomLayout.Open, new[] { "steal", "search" }),
            Scenario("defend_two_towers", "Görev", "İki Kule Savunması", "Yakında sakin kule varken uzaktaki tehdit altındaki kuleye tepki gözlenir.",
                Bot(0, "T1", 24, 32, 90, goal: Goal.Collector), Bot(1, "T2", 41, 32, 270, goal: Goal.Collector),
                towers: new[] { Tower(27, 32, 0, 50), Tower(39, 32, 0, 50) })
                .Expect(TestRoomLayout.Open, new[] { "defendtower", "attack" }),
            Scenario("core_drop_contest", "Görev", "Çekirdek Kapmaca", "İki rakip toplayıcı ortadaki tek çekirdek için yarışır.",
                Bot(0, "T1", 24, 32, 90, goal: Goal.Collector), Bot(1, "T2", 40, 32, 270, goal: Goal.Collector),
                cores: new[] { Core(32, 32) }, towers: new[] { Tower(32, 23, -1) })
                .Expect(TestRoomLayout.Open, new[] { "pickcore", "attack", "carry" }),
            Scenario("team_radio_relay", "Mekanik", "Takım Telsizi İletimi", "Düşmanı görmeyen bot dostundan gelen telsiz haberiyle yönelir.",
                Bot(0, "T1-1", 25, 32, 270), Bot(0, "T1-2", 34, 41, 135), Dummy(1, "T2-1", 40, 34, 270))
                .Expect(TestRoomLayout.SplitWall, new[] { "gotoenemy", "attack", "search" }),
            Scenario("footstep_behind_wall", "Mekanik", "Duvar Arkası Adım Sesi", "Bot duvarın öbür tarafında yürüyen düşmanın sesine tepki verir.",
                Bot(0, "T1", 29, 32, 90), Bot(1, "T2", 35, 32, 270, goal: Goal.Collector), cores: new[] { Core(35, 24) })
                .Expect(TestRoomLayout.SplitWall, new[] { "gotoenemy", "attack", "search" }),
            Scenario("full_arena_skirmish", "Mekanik", "Gerçek Arena 3v3", "Tam 64x64 arenada 3v3 mini maçta yol bulma ve akış test edilir.",
                Bot(0, "T1-1", 16, 16, 45, goal: Goal.Aggressive), Bot(0, "T1-2", 18, 14, 45, goal: Goal.Collector),
                Bot(0, "T1-3", 14, 18, 45, goal: Goal.Cautious, method: Method.Ambusher), Bot(1, "T2-1", 48, 48, 225, goal: Goal.Aggressive),
                Bot(1, "T2-2", 46, 50, 225, goal: Goal.Collector), Bot(1, "T2-3", 50, 46, 225, goal: Goal.Cautious, method: Method.HitAndRun),
                towers: new[] { Tower(26, 32, -1), Tower(38, 32, -1) }, cores: new[] { Core(32, 32) })
                .Expect(TestRoomLayout.FullArena, new[] { "attack", "search", "pickcore", "gotoenemy" }, duration: 18f),
            Scenario("gaze_corridor_travel", "Bakış/Yönelme", "Koridor yürüyüşü (Travel)",
                "Toplayıcı duvara paralel koridorda çekirdeği boş kuleye taşır.",
                Bot(0, "T1", 28, 25, 0, goal: Goal.Collector),
                towers: new[] { Tower(28, 39, -1) }, cores: new[] { Core(28, 25, 0) })
                .Expect(TestRoomLayout.SplitWall, new[] { "carry" }, duration: 6f)
                .CheckOrientation(new OrientationLimits
                {
                    ExpectedApproach = Approach.Travel, MaxWallStareRatio = 0.10f, MaxYawWhipCount = 1,
                    MaxWalkLookMismatchRatio = 0.10f, MaxPackageSwitches = 2, MaxGoalJumps = 1
                }),
            Scenario("gaze_tower_ambusher", "Bakış/Yönelme", "Kule pusucusu (HoldAngle)",
                "Pro pusucu rakip yokken kendi kulesinin yaklaşım hattını tutar.",
                Bot(0, "T1-Pro", 29, 30, 0, goal: Goal.Collector, method: Method.Ambusher, tier: SkillTier.Pro, skill: 0.90f),
                tower1: Tower(28, 38, 0, 60))
                .Expect(TestRoomLayout.SplitWall, new[] { "guardfromafar", "defendtower" })
                .CheckOrientation(new OrientationLimits
                {
                    ExpectedApproach = Approach.HoldAngle, MaxWallStareRatio = 0.03f, MaxYawWhipCount = 0,
                    MaxWalkLookMismatchRatio = 0.20f, MaxPackageSwitches = 2, MaxGoalJumps = 1
                }),
            Scenario("gaze_hidden_sound", "Bakış/Yönelme", "Ses/duvar arkası düşman (Cautious)",
                "Bot duvar arkasındaki atış sesine yönelir, köşeyi açıp rakibi görür.",
                Bot(0, "T1", 24, 32, 90), DummyFire(1, "T2", 40, 32, 270, -1, 0.8f))
                .Expect(TestRoomLayout.SplitWall, new[] { "gotoenemy" }, duration: 18f)
                .CheckOrientation(new OrientationLimits
                {
                    ExpectedApproach = Approach.Cautious, MaxWallStareRatio = 0.25f, MaxYawWhipCount = 3,
                    MaxWalkLookMismatchRatio = 0.20f, MaxPackageSwitches = 5, MaxGoalJumps = 3,
                    RequireCornerReveal = true
                }),
            Scenario("gaze_free_search", "Bakış/Yönelme", "Serbest arama (Search)",
                "Bot rakip yokken engelli odada istikrarlı hedeflerle arama yapar.",
                Bot(0, "T1", 25, 28, 90))
                .Expect(TestRoomLayout.CenterCover, new[] { "search" }, duration: 15f)
                .CheckOrientation(new OrientationLimits
                {
                    MaxWallStareRatio = 0.15f, MaxYawWhipCount = 3, MaxWalkLookMismatchRatio = 0.15f,
                    MaxPackageSwitches = 1, MaxGoalJumps = 3
                }),
        };

        private static TestScenario Scenario(string id, string category, string name, string description,
            BotSpec bot1, BotSpec bot2 = null, BotSpec bot3 = null, BotSpec bot4 = null,
            BotSpec bot5 = null, BotSpec bot6 = null,
            TowerSpec tower1 = null, TowerSpec tower2 = null, CoreSpec[] cores = null, TowerSpec[] towers = null)
        {
            var bots = new System.Collections.Generic.List<BotSpec> { bot1 };
            if (bot2 != null) bots.Add(bot2);
            if (bot3 != null) bots.Add(bot3);
            if (bot4 != null) bots.Add(bot4);
            if (bot5 != null) bots.Add(bot5);
            if (bot6 != null) bots.Add(bot6);
            if (tower1 != null) towers = Append(towers, tower1);
            if (tower2 != null) towers = Append(towers, tower2);
            return new TestScenario
            {
                Id = id, Category = category, Name = name, Description = description,
                WatchBotIndex = 0, RespawnEnabled = false, Duration = 120f,
                Bots = bots.ToArray(), Towers = towers ?? new TowerSpec[0], Cores = cores ?? new CoreSpec[0]
            };
        }

        private static TestScenario Expect(this TestScenario scenario, TestRoomLayout layout, string[] packages,
            bool shots = false, float duration = 12f, float minDistance = 0f, float minFirstSightDistance = 0f, bool cover = false)
        {
            scenario.RoomLayout = layout;
            scenario.ExpectedPackages = packages;
            scenario.ExpectShots = shots;
            scenario.TestDuration = duration;
            scenario.MinDistanceMoved = minDistance;
            scenario.MinFirstSightDistance = minFirstSightDistance;
            scenario.RequireCoverFromEnemies = cover;
            return scenario;
        }

        private static TestScenario CheckOrientation(this TestScenario scenario, OrientationLimits limits)
        {
            scenario.Orientation = limits;
            return scenario;
        }

        private static TowerSpec[] Append(TowerSpec[] items, TowerSpec item)
        {
            var result = new System.Collections.Generic.List<TowerSpec>(items ?? new TowerSpec[0]) { item };
            return result.ToArray();
        }

        private static BotSpec Bot(int team, string id, float x, float z, float yaw,
            Goal goal = Goal.Aggressive, Method method = Method.Straight, float health = 1f, bool hit = false,
            SkillTier tier = SkillTier.Mid, float skill = 0.55f)
        {
            return new BotSpec
            {
                Team = team, Id = id, Position = TestScenario.ResolveWalkable(null, new UnityEngine.Vector3(x, 0, z)),
                Yaw = yaw, Mode = BotMode.Active, Tier = tier, Skill = skill,
                Goal = goal, Method = method, HealthRatio = health, MarkRecentHit = hit
            };
        }

        private static BotSpec Dummy(int team, string id, float x, float z, float yaw)
        {
            var bot = Bot(team, id, x, z, yaw);
            bot.Mode = BotMode.DummyIdle;
            return bot;
        }

        private static BotSpec DummyFire(int team, string id, float x, float z, float yaw, int target, float interval)
        {
            var bot = Bot(team, id, x, z, yaw);
            bot.Mode = BotMode.DummyPeriodicFire;
            bot.FireTargetBotIndex = target;
            bot.FireInterval = interval;
            return bot;
        }

        private static TowerSpec Tower(float x, float z, int owner, float timeLeft = 0f) =>
            new TowerSpec { Position = TestScenario.ResolveWalkable(null, new UnityEngine.Vector3(x, 0, z)), OwnerTeam = owner, TimeLeft = timeLeft };

        private static CoreSpec Core(float x, float z, int carrier = -1) =>
            new CoreSpec { Position = TestScenario.ResolveWalkable(null, new UnityEngine.Vector3(x, 0, z)), CarrierBotIndex = carrier };
    }
}
