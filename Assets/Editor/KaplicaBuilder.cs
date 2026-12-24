using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Breakpoint.Game;
using Breakpoint.Game.Visual;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static partial class KaplicaBuilder
{
    const int Size = 64;
    const int FirstColumn = 64;
    const string PlanPath = ".claude/themes/plan/grid.txt";
    const string FootprintsPath = ".claude/themes/kaplica/footprints.json";
    const string FinalGridPath = ".claude/themes/kaplica/grid_new.txt";
    // The asymmetric hamam and kaplica_evi imports face the plan at yaw 180.
    const int FbxNorthYaw = 180;
    const string ArenaPath = "Assets/Scenes/Arena.unity";
    const string ScenePath = "Assets/Scenes/Kaplica.unity";
    const string KitPath = "Assets/Resources/Winter/Kaplica";
    const string MaterialPath = "Assets/Art/Materials/Kaplica";

    // The plan paints both perimeter rows/columns. Its coordinate differences are
    // the nominal model dimensions, and the endpoints identify the door cells.
    static readonly (string name, string model, int x0, int row0, int x1, int row1,
        (char side, int start)[] doors)[] Buildings =
    {
        ("Kubbeli hamam", "hamam", 85, 9, 99, 25, new[] { ('N', 95), ('E', 14), ('S', 94), ('W', 17) }),
        ("Kaplıca evi", "kaplica_evi", 70, 17, 82, 25, new[] { ('N', 79), ('S', 77) }),
        ("Çay evi", "cay_evi", 103, 43, 112, 53, new[] { ('W', 46), ('E', 48) }),
        ("Taş kulübe", "tas_kulube", 113, 29, 123, 38, new[] { ('N', 117), ('S', 117) }),
    };

    static readonly (string name, string hex, string texture)[] Palette =
    {
        ("stone", "#6f6a72", "stone"), ("stone_dark", "#4b4752", "stone"),
        ("timber", "#7a5541", "timber"), ("timber_dark", "#52382c", "timber"),
        ("roof", "#8a7f86", "roof"), ("snow", "#e8edf7", null),
        ("ice", "#b9dcef", null), ("water", "#5fc4c0", null),
        ("cloth", "#cfc4ae", null), ("towel", "#e4e2e6", null),
        ("glow", "#ffc46b", null), ("leaf", "#5d7049", null), ("metal", "#8d8f99", null), ("copper", "#a5653f", null),
        ("stream_bed", "#4b4752", "stone"),
    };

    static readonly (string model, int width)[] Cover =
    {
        ("tas_bank", 3), ("odun_istifi", 2), ("havlu_arabasi", 2), ("havuz_duvari", 4),
    };

    // Coordinates are the south-west cell after rotation. Positive turns take north to east.
    static readonly (string model, int west, int south, int turns)[] Placements =
    {
        // Landmarks in the former rock clusters.
        ("han", 43, 44, 2),
        ("soyunma_evi", 10, 49, 0),
        ("kazan_dairesi", 30, 6, 0),
        ("degirmen", 2, 25, 2),
        ("kizak_ahiri", 11, 26, 1),
        ("buhar_avlusu", 17, 5, 1),
        ("yikik_hamam", 51, 8, 2),

        // Courtyards and street furniture.
        ("cardak", 17, 57, 0),
        ("kuyu", 33, 18, 0),
        ("sauna_ficilari", 33, 26, 1),
        ("sadirvan", 10, 20, 0),
        ("tezgah", 38, 35, 1),
        ("odun_kesme", 27, 18, 3),
        ("kizak_parki", 35, 57, 0),
        ("kaynak_aniti", 1, 19, 0),

        // Street screens and low cover.
        ("havlu_ipi", 8, 35, 0),
        ("havlu_ipi", 35, 23, 0),
        ("havlu_ipi", 18, 49, 1),
        ("havlu_ipi", 54, 37, 1),
        ("fici_dizisi", 4, 53, 0),
        ("tezgah_sirasi", 22, 30, 1),
        ("devrik_kizak", 44, 5, 0),
        ("buhar_borusu", 51, 22, 0),
        ("kutuk_istifi", 48, 39, 0),
        ("korkuluk", 58, 39, 1),
        ("kar_yigini", 17, 18, 0),

        // Perimeter and stream banks.
        ("ucurum", 1, 56, 3),
        ("cam_korusu", 23, 60, 0),
        ("ucurum", 43, 62, 0),
        ("cam_korusu", 59, 60, 0),
        ("ev_arkasi", 61, 40, 1),
        ("ucurum", 62, 28, 1),
        ("ucurum", 38, 0, 2),
        ("ev_arkasi", 1, 34, 3),
        ("cam_korusu", 0, 46, 0),
        ("ucurum", 0, 15, 2),
        ("cam_korusu", 50, 1, 0),
        ("cam_korusu", 27, 31, 0),
        ("cam_korusu", 41, 23, 0),
        ("cam_korusu", 29, 57, 0),
        ("ev_arkasi", 19, 0, 2),

        // Clutter near buildings.
        ("sandik", 14, 12, 0),
        ("kova", 7, 49, 0),
        ("kutuk", 55, 60, 0),
        ("cuval", 34, 15, 0),
        ("kardan_adam", 56, 45, 0),
    };

    static readonly (string model, int west, int south, int width, int depth, int turns)[] FittedPieces =
    {
        // Retaining rocks on the dry bridge island and three other sites.
        ("karli_kaya", 18, 22, 4, 2, 0),
        ("karli_kaya", 56, 52, 3, 3, 0),
        ("karli_kaya", 39, 4, 3, 3, 0),
        ("karli_kaya", 11, 3, 3, 3, 0),

        // Short retaining walls stagger bridge and street approaches.
        ("tas_duvar", 34, 33, 3, 1, 1),
        ("ahsap_duvar", 11, 8, 3, 1, 1),
        ("tas_duvar", 26, 28, 3, 1, 0),
        ("ahsap_duvar", 49, 20, 4, 1, 1),
        ("tas_duvar", 58, 37, 3, 1, 0),
        ("ahsap_duvar", 30, 14, 4, 1, 1),
        ("tas_duvar", 52, 41, 3, 1, 0),
        ("ahsap_duvar", 21, 20, 3, 1, 0),
        ("tas_duvar", 16, 1, 3, 1, 0),
    };

    static readonly string[] NewRoofModels =
    {
        "han", "soyunma_evi", "kazan_dairesi", "degirmen", "kizak_ahiri",
    };

    static readonly Vector2Int[] Spawns =
    {
        new Vector2Int(5, 61), new Vector2Int(56, 57), new Vector2Int(2, 12), new Vector2Int(61, 2),
    };

    static readonly Vector2Int TowerCell = new Vector2Int(32, 32);

    static readonly Vector2Int[] Neighbours =
    {
        Vector2Int.right, Vector2Int.up, Vector2Int.left, Vector2Int.down,
    };

    [MenuItem("Breakpoint/Build Kaplica")]
    static void BuildFromMenu() => Debug.Log(Build());

    public static string Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Build Kaplica in Edit mode.");

        var grid = ReadPlan();
        var placements = StampPlacements(grid);
        var walkable = WalkableFrom(grid, Spawns[0]);
        foreach (var spawn in Spawns) CheckClearArea(walkable, spawn, 2);
        CheckClearArea(walkable, TowerCell, 1);

        var assets = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        var modelNames = Buildings.Select(building => building.model).Concat(Cover.Select(piece => piece.model))
            .Concat(placements.Select(piece => piece.model)).Concat(Banks).Append(LooseStone).Distinct();
        foreach (string model in modelNames)
        {
            string path = $"{KitPath}/{model}.fbx";
            var asset = LoadAsset<GameObject>(path);
            if (asset == null)
                throw new InvalidOperationException($"Missing model at {path}.");
            assets.Add(model, asset);
        }
        foreach (string model in Buildings.Select(building => building.model).Concat(NewRoofModels))
            if (assets[model].GetComponentsInChildren<Transform>(true).Count(item => item.name == "roof") != 1)
                throw new InvalidDataException($"{model} must have one roof object.");

        Shader shader = Shader.Find("Breakpoint/StylizedSurface");
        if (shader == null) throw new InvalidOperationException("Missing Breakpoint/StylizedSurface shader.");

        Scene scene = OpenKaplica(out bool otherScenesOpen);
        var roots = scene.GetRootGameObjects();
        Transform arena = roots.Single(root => root.name == "Arena").transform;
        Transform blocks = arena.Find("Blocks");
        Transform tower = arena.Find("Objective/Tower");
        Transform floor = arena.Find("Floor");
        var match = roots.Select(root => root.GetComponentInChildren<MatchManager>()).Single(item => item != null);
        var spawnProperty = new SerializedObject(match).FindProperty("teamSpawns");
        if (blocks == null || tower == null || floor == null || spawnProperty == null || spawnProperty.arraySize != Spawns.Length)
            throw new InvalidOperationException("Kaplica requires Arena/Blocks, the floor, the tower and four team spawn references.");

        var pads = new Transform[Spawns.Length];
        for (int i = 0; i < pads.Length; i++)
            pads[i] = spawnProperty.GetArrayElementAtIndex(i).objectReferenceValue as Transform
                ?? throw new InvalidOperationException($"Missing team {i + 1} spawn reference.");

        var materials = MakeMaterials(shader);
        var previousVisuals = arena.Find("Kaplica Visuals");
        if (previousVisuals != null) Object.DestroyImmediate(previousVisuals.gameObject);
        Transform visuals = CreateChild(arena, "Kaplica Visuals");
        // VisualDirector scans MeshRenderers below Blocks. Keep that branch collider-only.
        while (blocks.childCount > 0) Object.DestroyImmediate(blocks.GetChild(0).gameObject);

        int wallBoxes = BuildColliders(grid, '#', 2.5f, blocks);
        int coverBoxes = BuildColliders(grid, 'c', 1.1f, blocks);
        int waterBoxes = BuildColliders(grid, '~', 0.2f, blocks);

        var kit = new Kit(assets, materials);
        var doorReport = new List<string>();
        BuildBuildings(walkable, visuals, kit, doorReport);
        foreach (var (model, area, turns, _) in placements)
        {
            if (FittedPieces.Any(piece => piece.model == model))
            {
                kit.Fit(model, visuals, area, turns * 90, 0f, 2.5f);
                continue;
            }

            Transform part = kit.Instantiate(model, visuals, model);
            part.SetPositionAndRotation(Center(area, 0f), Quaternion.Euler(0f, FbxNorthYaw + turns * 90f, 0f));
            if (NewRoofModels.Contains(model))
                AddRoofHider(part, new Rect(area.x, area.y, area.width, area.height), FindRoof(part));
        }

        int coverPieces = DressCover(MaskInteriorCover(grid), visuals, kit);
        string stream = BuildStream(grid, floor, visuals, kit, materials);
        SegmentWalls(arena.Find("Walls"));

        for (int i = 0; i < pads.Length; i++) MoveToCell(pads[i], Spawns[i]);
        MoveToCell(tower, TowerCell);

        foreach (var collider in tower.GetComponentsInChildren<Collider>(true))
        {
            collider.enabled = false;
            PrefabUtility.RecordPrefabInstancePropertyModifications(collider);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
            throw new IOException($"Could not save {ScenePath}.");
        foreach (var material in materials.Values) AssetDatabase.SaveAssetIfDirty(material);

        WriteGrid(grid);

        int totalWalkable = grid.Cast<char>().Count(IsFree);
        var openCells = placements.SelectMany(piece => piece.open.Select(cell => (piece.model, cell))).ToList();
        var blockedOpen = openCells.Where(item => !walkable.Contains(item.cell))
            .Select(item => $"{item.model} {CellLabel(item.cell)}").ToList();
        var report = new List<string>
        {
            "Saved Kaplica.unity.",
            $"Plan colliders: {wallBoxes} wall, {coverBoxes} low cover, {waterBoxes} water.",
            $"Visuals: {Buildings.Length} original buildings, {placements.Count} placements, {coverPieces} interior covers, {stream}.",
            $"Walkable: {totalWalkable}. Unreachable from team spawns: {totalWalkable - walkable.Count}.",
            $"Spawn cells (team order): {string.Join(", ", Spawns.Select(CellLabel))}. Tower: {CellLabel(TowerCell)}.",
            $"New placement door/open cells reachable: {openCells.Count - blockedOpen.Count}/{openCells.Count}." +
                (blockedOpen.Count == 0 ? "" : $" Blocked at {string.Join(", ", blockedOpen)}."),
        };
        report.AddRange(doorReport);

        if (otherScenesOpen) report.Add("Other loaded scenes were preserved. Open Kaplica on its own for Play mode.");
        return string.Join("\n", report);
    }

    static void WriteGrid(char[,] grid) => File.WriteAllLines(FinalGridPath, Enumerable.Range(0, Size).Reverse()
        .Select(z => new string(Enumerable.Range(0, Size).Select(x => grid[x, z]).ToArray())));

    static char[,] ReadPlan()
    {
        var rows = File.ReadAllLines(PlanPath);
        if (rows.Length != 128 || rows.Any(row => row.Length != 128))
            throw new InvalidDataException("The Kaplica plan must have 128 rows of 128 cells.");

        var grid = new char[Size, Size];
        for (int row = 0; row < Size; row++)
        for (int x = 0; x < Size; x++)
        {
            char symbol = rows[row][x + FirstColumn];
            if (!IsFree(symbol) && symbol != '#' && symbol != 'c' && symbol != '~')
                throw new InvalidDataException($"Unknown plan cell '{symbol}' at column {x + FirstColumn}, row {row}.");
            int z = Size - 1 - row;
            grid[x, z] = symbol is '~' or '=' or 'r' || InOriginalBuilding(x, z) ? symbol : '.';
        }
        return grid;
    }

    static bool IsFree(char symbol) => ".i=r1234".Contains(symbol);
    static bool InGrid(Vector2Int cell) => cell.x >= 0 && cell.x < Size && cell.y >= 0 && cell.y < Size;
    static string CellLabel(Vector2Int cell) => $"({cell.x}, {cell.y})";

    static bool InOriginalBuilding(int x, int z) => Buildings.Any(building =>
        x >= building.x0 - FirstColumn && x <= building.x1 - FirstColumn &&
        z >= Size - 1 - building.row1 && z <= Size - 1 - building.row0);

    static List<(string model, RectInt area, int turns, List<Vector2Int> open)> StampPlacements(char[,] grid)
    {
        var footprints = JsonConvert.DeserializeObject<Dictionary<string, string[]>>(File.ReadAllText(FootprintsPath))
            ?? throw new InvalidDataException("Missing Kaplica footprints.");
        var placed = new List<(string model, RectInt area, int turns, List<Vector2Int> open)>();
        var used = new bool[Size, Size];
        foreach (var (model, west, south, turns) in Placements)
        {
            if (!footprints.TryGetValue(model, out var rows))
                throw new InvalidDataException($"Missing footprint for {model}.");
            Stamp(model, west, south, turns, rows);
        }

        foreach (var (model, west, south, width, depth, turns) in FittedPieces)
            Stamp(model, west, south, turns, Enumerable.Repeat(new string('#', width), depth).ToArray());

        return placed;

        void Stamp(string model, int west, int south, int turns, string[] rows)
        {
            int depth = rows.Length;
            int width = depth > 0 ? rows[0].Length : 0;
            if (width == 0 || rows.Any(row => row.Length != width || row.Any(c => !".#c".Contains(c))))
                throw new InvalidDataException($"Invalid footprint for {model}.");

            bool sideways = turns % 2 != 0;
            var area = new RectInt(west, south, sideways ? depth : width, sideways ? width : depth);
            var open = new List<Vector2Int>();
            for (int row = 0; row < depth; row++)
            for (int x = 0; x < width; x++)
            {
                int z = depth - 1 - row;
                // The footprint starts in plan north. Unity's positive y yaw maps +z to +x.
                var offset = turns switch
                {
                    0 => new Vector2Int(x, z),
                    1 => new Vector2Int(z, width - 1 - x),
                    2 => new Vector2Int(width - 1 - x, depth - 1 - z),
                    3 => new Vector2Int(depth - 1 - z, x),
                    _ => throw new InvalidDataException($"Invalid quarter turns for {model}."),
                };
                var cell = new Vector2Int(west, south) + offset;
                if (!InGrid(cell) || used[cell.x, cell.y] || InOriginalBuilding(cell.x, cell.y)
                    || grid[cell.x, cell.y] is '~' or '=')
                    throw new InvalidDataException($"{model} overlaps a protected cell or placement at {CellLabel(cell)}.");

                used[cell.x, cell.y] = true;
                char symbol = rows[row][x];
                if (symbol == '.') open.Add(cell);
                else grid[cell.x, cell.y] = symbol;
            }
            placed.Add((model, area, turns, open));
        }
    }

    static HashSet<Vector2Int> WalkableFrom(char[,] grid, Vector2Int start)
    {
        var region = new HashSet<Vector2Int>();
        if (!IsFree(grid[start.x, start.y])) return region;
        var queue = new Queue<Vector2Int>();
        queue.Enqueue(start);
        region.Add(start);
        while (queue.Count > 0)
        {
            var cell = queue.Dequeue();
            foreach (var direction in Neighbours)
            {
                var next = cell + direction;
                if (InGrid(next) && IsFree(grid[next.x, next.y]) && region.Add(next))
                    queue.Enqueue(next);
            }
        }
        return region;
    }

    static void CheckClearArea(HashSet<Vector2Int> region, Vector2Int center, int radius)
    {
        for (int z = -radius; z <= radius; z++)
        for (int x = -radius; x <= radius; x++)
        {
            var cell = center + new Vector2Int(x, z);
            if (!region.Contains(cell))
                throw new InvalidDataException($"The pad at {CellLabel(center)} is blocked at {CellLabel(cell)}.");
        }
    }

    static Scene OpenKaplica(out bool otherScenesOpen)
    {
        if (!File.Exists(ScenePath) && !AssetDatabase.CopyAsset(ArenaPath, ScenePath))
            throw new IOException($"Could not copy {ArenaPath} to {ScenePath}.");

        Scene scene = SceneManager.GetSceneByPath(ScenePath);
        if (!scene.isLoaded)
        {
            bool dirtyScene = Enumerable.Range(0, SceneManager.sceneCount)
                .Any(index => SceneManager.GetSceneAt(index).isDirty);
            scene = EditorSceneManager.OpenScene(ScenePath, dirtyScene ? OpenSceneMode.Additive : OpenSceneMode.Single);
        }
        SceneManager.SetActiveScene(scene);
        otherScenesOpen = SceneManager.sceneCount > 1;
        return scene;
    }

    static T LoadAsset<T>(string path) where T : Object
    {
        T asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (asset != null || !File.Exists(path)) return asset;
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        return AssetDatabase.LoadAssetAtPath<T>(path);
    }

    static Dictionary<string, Material> MakeMaterials(Shader shader)
    {
        if (!AssetDatabase.IsValidFolder(MaterialPath))
            AssetDatabase.CreateFolder("Assets/Art/Materials", "Kaplica");

        var materials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, hex, source) in Palette)
        {
            string path = $"{MaterialPath}/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            ColorUtility.TryParseHtmlString(hex, out Color color);
            // Dokulu yüzeyde renk dokudan gelir; ton yalnız koyu/açık farkı verir.
            Color tint = source == null ? color : Color.white * (name.EndsWith("_dark") ? 0.95f : name == "stream_bed" ? 0.5f : 1.35f);
            tint.a = 1f;
            material.SetColor("_BaseColor", tint);
            material.SetColor("_EmissionColor", name == "glow" ? color * 0.6f : Color.black);
            material.SetVector("_TileSize", new Vector4(3f, 3f, 0f, 0f));
            material.SetFloat("_SnowAmount", 0f);
            material.SetFloat("_Smoothness", name is "ice" or "water" ? 0.6f : 0.05f);
            material.SetTexture("_BaseMap", FindTexture(source, "color"));
            material.SetTexture("_BumpMap", FindTexture(source, "normal"));
            material.SetTexture("_OcclusionMap", FindTexture(source, "occlusion") ?? FindTexture(source, "ao"));
            EditorUtility.SetDirty(material);
            materials.Add(name, material);
        }
        return materials;
    }

    static Texture2D FindTexture(string source, string suffix) => source == null
        ? null : LoadAsset<Texture2D>($"Assets/Art/Textures/kap_{source}_{suffix}.png");

    static Transform CreateChild(Transform parent, string name)
    {
        var child = new GameObject(name).transform;
        child.SetParent(parent, false);
        return child;
    }

    static void MoveToCell(Transform target, Vector2Int cell)
    {
        Vector3 position = ArenaGrid.Center(cell.x, cell.y);
        position.y = target.position.y;
        target.position = position;
        PrefabUtility.RecordPrefabInstancePropertyModifications(target);
    }

    static bool[,] Mask(char[,] grid, char symbol)
    {
        var mask = new bool[Size, Size];
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size; x++)
            mask[x, z] = grid[x, z] == symbol;
        return mask;
    }

    static bool Contains(bool[,] mask, RectInt area)
    {
        if (area.xMin < 0 || area.yMin < 0 || area.xMax > Size || area.yMax > Size) return false;
        for (int z = area.yMin; z < area.yMax; z++)
        for (int x = area.xMin; x < area.xMax; x++)
            if (!mask[x, z]) return false;
        return true;
    }

    static void Consume(bool[,] mask, RectInt area)
    {
        for (int z = area.yMin; z < area.yMax; z++)
        for (int x = area.xMin; x < area.xMax; x++)
            mask[x, z] = false;
    }

    static IEnumerable<RectInt> Merge(bool[,] mask)
    {
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size; x++)
        {
            if (!mask[x, z]) continue;
            int width = 1;
            while (x + width < Size && mask[x + width, z]) width++;
            int depth = 1;
            while (Contains(mask, new RectInt(x, z + depth, width, 1))) depth++;
            var area = new RectInt(x, z, width, depth);
            Consume(mask, area);
            yield return area;
        }
    }

    static Vector3 Center(RectInt area, float height) =>
        new Vector3(area.xMin + area.width * 0.5f, height, area.yMin + area.height * 0.5f);

    static int BuildColliders(char[,] grid, char symbol, float height, Transform parent)
    {
        int count = 0;
        foreach (var area in Merge(Mask(grid, symbol)))
        {
            Transform item = CreateChild(parent, $"Plan {symbol} {area.x},{area.y}");
            item.position = Center(area, height * 0.5f);
            item.gameObject.AddComponent<BoxCollider>().size = new Vector3(area.width, height, area.height);
            count++;
        }
        return count;
    }

    static void BuildBuildings(HashSet<Vector2Int> walkable, Transform visuals, Kit kit,
        List<string> report)
    {
        foreach (var (name, model, x0, row0, x1, row1, doors) in Buildings)
        {
            int west = x0 - FirstColumn, east = x1 - FirstColumn;
            int south = Size - 1 - row1, north = Size - 1 - row0;
            int width = x1 - x0, depth = row1 - row0;
            var center = new Vector3(west + 0.5f + width * 0.5f, 0f, south + 0.5f + depth * 0.5f);
            Transform building = kit.Instantiate(model, visuals, name);
            Transform roof = FindRoof(building);
            var bodyBounds = Kit.BoundsInPart(building, roof);

            var probes = new List<(Vector2Int cell, Vector3 outward)>();
            foreach (var (side, start) in doors)
            for (int step = 0; step < 2; step++)
            {
                int along = start + step;
                probes.Add(side switch
                {
                    'N' => (new Vector2Int(along - FirstColumn, north), Vector3.forward),
                    'S' => (new Vector2Int(along - FirstColumn, south), Vector3.back),
                    'W' => (new Vector2Int(west, Size - 1 - along), Vector3.left),
                    'E' => (new Vector2Int(east, Size - 1 - along), Vector3.right),
                    _ => throw new InvalidDataException($"Unknown door side '{side}' on {name}."),
                });
            }

            var colliders = new List<MeshCollider>();
            int bestScore = -1;
            float bestOffset = float.PositiveInfinity;
            Vector3 bestPosition = center;
            int bestYaw = 0;
            var blocked = new List<Vector2Int>();
            try
            {
                foreach (var filter in building.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (filter.sharedMesh == null) continue;
                    var collider = filter.gameObject.AddComponent<MeshCollider>();
                    collider.sharedMesh = filter.sharedMesh;
                    colliders.Add(collider);
                }
                if (colliders.Count == 0) throw new InvalidDataException($"{name} has no meshes to probe.");

                bool nativeAxes = AxisFit(bodyBounds.size.x, bodyBounds.size.z, width, depth)
                    <= AxisFit(bodyBounds.size.z, bodyBounds.size.x, width, depth);
                for (int turn = 0; turn < 4; turn++)
                {
                    if ((turn % 2 == 0) != nativeAxes) continue;
                    Quaternion rotation = Quaternion.Euler(0f, turn * 90f, 0f);
                    for (int dz = -2; dz <= 2; dz++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        Vector3 offset = new Vector3(dx * 0.25f, 0f, dz * 0.25f);
                        building.SetPositionAndRotation(center + offset, rotation);
                        Physics.SyncTransforms();

                        int score = 0;
                        foreach (var (cell, outward) in probes)
                            if (DoorClear(cell, outward, colliders)) score++;
                        float distance = offset.sqrMagnitude;
                        if (score < bestScore || (score == bestScore && distance >= bestOffset)) continue;
                        bestScore = score;
                        bestOffset = distance;
                        bestPosition = building.position;
                        bestYaw = turn * 90;
                    }
                }

                building.SetPositionAndRotation(bestPosition, Quaternion.Euler(0f, bestYaw, 0f));
                Physics.SyncTransforms();
                foreach (var (cell, outward) in probes)
                    if (!walkable.Contains(cell) ||
                        !walkable.Contains(cell + new Vector2Int((int)outward.x, (int)outward.z)) ||
                        !DoorClear(cell, outward, colliders))
                        blocked.Add(cell);
            }
            finally
            {
                foreach (var collider in colliders) Object.DestroyImmediate(collider);
            }

            var footprint = new Rect(bestPosition.x - width * 0.5f, bestPosition.z - depth * 0.5f, width, depth);
            AddRoofHider(building, footprint, roof);
            string mismatches = blocked.Count == 0 ? ""
                : $" Blocked at {string.Join(", ", blocked.Select(CellLabel))}.";
            report.Add($"{name}: {probes.Count - blocked.Count}/{probes.Count} door cells clear at yaw {bestYaw}°.{mismatches}");
        }
    }

    static float AxisFit(float x, float z, int width, int depth) =>
        Mathf.Abs(x - width) + Mathf.Abs(z - depth);

    static bool DoorClear(Vector2Int cell, Vector3 outward, List<MeshCollider> colliders)
    {
        Vector3 across = Vector3.Cross(Vector3.up, outward);
        Vector3 center = ArenaGrid.Center(cell.x, cell.y) + Vector3.up;
        // Probe across the thickness of the perimeter wall from both faces, including jamb clearance.
        for (int sample = -1; sample <= 1; sample++)
        {
            Vector3 point = center + across * (sample * 0.2f);
            var outside = new Ray(point + outward * 1.45f, -outward);
            var inside = new Ray(point - outward * 1.45f, outward);
            foreach (var collider in colliders)
                if (collider.Raycast(outside, out _, 2.9f) || collider.Raycast(inside, out _, 2.9f))
                    return false;
        }
        return true;
    }

    static Transform FindRoof(Transform building) => building.GetComponentsInChildren<Transform>(true)
        .Single(item => item != building && item.name == "roof");

    static void AddRoofHider(Transform building, Rect footprint, Transform roof) => building.gameObject
        .AddComponent<RoofHider>().Configure(footprint, roof.GetComponentsInChildren<Renderer>(true));

    static bool[,] MaskInteriorCover(char[,] grid)
    {
        var cover = new bool[Size, Size];
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size; x++)
            cover[x, z] = grid[x, z] == 'c' && InOriginalBuilding(x, z);
        return cover;
    }

    static int DressCover(bool[,] cover, Transform parent, Kit kit)
    {
        var placed = new int[Size, Size];
        int count = 0;
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size; x++)
        {
            if (!cover[x, z]) continue;
            var longest = LongestRun(cover, x, z, 4, out bool vertical);
            int available = Mathf.Max(longest.width, longest.height);
            int selected = 0, bestScore = int.MinValue;
            RectInt run = longest;
            for (int step = 0; step < Cover.Length; step++)
            {
                int index = (count + step) % Cover.Length;
                int width = Mathf.Min(available, Cover[index].width);
                var candidate = Run(x, z, width, vertical);
                int penalty = TouchesCover(placed, candidate, index + 1) ? 10 : 0;
                int score = -Mathf.Abs(available - Cover[index].width) - penalty;
                if (score <= bestScore) continue;
                bestScore = score;
                selected = index;
                run = candidate;
            }

            int yaw = (vertical ? 90 : 0) + (count % 2) * 180;
            kit.Fit(Cover[selected].model, parent, run, yaw, 0f, 1.1f);
            for (int zz = z; zz < run.yMax; zz++)
            for (int xx = x; xx < run.xMax; xx++)
                placed[xx, zz] = selected + 1;
            Consume(cover, run);
            count++;
        }
        return count;
    }

    static bool TouchesCover(int[,] placed, RectInt run, int kind)
    {
        for (int z = run.yMin; z < run.yMax; z++)
        for (int x = run.xMin; x < run.xMax; x++)
        foreach (var direction in Neighbours)
        {
            var cell = new Vector2Int(x, z) + direction;
            if (InGrid(cell) && placed[cell.x, cell.y] == kind) return true;
        }
        return false;
    }

    static RectInt Run(int x, int z, int length, bool vertical) =>
        vertical ? new RectInt(x, z, 1, length) : new RectInt(x, z, length, 1);

    static RectInt LongestRun(bool[,] mask, int x, int z, int max, out bool vertical)
    {
        for (int length = max; length > 1; length--)
        {
            var alongX = Run(x, z, length, false);
            var alongZ = Run(x, z, length, true);
            bool fitsX = Contains(mask, alongX), fitsZ = Contains(mask, alongZ);
            if (!fitsX && !fitsZ) continue;
            vertical = fitsZ && (!fitsX || (x + z) % 2 == 0);
            return vertical ? alongZ : alongX;
        }
        vertical = (x + z) % 2 == 0;
        return new RectInt(x, z, 1, 1);
    }

    sealed class Kit
    {
        readonly Dictionary<string, GameObject> assets;
        readonly Dictionary<string, Material> materials;
        readonly Dictionary<string, Bounds> bounds = new();

        public Kit(Dictionary<string, GameObject> assets, Dictionary<string, Material> materials)
        {
            this.assets = assets;
            this.materials = materials;
        }

        public Transform Instantiate(string model, Transform parent, string name)
        {
            Transform part = CreateChild(parent, name);
            var visual = Object.Instantiate(assets[model], part, false);
            visual.name = model;
            foreach (var collider in visual.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(collider);
            foreach (var renderer in visual.GetComponentsInChildren<Renderer>(true))
            {
                Material[] slots = renderer.sharedMaterials;
                for (int i = 0; i < slots.Length; i++)
                {
                    if (slots[i] == null) continue;
                    string slotName = slots[i].name;
                    if ((model is "buhar_borusu" or "kazan_dairesi") &&
                        slotName.Equals("metal", StringComparison.OrdinalIgnoreCase))
                        slotName = "copper";
                    if (materials.TryGetValue(slotName, out var material)) slots[i] = material;
                }
                renderer.sharedMaterials = slots;
            }
            return part;
        }

        public void Fit(string model, Transform parent, RectInt area, int yaw, float ground, float height = 0f)
        {
            Transform part = Instantiate(model, parent, model);
            if (!bounds.TryGetValue(model, out var local))
                bounds[model] = local = BoundsInPart(part);

            bool rotated = yaw % 180 != 0;
            float width = rotated ? area.height : area.width;
            float depth = rotated ? area.width : area.height;
            part.localScale = new Vector3(width / local.size.x, height > 0f ? height / local.size.y : 1f,
                depth / local.size.z);
            part.rotation = Quaternion.Euler(0f, yaw, 0f);
            Vector3 pivot = new Vector3(local.center.x, local.min.y, local.center.z);
            part.position = Center(area, ground) - part.TransformVector(pivot);
        }

        public void Box(Transform parent, string name, string material, Vector3 center, Vector3 size, Vector3 forward)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            Object.DestroyImmediate(box.GetComponent<Collider>());
            box.transform.SetParent(parent, false);
            // Timber grain runs along local z.
            box.transform.SetPositionAndRotation(center, Quaternion.LookRotation(forward));
            box.transform.localScale = size;
            box.GetComponent<MeshRenderer>().sharedMaterial = materials[material];
        }

        public static Bounds BoundsInPart(Transform part, Transform excluded = null)
        {
            Bounds bounds = default;
            bool hasBounds = false;
            foreach (var filter in part.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null || (excluded != null && filter.transform.IsChildOf(excluded))) continue;
                var local = filter.sharedMesh.bounds;
                Matrix4x4 toPart = part.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                for (int index = 0; index < 8; index++)
                {
                    var corner = new Vector3((index & 1) == 0 ? local.min.x : local.max.x,
                        (index & 2) == 0 ? local.min.y : local.max.y,
                        (index & 4) == 0 ? local.min.z : local.max.z);
                    Vector3 point = toPart.MultiplyPoint3x4(corner);
                    if (hasBounds) bounds.Encapsulate(point);
                    else { bounds = new Bounds(point, Vector3.zero); hasBounds = true; }
                }
            }
            if (bounds.size.x <= 0f || bounds.size.y <= 0f || bounds.size.z <= 0f)
                throw new InvalidDataException($"{part.name} has invalid mesh bounds.");
            return bounds;
        }
    }
}
