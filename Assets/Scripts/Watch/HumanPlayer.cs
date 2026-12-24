#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using Breakpoint.Game;
using Breakpoint.Game.Visual;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Breakpoint.Watch
{
    /// <summary>
    /// "Breakpoint/Oyna (kayıtlı)": insan yeni bir maçta rastgele bir takımın son botunun yerine geçer; çekirdek ve kule işleri botlarla aynı kurala bağlıdır.
    /// Yerine geçtiği botun duyuları, hafızası ve paket seçimi gölgede sürer; ikisi yan yana Logs/human altına yazılır.
    /// </summary>
    // Dosya: 1. satır maç ve oyuncu, 2. satır harita (rows[x][z], '#' kapalı; sonradan taşınan kuleler "towers" olayında).
    // "ev" içeren satırlar olay, gerisi 0,04 sn'lik örnek. Yazılmayan alan 0 ya da yok demektir.
    //   p yer [x,z]; yaw/pitch nişan; vy/vp tepmeli bakış; k tuşlar (1 W, 2 S, 4 D, 8 A); f tetik; look örnek boyunca fare (derece)
    //   vh nişangâhın değdiği [uzaklık,x,y,z,tür]: 1 duvar, 2 zemin, 3 dost, 4 düşman
    //   cv göz hizasında siper uzaklığı, bakışa göre her 45 derecede (ön, sağ ön, sağ, ...), en çok 10 m
    //   co çekirdekler [no, x, z, taşıyan ("" yerde)]; tw kuleler [no, x, z, sahip takım (-1 boş), kalan sn]
    //   pri/pkg/goal/tgt gölgenin kararı; bl gölgenin bakmak istediği yer; al canlı dostların yerleri
    //   en canlı düşmanlar: d uzaklık; a bakıştan yatay açı (sağ +); e göz hizasının nişangâhtan dikey farkı (yukarı +); fy düşmanın yönü;
    //      los bizden ona açık ışın (göz, gövde); ex ondan bize açık yanımız (1 sol, 2 baş, 4 sağ; ona bakarken); scr ekranın içinde;
    //      vis gölgenin gördüğü oran; seen gölge fark etti; card [kaynak, eminlik, x, z]
    // Olaylar: pickup/drop (n çekirdek no) ve plug/stealstart/steal/stealabort (n kule no) herkes için yazılır, id yapan;
    //   play: oyuncu J'ye bastı, "az önce iyi oynadım" (örnekteki j ise havada demektir).
    // DevPanel'den sonra, botlardan önce: insan daha ilk karede yerini alır.
    [DefaultExecutionOrder(-50)]
    public sealed class HumanPlayer : MonoBehaviour
    {
        const float SampleStep = 0.04f, CoverReach = 10f;
        const string RequestKey = "Breakpoint.HumanPlayer";
        static readonly string[] Senses = Enum.GetNames(typeof(SenseKind)), Priorities = Enum.GetNames(typeof(Priority)), Sounds = Enum.GetNames(typeof(SoundKind));

        MatchManager match;
        Camera cam;
        Character self;
        UtilityBrain brain;
        BotContext context;
        BotMover mover;
        StaffView gun;
        float sensitivity = 0.08f;
        const float JumpSpeed = 5f, Gravity = 12f, AirSpeed = 1.4f;
        float rise;
        bool airborne;
        Vector3 takeoff;
        Material xray;
        MaterialPropertyBlock xrayColor;

        StreamWriter log;
        readonly JsonLine line = new JsonLine();
        string path;
        float startedAt, nextSample, markedUntil;
        int samples, events, keysDown;
        bool trigger, heardPending;
        Vector2 lookSum;
        Vector3 towerSum;
        (Character enemy, Vector3 position, float confidence, float radius) heard;

        [MenuItem("Breakpoint/Oyna (kayıtlı)")]
        static void Play()
        {
            if (EditorApplication.isPlaying || EditorUtility.scriptCompilationFailed || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene("Assets/Scenes/Kaplica.unity");
            SessionState.SetBool(RequestKey, true);
            EditorApplication.EnterPlaymode();
        }

        /// <summary>Menüden mi başlatıldı; istek bir kez okunur, sonraki normal Play'e kalmaz.</summary>
        internal static bool TakeRequest()
        {
            bool requested = SessionState.GetBool(RequestKey, false);
            SessionState.EraseBool(RequestKey);
            return requested;
        }

        // ---- Maça giriş ----

        // The match starts in MatchManager.Start, so its bots exist by the first Update
        void Join()
        {
            if (match == null) match = FindAnyObjectByType<MatchManager>();
            if (match == null || !match.Running) return;
            var rng = new System.Random();
            int team = match.Characters[rng.Next(match.Characters.Count)].Team; // teams are equal in size
            self = match.Characters.FindLast(c => c.Team == team); // the last slot: the first one may hold the cheat
            brain = self.GetComponent<UtilityBrain>();
            context = brain.Context;
            context.Mover.Frozen = context.Aim.Human = true;
            mover = new BotMover(self, match.Grid, null); // the shadow keeps its own path in context.Mover

            cam = GetComponent<Camera>();
            var botCamera = GetComponent<BotCamera>();
            botCamera.SetThirdPerson(false);
            botCamera.Watch(self); // hides our own body and stops the free camera
            botCamera.enabled = false;
            GetComponent<DevPanel>().enabled = false; // labels, bars, perception overlay and speed keys
            foreach (var roof in FindObjectsByType<RoofHider>()) roof.enabled = false; // a player sees the roof from inside
            cam.nearClipPlane = 0.05f;
            gun = new StaffView(transform);
            gun.Tint(SkinColor(self)); // the ice on our staff must not read as another team
            // our own bolts and muzzle particles would cover the aim; impact marks replace them
            if (self.TryGetComponent(out ShotEffects effects)) Destroy(effects);
            xray = new Material(Shader.Find("Breakpoint/XRay"));
            xrayColor = new MaterialPropertyBlock();
            Cursor.lockState = CursorLockMode.Locked;

            self.Fired += OnFired;
            self.Respawned += OnRespawned;
            foreach (var other in match.Characters)
            {
                other.Damaged += OnDamaged;
                other.Died += OnDied;
            }
            context.Memory.Reported += OnReported;
            match.Objective.Happened += OnObjective;
            PerceptionBus.Sound += OnSound;
            PerceptionBus.NearMiss += OnNearMiss;
            OpenLog();
        }

        void OnDisable()
        {
            PerceptionBus.Sound -= OnSound; // static: outlives play mode when domain reload is off
            PerceptionBus.NearMiss -= OnNearMiss;
            CloseLog();
        }

        // ---- Oynama ----

        void Update()
        {
            if (self == null)
            {
                Join();
                if (self == null) return;
            }
            Keyboard keys = Keyboard.current;
            Mouse mouse = Mouse.current;
            if (!match.Running) CloseLog();
            if (keys == null || mouse == null) return;

            if (keys.escapeKey.wasPressedThisFrame) Cursor.lockState = CursorLockMode.None;
            bool locked = Cursor.lockState == CursorLockMode.Locked;
            if (!locked && mouse.leftButton.wasPressedThisFrame) Cursor.lockState = CursorLockMode.Locked;

            Vector2 look = Vector2.zero;
            trigger = false;
            keysDown = 0;
            if (locked)
            {
                if (keys.minusKey.wasPressedThisFrame) sensitivity *= 0.85f;
                if (keys.equalsKey.wasPressedThisFrame) sensitivity *= 1.18f;
                if (log != null && keys.jKey.wasPressedThisFrame) // dead too: the play may have just ended
                {
                    Begin("play");
                    End();
                    markedUntil = Time.time + 1.5f;
                }
                look = mouse.delta.ReadValue() * sensitivity;
                trigger = mouse.leftButton.isPressed;
                keysDown = (keys.wKey.isPressed ? 1 : 0) | (keys.sKey.isPressed ? 2 : 0) | (keys.dKey.isPressed ? 4 : 0) | (keys.aKey.isPressed ? 8 : 0);
            }

            float dt = Time.deltaTime;
            if (!self.Alive || !match.Running || dt <= 0f) return;
            lookSum += look;
            context.Aim.Drive(look, trigger, dt);
            var walk = new Vector3((keysDown >> 2 & 1) - (keysDown >> 3 & 1), 0f, (keysDown & 1) - (keysDown >> 1 & 1));
            if (locked && !airborne && keys.spaceKey.wasPressedThisFrame)
            {
                airborne = true;
                rise = JumpSpeed;
                takeoff = self.transform.position;
            }
            Vector3 dir = walk != Vector3.zero ? self.transform.rotation * walk.normalized : Vector3.zero;
            if (airborne) Fly(dir, dt);
            else if (walk != Vector3.zero) Walk(dir, dt);
        }

        /// <summary>Havada ızgaraya bakılmaz: yalnız ayak hizasındaki gerçek engel durdurur; su ve alçak siper aşılır.</summary>
        void Fly(Vector3 dir, float dt)
        {
            Vector3 at = self.transform.position;
            // a body-wide check at eye height: walls stop us on every side, low cover and water pass under
            if (dir != Vector3.zero && !HitsWall(at + dir * 0.15f + Vector3.up * Character.EyeHeight))
                self.Move(dir, dt, AirSpeed);
            rise -= Gravity * dt;
            at = self.transform.position;
            at.y += rise * dt;
            if (at.y <= takeoff.y)
            {
                at.y = takeoff.y;
                airborne = false;
                Vector2Int cell = match.Grid.Cell(at);
                if (!match.Grid.IsWalkable(cell.x, cell.y)) at = takeoff; // fell into water or onto cover
            }
            self.transform.position = at;
        }

        /// <summary>Botların doğrudan yürüyüşüyle aynı hız ve engel kuralı; duvara çapraz gidince boyunca kayar.</summary>
        void Walk(Vector3 dir, float dt)
        {
            // MoveDirection only looks ahead; keep the eye out of walls beside us too
            if (Blocked(Vector3.right * dir.x)) dir.x = 0f;
            if (Blocked(Vector3.forward * dir.z)) dir.z = 0f;
            Vector3 x = Vector3.right * dir.x, z = Vector3.forward * dir.z;
            bool xFirst = Mathf.Abs(dir.x) > Mathf.Abs(dir.z);
            _ = Step(dir, dt) || Step(xFirst ? x : z, dt) || Step(xFirst ? z : x, dt);
        }

        bool Step(Vector3 dir, float dt) => mover.MoveDirection(dir, dir.magnitude, dt);

        bool Blocked(Vector3 axis)
        {
            Vector2Int cell = match.Grid.Cell(self.transform.position + axis.normalized * 0.4f);
            return !match.Grid.IsWalkable(cell.x, cell.y);
        }

        static readonly Collider[] touching = new Collider[64];

        static bool HitsWall(Vector3 at)
        {
            int n = Physics.OverlapSphereNonAlloc(at, 0.4f, touching, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (touching[i] is not MeshCollider && touching[i].GetComponentInParent<Character>() == null) return true;
            return false;
        }

        void LateUpdate()
        {
            if (self == null) return;
            transform.SetPositionAndRotation(self.Eye, Quaternion.Euler(-context.Aim.ViewPitch, context.Aim.ViewYaw, 0f));
            gun.Tick(Time.time, Time.deltaTime);
            DrawXRay();
            if (log == null || !self.Alive || Time.time < nextSample) return;
            nextSample = Mathf.Max(nextSample + SampleStep, Time.time); // keeps the average rate at any frame rate
            WriteTowers();
            WriteSample();
        }

        // ---- Kayıt: satırlar tek tamponda kurulur, örnek başına bellek ayrılmaz ----

        void OpenLog()
        {
            try
            {
                string dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs", "human");
                Directory.CreateDirectory(dir);
                path = Path.Combine(dir, $"{DateTime.Now:yyyyMMdd_HHmmss}.jsonl");
                log = new StreamWriter(path, false, new UTF8Encoding(false), 1 << 16);
            }
            catch (Exception e)
            {
                Debug.LogError("[İnsan] kayıt açılamadı: " + e.Message);
                return;
            }
            startedAt = Time.time;
            line.Raw("{\"matchId\":\"").Raw(match.MatchId).Raw("\",\"scene\":\"").Raw(match.gameObject.scene.name).Raw("\",\"id\":\"").Raw(self.PlayerId)
                .Raw("\",\"team\":").Num(self.Team).Raw(",\"shadowSkill\":").Num(context.Aim.Skill)
                .Raw(",\"viewAngle\":").Num(context.Settings.viewAngle).Raw(",\"sightRange\":").Num(context.SightRange)
                .Raw(",\"vfov\":").Num(cam.fieldOfView).Raw(",\"aspect\":").Num(cam.aspect).Raw("}");
            Write();

            ArenaGrid grid = match.Grid;
            line.Raw("{\"grid\":").Num(grid.Size).Raw(",\"rows\":[");
            for (int x = 0; x < grid.Size; x++)
            {
                line.Raw(x == 0 ? "\"" : ",\"");
                for (int z = 0; z < grid.Size; z++) line.Raw(grid.IsWalkable(x, z) ? "." : "#");
                line.Raw("\"");
            }
            line.Raw("]}");
            Write();
        }

        void CloseLog()
        {
            if (log == null) return;
            try { log.Dispose(); }
            catch (Exception e) { Debug.LogError("[İnsan] kaydın sonu yazılamadı: " + e.Message); }
            log = null;
            Debug.Log($"[İnsan] kayıt bitti: {path} · {Time.time - startedAt:0} sn · {samples} örnek · {events} olay");
        }

        void Write()
        {
            try { if (log != null) line.WriteTo(log); }
            catch (Exception e)
            {
                Debug.LogError("[İnsan] yazılamadı: " + e.Message);
                CloseLog();
            }
            line.Clear();
        }

        JsonLine Begin(string name)
        {
            events++;
            return line.Raw("{\"t\":").Num(Time.time, 1000).Raw(",\"ev\":\"").Raw(name).Raw("\"");
        }

        void End()
        {
            line.Raw("}");
            Write();
        }

        void WriteTowers()
        {
            var towers = match.Objective?.Towers;
            if (towers == null) return;
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < towers.Count; i++) sum += towers[i].Position * (i + 1);
            if (sum == towerSum) return;
            towerSum = sum;
            Begin("towers").Raw(",\"p\":[");
            for (int i = 0; i < towers.Count; i++) line.Raw(i == 0 ? "" : ",").XZ(towers[i].Position);
            line.Raw("]");
            End();
        }

        void WriteSample()
        {
            samples++;
            BotAim aim = context.Aim;
            Vector3 p = self.transform.position;
            line.Raw("{\"t\":").Num(Time.time, 1000).Raw(",\"p\":").XZ(p)
                .Raw(",\"yaw\":").Num(self.Yaw).Raw(",\"pitch\":").Num(aim.Pitch).Raw(",\"vy\":").Num(aim.ViewYaw).Raw(",\"vp\":").Num(aim.ViewPitch)
                .Raw(",\"j\":").Num(airborne ? 1 : 0).Raw(",\"k\":").Num(keysDown).Raw(",\"f\":").Num(trigger ? 1 : 0)
                .Raw(",\"look\":[").Num(lookSum.x).Raw(",").Num(lookSum.y).Raw("],\"hp\":").Num(self.Health);
            lookSum = Vector2.zero;

            if (Physics.Raycast(self.Eye, transform.forward, out RaycastHit hit, 200f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                Character seen = hit.collider.GetComponentInParent<Character>();
                int kind = seen != null ? (seen.Team == self.Team ? 3 : 4) : hit.normal.y > 0.7f ? 2 : 1;
                line.Raw(",\"vh\":[").Num(hit.distance).Raw(",").Num(hit.point.x).Raw(",").Num(hit.point.y).Raw(",").Num(hit.point.z).Raw(",").Num(kind).Raw("]");
            }
            line.Raw(",\"cv\":[");
            for (int i = 0; i < 8; i++)
            {
                Vector3 dir = Quaternion.Euler(0f, aim.ViewYaw + i * 45f, 0f) * Vector3.forward;
                bool wall = Physics.Raycast(self.Eye, dir, out RaycastHit cover, CoverReach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                line.Raw(i == 0 ? "" : ",").Num(wall ? cover.distance : CoverReach);
            }

            line.Raw("]");
            WriteObjective();

            line.Raw(",\"pri\":\"").Raw(Priorities[(int)brain.CurrentPriority]).Raw("\",\"pkg\":\"").Raw(brain.CurrentPackage?.Id).Raw("\"");
            if (context.Intent.MoveGoal.HasValue) line.Raw(",\"goal\":").XZ(context.Intent.MoveGoal.Value);
            Character target = BotHands.For(context)?.FireTarget;
            if (target != null) line.Raw(",\"tgt\":\"").Raw(target.PlayerId).Raw("\"");
            line.Raw(",\"bl\":").XZ(aim.WantedLook);

            line.Raw(",\"al\":[");
            bool first = true;
            foreach (var ally in match.Characters)
            {
                if (ally == self || !ally.Alive || ally.Team != self.Team) continue;
                line.Raw(first ? "" : ",").XZ(ally.transform.position);
                first = false;
            }
            line.Raw("],\"en\":[");
            first = true;
            foreach (var enemy in match.Characters)
            {
                if (!enemy.Alive || enemy.Team == self.Team) continue;
                line.Raw(first ? "" : ",");
                first = false;
                WriteEnemy(enemy, p);
            }
            line.Raw("]");
            End();
        }

        void WriteObjective()
        {
            var cores = match.Objective.Cores;
            line.Raw(",\"co\":[");
            for (int i = 0; i < cores.Count; i++) // foreach over the interface would allocate
                line.Raw(i == 0 ? "[" : ",[").Num(cores[i].Id).Raw(",").Num(cores[i].Position.x).Raw(",").Num(cores[i].Position.z)
                    .Raw(",\"").Raw(Id(cores[i].Carrier)).Raw("\"]");
            var towers = match.Objective.Towers;
            line.Raw("],\"tw\":[");
            for (int i = 0; i < towers.Count; i++)
                line.Raw(i == 0 ? "[" : ",[").Num(towers[i].Id).Raw(",").Num(towers[i].Position.x).Raw(",").Num(towers[i].Position.z)
                    .Raw(",").Num(towers[i].OwnerTeam).Raw(",").Num(towers[i].TimeLeft).Raw("]");
            line.Raw("]");
        }

        void WriteEnemy(Character enemy, Vector3 from)
        {
            Vector3 at = enemy.transform.position, eye = enemy.Eye, body = Vector3.Lerp(at, eye, 0.5f); // same two points as BotSenses
            Vector3 to = at - from;
            float distance = to.magnitude;
            Vector3 mine = self.Eye, side = distance > 0.01f ? new Vector3(to.z, 0f, -to.x) / distance * 0.25f : Vector3.zero; // to our right; the capsule is 0.29 wide at eye height
            line.Raw("{\"id\":\"").Raw(enemy.PlayerId).Raw("\",\"p\":").XZ(at).Raw(",\"d\":").Num(distance)
                .Raw(",\"a\":").Num(Mathf.DeltaAngle(context.Aim.ViewYaw, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg))
                .Raw(",\"e\":").Num(Mathf.Atan2(eye.y - mine.y, distance) * Mathf.Rad2Deg - context.Aim.ViewPitch)
                .Raw(",\"fy\":").Num(enemy.Yaw);
            int los = (BotSenses.HasClearRay(mine, eye, enemy) ? 1 : 0) + (BotSenses.HasClearRay(mine, body, enemy) ? 1 : 0);
            int exposed = (BotSenses.HasClearRay(eye, mine - side, self) ? 1 : 0) | (BotSenses.HasClearRay(eye, mine, self) ? 2 : 0)
                | (BotSenses.HasClearRay(eye, mine + side, self) ? 4 : 0);
            if (los > 0) line.Raw(",\"los\":").Num(los);
            if (exposed > 0) line.Raw(",\"ex\":").Num(exposed);
            if (OnScreen(eye) || OnScreen(body)) line.Raw(",\"scr\":1");
            if (context.VisibleParts.TryGetValue(enemy, out float part)) line.Raw(",\"vis\":").Num(part);
            if (context.VisibleEnemies.Contains(enemy)) line.Raw(",\"seen\":1");
            var cards = context.Memory.Cards;
            for (int i = 0; i < cards.Count; i++)
                if (cards[i].Enemy == enemy)
                    line.Raw(",\"card\":[\"").Raw(Senses[(int)cards[i].Source]).Raw("\",").Num(cards[i].Confidence(Time.time, context.Settings.memoryFadeTime))
                        .Raw(",").Num(cards[i].Position.x).Raw(",").Num(cards[i].Position.z).Raw("]");
            line.Raw("}");
        }

        bool OnScreen(Vector3 world)
        {
            Vector3 v = cam.WorldToViewportPoint(world);
            return v.z > 0f && v.x >= 0f && v.x <= 1f && v.y >= 0f && v.y <= 1f;
        }

        // ---- Duvar arkası görüş: çekirdekler ve kuleler ----

        void DrawXRay()
        {
            var objective = match.Objective;
            if (objective == null) return;
            foreach (var tower in objective.Towers)
            {
                Color color = new Color(0.75f, 0.8f, 0.85f);
                float fill = 0f;
                if (!tower.IsEmpty)
                {
                    var body = tower.GetComponentInChildren<MeshRenderer>(); // the hidden cube still carries the team material
                    color = body.sharedMaterial.color;
                    fill = 1f - Mathf.Clamp01(tower.TimeLeft / match.Settings.cashoutTime);
                }
                DrawThrough(tower.transform, color, fill);
            }
            foreach (var core in objective.Cores) DrawThrough(core.transform, new Color(1f, 0.85f, 0.2f), 1f);
            foreach (var ally in match.Characters)
                if (ally != self && ally.Alive && ally.Team == self.Team) DrawAlly(ally);
        }

        /// <summary>Takımın gerçek rengi: DevPanel'in etiket paleti gövde renkleriyle uyuşmuyor.</summary>
        static Color SkinColor(Character c)
        {
            var skins = c.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Renderer skin = Array.Find(skins, r => r.name.Contains("Alpha_Surface"));
            if (skin == null) skin = skins.Length > 0 ? skins[0] : c.GetComponentInChildren<MeshRenderer>(true);
            return skin != null ? WinterModel.ReadColor(skin.sharedMaterial) : Color.white;
        }

        Mesh baked;

        void DrawAlly(Character ally)
        {
            xrayColor.SetColor("_Color", SkinColor(ally));
            xrayColor.SetFloat("_FillY", float.MaxValue);
            var draw = new RenderParams(xray) { matProps = xrayColor };
            foreach (var skin in ally.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (baked == null) baked = new Mesh();
                skin.BakeMesh(baked, true);
                Matrix4x4 at = Matrix4x4.TRS(skin.transform.position, skin.transform.rotation, Vector3.one);
                for (int i = 0; i < baked.subMeshCount; i++) Graphics.RenderMesh(draw, baked, i, at);
            }
        }

        void DrawThrough(Transform root, Color color, float fill)
        {
            var filters = root.GetComponentsInChildren<MeshFilter>();
            float low = float.MaxValue, high = float.MinValue;
            foreach (var filter in filters)
                if (filter.TryGetComponent(out MeshRenderer r) && !r.forceRenderingOff)
                {
                    low = Mathf.Min(low, r.bounds.min.y);
                    high = Mathf.Max(high, r.bounds.max.y);
                }
            xrayColor.SetColor("_Color", color);
            xrayColor.SetFloat("_FillY", Mathf.Lerp(low, high, fill) + (fill >= 1f ? 1f : 0f));
            var draw = new RenderParams(xray) { matProps = xrayColor };
            foreach (var filter in filters)
                if (filter.TryGetComponent(out MeshRenderer r) && !r.forceRenderingOff)
                    for (int i = 0; i < filter.sharedMesh.subMeshCount; i++)
                        Graphics.RenderMesh(draw, filter.sharedMesh, i, filter.transform.localToWorldMatrix);
        }

        void OnFired(Vector3 origin, Vector3 end, Character hit)
        {
            gun.Shot(Time.time);
            if (hit != null || Vector3.Distance(origin, end) < match.Settings.range - 0.02f)
            {
                GameObject mark = GameObject.CreatePrimitive(PrimitiveType.Cube);
                DestroyImmediate(mark.GetComponent<Collider>());
                mark.transform.position = end;
                mark.transform.localScale = Vector3.one * 0.06f;
                Material material = mark.GetComponent<Renderer>().material;
                material.shader = Shader.Find("Universal Render Pipeline/Unlit");
                material.color = hit != null ? Color.red : Color.black;
                Destroy(material, 4f);
                Destroy(mark, 4f);
            }
            Begin("shot").Raw(",\"vy\":").Num(context.Aim.ViewYaw).Raw(",\"vp\":").Num(context.Aim.ViewPitch)
                .Raw(",\"end\":[").Num(end.x).Raw(",").Num(end.y).Raw(",").Num(end.z).Raw("],\"hit\":\"").Raw(Id(hit)).Raw("\"");
            End();
        }

        void OnDamaged(Character victim, Character attacker, float amount)
        {
            if (victim == self) Begin("hurt").Raw(",\"by\":\"").Raw(Id(attacker));
            else if (attacker == self) Begin("hit").Raw(",\"id\":\"").Raw(victim.PlayerId);
            else return;
            line.Raw("\",\"dmg\":").Num(amount);
            End();
        }

        void OnDied(Character victim, Character killer)
        {
            if (victim == self) Begin("death").Raw(",\"by\":\"").Raw(Id(killer));
            else if (killer == self) Begin("kill").Raw(",\"id\":\"").Raw(victim.PlayerId);
            else return;
            line.Raw("\"");
            End();
        }

        void OnObjective(string what, Character who, int number)
        {
            Begin(what).Raw(",\"id\":\"").Raw(who.PlayerId).Raw("\",\"n\":").Num(number);
            End();
        }

        void OnRespawned(Character c)
        {
            Begin("respawn").Raw(",\"p\":").XZ(c.transform.position);
            End();
        }

        void OnNearMiss(Character shooter, Character victim, Vector3 direction)
        {
            if (victim != self) return;
            Begin("nearmiss").Raw(",\"by\":\"").Raw(Id(shooter)).Raw("\"");
            End();
        }

        /// <summary>Gölgenin görme dışındaki her algısı; sesin türü hemen ardından gelen OnSound'da belli olur.</summary>
        void OnReported(Character enemy, Vector3 position, float confidence, float radius, SenseKind source)
        {
            if (source == SenseKind.Sight) return;
            heard = (enemy, position, confidence, radius);
            if (source == SenseKind.Hearing) heardPending = true;
            else WriteSense(Senses[(int)source]);
        }

        // Subscribed after the bot's own ears, so its report has already arrived
        void OnSound(Character source, Vector3 position, SoundKind kind)
        {
            if (!heardPending) return;
            heardPending = false;
            WriteSense(Sounds[(int)kind]);
        }

        void WriteSense(string source)
        {
            Begin("sense").Raw(",\"src\":\"").Raw(source).Raw("\",\"id\":\"").Raw(Id(heard.enemy)).Raw("\",\"p\":").XZ(heard.position)
                .Raw(",\"conf\":").Num(heard.confidence).Raw(",\"r\":").Num(heard.radius);
            End();
        }

        static string Id(Character c) => c != null ? c.PlayerId : "";

        // ---- Ekran ----

        GUIStyle big, small;
        string healthText;
        int shownHealth = -1;

        void OnGUI()
        {
            if (self == null || UnityEngine.Event.current.type != EventType.Repaint) return;
            big ??= new GUIStyle(GUI.skin.label) { fontSize = 22, alignment = TextAnchor.MiddleCenter };
            small ??= new GUIStyle(GUI.skin.label) { fontSize = 16 };
            float x = Screen.width * 0.5f, y = Screen.height * 0.5f;
            if (!match.Running) GUI.Label(new Rect(x - 300, y - 20, 600, 40), "Maç bitti, kayıt tamam. Play'den çıkabilirsin.", big);
            else if (!self.Alive) GUI.Label(new Rect(x - 300, y - 20, 600, 40), "Öldün, birazdan doğacaksın", big);
            else
            {
                GUI.DrawTexture(new Rect(x - 9, y - 1, 18, 2), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(x - 1, y - 9, 2, 18), Texture2D.whiteTexture);
                // everything here is automatic, as for bots: walk over a core, stand inside a tower
                float channel = match.Objective.ChannelProgress(self);
                if (channel > 0f) Bar(new Rect(x - 150, y + 90, 300, 28), channel, new Color(0.2f, 0.55f, 0.9f), "Kule alınıyor, içinde kal");
                else if (match.Objective.CarriedBy(self) != null) Bar(new Rect(x - 150, y + 90, 300, 28), 0f, Color.clear, "Çekirdek sende, boş kuleye götür");
            }

            int health = Mathf.CeilToInt(self.Health);
            if (health != shownHealth) healthText = (shownHealth = health).ToString();
            float full = Mathf.Clamp01(self.Health / context.MaxHealth);
            Bar(new Rect(x - 220, Screen.height * 0.82f, 440, 44), full, Color.Lerp(new Color(0.85f, 0.1f, 0.1f), new Color(0.1f, 0.65f, 0.2f), full), healthText);
            if (Time.time < markedUntil) Bar(new Rect(x - 100, 60, 200, 36), 0f, Color.clear, "İşaretlendi");
            GUI.Label(new Rect(16, 12, 300, 24), log != null ? "● KAYIT" : "Kayıt kapalı", small);
            GUI.color = SkinColor(self);
            GUI.Label(new Rect(16, 34, 300, 24), "Senin takımının rengi", small);
            GUI.color = Color.white;
            if (Cursor.lockState != CursorLockMode.Locked) GUI.Label(new Rect(x - 300, y + 40, 600, 40), "Devam etmek için ekrana tıkla", big);
        }

        /// <summary>Koyu zemin üstünde soldan dolan çubuk ve ortasında yazı; beyaz haritada da okunur.</summary>
        void Bar(Rect area, float fill, Color color, string text)
        {
            GUI.color = new Color(0.05f, 0.06f, 0.08f, 0.85f);
            GUI.DrawTexture(area, Texture2D.whiteTexture);
            GUI.color = color;
            GUI.DrawTexture(new Rect(area.x + 4, area.y + 4, (area.width - 8) * fill, area.height - 8), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(area, text, big);
        }
    }

    /// <summary>Tek bir JSON satırını yeniden kullanılan tamponda kurar; sayılar metne çevrilirken bellek ayrılmaz.</summary>
    internal sealed class JsonLine
    {
        char[] buffer = new char[1 << 15];
        int length;

        public void Clear() => length = 0;

        public void WriteTo(TextWriter writer)
        {
            Raw("\n");
            writer.Write(buffer, 0, length);
        }

        public JsonLine Raw(string text)
        {
            if (string.IsNullOrEmpty(text)) return this;
            Reserve(text.Length);
            text.CopyTo(0, buffer, length, text.Length);
            length += text.Length;
            return this;
        }

        /// <summary>Sayıyı 1/scale hassasiyetle yazar (scale 10'un kuvveti); sondaki sıfırlar atılır.</summary>
        public JsonLine Num(float value, int scale = 100)
        {
            Reserve(24);
            long n = Math.Abs(value) < 1e9f ? (long)Math.Round((double)value * scale) : 0; // NaN and infinity are not JSON
            if (n < 0) { buffer[length++] = '-'; n = -n; }
            long whole = n / scale, rest = n % scale, size = 1;
            while (whole / size >= 10) size *= 10;
            for (; size > 0; size /= 10) buffer[length++] = (char)('0' + whole / size % 10);
            if (rest == 0) return this;
            buffer[length++] = '.';
            for (long digit = scale / 10; rest > 0; rest %= digit, digit /= 10) buffer[length++] = (char)('0' + rest / digit);
            return this;
        }

        public JsonLine XZ(Vector3 v) => Raw("[").Num(v.x).Raw(",").Num(v.z).Raw("]");

        void Reserve(int count)
        {
            if (length + count > buffer.Length) Array.Resize(ref buffer, Mathf.Max(buffer.Length * 2, length + count));
        }
    }

    /// <summary>Birinci şahıs asa ve namlu parlaması; poligon ve insan oyuncu paylaşır.</summary>
    internal sealed class StaffView
    {
        const float FlashSeconds = 0.05f;
        static readonly Vector3 Home = new Vector3(0.22f, -0.21f, 0.55f);

        public readonly Transform Root;
        readonly Transform flash;
        float kick, flashUntil;

        public StaffView(Transform view)
        {
            // built at the world origin, so bounds are the staff's own; attached to the camera at the end
            Root = new GameObject("Silah").transform;
            float tip = 0.4f;
            GameObject prefab = Resources.Load<GameObject>("Winter/staff");
            if (prefab != null)
            {
                Transform staff = UnityEngine.Object.Instantiate(prefab, Root).transform;
                staff.localPosition = Vector3.zero;
                staff.localScale = Vector3.Scale(staff.localScale, new Vector3(0.28f, 0.28f, 0.47f)); // BotWinterVisual proportions, sized for first person
                foreach (var renderer in staff.GetComponentsInChildren<Renderer>())
                    tip = Mathf.Max(tip, renderer.bounds.max.z);
            }

            flash = new GameObject("Parlama").transform;
            flash.SetParent(Root, false);
            flash.localPosition = new Vector3(0, 0, tip);
            var ice = new Color(0.65f, 0.9f, 1f);
            for (int i = 0; i < 3; i++)
            {
                GameObject shard = GameObject.CreatePrimitive(PrimitiveType.Cube);
                UnityEngine.Object.DestroyImmediate(shard.GetComponent<Collider>()); // must not stop our own bullets
                shard.transform.SetParent(flash, false);
                shard.transform.localScale = new Vector3(0.14f, 0.012f, 0.012f);
                shard.transform.localRotation = Quaternion.Euler(0, 0, i * 60f);
                Material material = shard.GetComponent<Renderer>().material;
                material.color = ice;
                material.shader = Shader.Find("Universal Render Pipeline/Unlit");
            }
            var glow = flash.gameObject.AddComponent<Light>();
            glow.color = ice;
            glow.range = 3f;
            glow.intensity = 4f;
            flash.gameObject.SetActive(false);

            Root.SetParent(view, false);
            Root.localPosition = Home;
        }

        public void Tint(Color color)
        {
            var tint = new MaterialPropertyBlock();
            tint.SetColor("_BaseColor", color);
            tint.SetColor("_Color", color);
            tint.SetColor("_EmissionColor", color * 0.8f);
            foreach (var renderer in Root.GetComponentsInChildren<MeshRenderer>(true))
                for (int i = 0; i < renderer.sharedMaterials.Length; i++)
                    if (renderer.sharedMaterials[i] != null && renderer.sharedMaterials[i].name.StartsWith("Team_", StringComparison.Ordinal))
                        renderer.SetPropertyBlock(tint, i);
        }

        public void Shot(float now)
        {
            kick = 1f;
            flashUntil = now + FlashSeconds;
            flash.localRotation = Quaternion.Euler(0, 0, UnityEngine.Random.value * 360f);
        }

        public void Tick(float now, float dt)
        {
            kick *= Mathf.Exp(-14f * dt);
            Root.localPosition = Home + new Vector3(0, 0.008f, -0.07f) * kick;
            Root.localRotation = Quaternion.Euler(-6f * kick, 0, 0);
            flash.gameObject.SetActive(now < flashUntil);
        }
    }
}
#endif
