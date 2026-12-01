using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Breakpoint.Game
{
    // Runs one match: spawns 4 teams of bots at their spawn pads, respawns the dead, ends on time.
    public sealed class MatchManager : MonoBehaviour
    {
        [SerializeField] GameSettings settings;
        [SerializeField] ArenaGrid grid;
        [SerializeField] Transform[] teamSpawns = new Transform[4]; // 3x3 pads, index = team
        [SerializeField] Material[] teamMaterials = new Material[4];
        [SerializeField] BotAction[] actions;
        [SerializeField] BotProfile[] profiles;

        [Header("Cheat")]
        [Tooltip("Given to bot T1-1. Empty = no cheater.")]
        [SerializeField] Cheat cheat;

        [Header("Runtime (read only)")]
        [SerializeField] float timeLeft;
        [SerializeField] int[] teamKills = new int[4];

        public readonly List<Character> Characters = new List<Character>();
        public string MatchId { get; private set; }
        public bool Running { get; private set; }
        public float TimeLeft => timeLeft;

        System.Random rng;

        void Start()
        {
            if (actions == null || actions.Length == 0 || profiles == null || profiles.Length == 0)
            {
                Debug.LogError("[Match] Assign actions and profiles on MatchManager before starting.");
                return;
            }
            MatchId = Guid.NewGuid().ToString();
            rng = new System.Random(settings.seed != 0 ? settings.seed : Environment.TickCount);
            CheckSpawnsConnected();
            for (int team = 0; team < teamSpawns.Length; team++)
            for (int i = 0; i < settings.botsPerTeam; i++)
                CreateBot(team, i);
            timeLeft = settings.matchDuration;
            Running = true;
        }

        void Update()
        {
            if (!Running) return;
            timeLeft -= Time.deltaTime;
            if (timeLeft <= 0f)
            {
                timeLeft = 0f;
                Running = false;
                Debug.Log($"[Match] {MatchId} ended. Kills per team: {string.Join(", ", teamKills)}");
            }
        }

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
            character.Init(team, $"bot-{team + 1}-{index + 1}", settings);
            character.Died += OnDied;

            var profile = profiles[(team * settings.botsPerTeam + index) % profiles.Length];
            var cheatOrNull = team == 0 && index == 0 ? cheat : null;
            float skill = (float)rng.NextDouble();
            int seed = rng.Next();
            var brain = root.AddComponent<UtilityBrain>();
            brain.Init(character, this, grid, settings, actions, profile, cheatOrNull, skill, seed);

            character.Respawn(SpawnPoint(team), FacingCenter(team));
            Characters.Add(character);
        }

        void OnDied(Character victim, Character killer)
        {
            if (killer != null && killer.Team != victim.Team) teamKills[killer.Team]++;
            StartCoroutine(RespawnLater(victim));
        }

        IEnumerator RespawnLater(Character c)
        {
            yield return new WaitForSeconds(settings.respawnDelay);
            if (Running) c.Respawn(SpawnPoint(c.Team), FacingCenter(c.Team));
        }

        Vector3 SpawnPoint(int team)
        {
            Vector2Int cell = grid.Cell(teamSpawns[team].position);
            return ArenaGrid.Center(cell.x + rng.Next(-1, 2), cell.y + rng.Next(-1, 2));
        }

        float FacingCenter(int team)
        {
            Vector3 d = new Vector3(grid.Size / 2f, 0f, grid.Size / 2f) - teamSpawns[team].position;
            return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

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
