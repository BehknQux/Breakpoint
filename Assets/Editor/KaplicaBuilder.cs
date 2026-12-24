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
    const int Size = 128;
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
        ("han", 107, 108, 2),
        ("soyunma_evi", 74, 113, 0),
        ("kazan_dairesi", 94, 70, 0),
        ("degirmen", 66, 89, 2),
        ("kizak_ahiri", 75, 90, 1),
        ("buhar_avlusu", 81, 69, 1),
        ("yikik_hamam", 115, 72, 2),

        // Courtyards and street furniture.
        ("cardak", 81, 121, 0),
        ("kuyu", 97, 82, 0),
        ("sauna_ficilari", 97, 90, 1),
        ("sadirvan", 74, 84, 0),
        ("tezgah", 102, 99, 1),
        ("odun_kesme", 91, 82, 3),
        ("kizak_parki", 99, 121, 0),
        ("kaynak_aniti", 65, 83, 0),

        // Street screens and low cover.
        ("havlu_ipi", 72, 99, 0),
        ("havlu_ipi", 99, 87, 0),
        ("havlu_ipi", 82, 113, 1),
        ("havlu_ipi", 118, 101, 1),
        ("fici_dizisi", 68, 117, 0),
        ("tezgah_sirasi", 86, 94, 1),
        ("devrik_kizak", 108, 69, 0),
        ("buhar_borusu", 115, 86, 0),
        ("kutuk_istifi", 112, 103, 0),
        ("korkuluk", 122, 103, 1),
        ("kar_yigini", 81, 82, 0),

        // Perimeter and stream banks.
        ("ucurum", 65, 120, 3),
        ("cam_korusu", 87, 124, 0),
        ("ucurum", 107, 126, 0),
        ("cam_korusu", 123, 124, 0),
        ("ev_arkasi", 125, 104, 1),
        ("ucurum", 126, 92, 1),
        ("ucurum", 102, 64, 2),
        ("ev_arkasi", 65, 98, 3),
        ("cam_korusu", 64, 110, 0),
        ("ucurum", 64, 79, 2),
        ("cam_korusu", 114, 65, 0),
        ("cam_korusu", 91, 95, 0),
        ("cam_korusu", 105, 87, 0),
        ("cam_korusu", 93, 121, 0),
        ("ev_arkasi", 83, 64, 2),

        // Clutter near buildings.
        ("sandik", 78, 76, 0),
        ("kova", 71, 113, 0),
        ("kutuk", 119, 124, 0),
        ("cuval", 98, 79, 0),
        ("kardan_adam", 120, 109, 0),
        // --- districts, laid out with a script that kept streets 2 m wide and sightlines short
        // Station quarter (north-west): long sheds, sled yards, timber and copper pipes.
        ("hamam", 12, 80, 1),
        ("kazan_dairesi", 33, 112, 1),
        ("kizak_ahiri", 43, 116, 1),
        ("soyunma_evi", 17, 108, 1),
        ("tas_kulube", 36, 73, 1),
        ("kizak_ahiri", 53, 96, 0),
        ("yikik_hamam", 34, 92, 1),
        ("cay_evi", 3, 66, 2),
        ("degirmen", 54, 78, 0),
        ("ev_arkasi", 20, 125, 0),
        ("cam_korusu", 36, 124, 0),
        ("ucurum", 47, 126, 0),
        ("cam_korusu", 58, 122, 0),
        ("ucurum", 0, 108, 3),
        ("cam_korusu", 0, 99, 0),
        ("ev_arkasi", 0, 83, 3),
        ("ev_arkasi", 20, 99, 0),
        ("ev_arkasi", 49, 84, 1),
        ("kizak_parki", 31, 82, 1),
        ("kizak_parki", 54, 109, 0),
        ("cardak", 26, 116, 0),
        ("kaynak_aniti", 43, 108, 0),
        ("ucurum", 20, 73, 0),
        ("cam_korusu", 29, 69, 0),
        ("odun_kesme", 7, 102, 1),
        ("sauna_ficilari", 45, 67, 0),
        ("cam_korusu", 54, 64, 0),
        ("ucurum", 31, 105, 1),
        ("ev_arkasi", 55, 118, 1),
        ("kapi_kemeri", 61, 90, 1),
        ("odun_kesme", 36, 65, 2),
        ("ev_arkasi", 4, 104, 3),
        ("cam_korusu", 17, 119, 3),
        ("kapi_kemeri", 33, 64, 1),
        ("ucurum", 14, 123, 0),
        ("fici_dizisi", 19, 67, 1),
        ("kar_yigini", 12, 111, 1),
        ("devrik_kizak", 7, 92, 3),
        ("buhar_borusu", 5, 83, 2),
        ("kar_yigini", 49, 107, 3),
        ("kutuk_istifi", 55, 90, 0),
        ("kapi_kemeri", 6, 79, 0),
        ("kutuk", 54, 70, 3),
        ("kova", 56, 68, 2),
        ("kova", 45, 91, 0),
        ("kardan_adam", 21, 122, 3),
        ("kova", 40, 127, 0),
        ("sandik", 11, 87, 1),
        ("kutuk", 42, 110, 1),
        ("tezgah", 50, 107, 0),
        ("kaynak_aniti", 18, 77, 0),
        ("tezgah", 28, 73, 0),
        ("kaynak_aniti", 11, 104, 0),
        // Market quarter (south-west): stalls, fountains and tea houses along the canal.
        ("kaplica_evi", 7, 50, 2),
        ("han", 7, 27, 1),
        ("cay_evi", 50, 36, 1),
        ("soyunma_evi", 30, 5, 1),
        ("tas_kulube", 14, 9, 2),
        ("buhar_avlusu", 25, 25, 3),
        ("soyunma_evi", 27, 48, 0),
        ("kazan_dairesi", 50, 9, 2),
        ("cam_korusu", 0, 59, 0),
        ("ucurum", 0, 40, 3),
        ("cam_korusu", 1, 28, 0),
        ("ev_arkasi", 0, 13, 3),
        ("ucurum", 14, 0, 2),
        ("cam_korusu", 26, 0, 0),
        ("ev_arkasi", 42, 0, 2),
        ("cam_korusu", 59, 1, 0),
        ("sadirvan", 20, 41, 0),
        ("tezgah", 13, 42, 3),
        ("tezgah", 27, 40, 1),
        ("cardak", 33, 51, 0),
        ("ev_arkasi", 38, 13, 1),
        ("tezgah", 30, 19, 0),
        ("kuyu", 36, 57, 0),
        ("tezgah", 62, 55, 0),
        ("kaynak_aniti", 45, 19, 0),
        ("cardak", 52, 29, 0),
        ("cam_korusu", 59, 24, 0),
        ("ucurum", 50, 49, 2),
        ("ev_arkasi", 25, 57, 1),
        ("tezgah", 41, 60, 0),
        ("odun_kesme", 61, 9, 0),
        ("ucurum", 21, 24, 1),
        ("ev_arkasi", 4, 37, 1),
        ("ucurum", 43, 13, 1),
        ("ev_arkasi", 33, 38, 3),
        ("cam_korusu", 41, 7, 0),
        ("havlu_ipi", 7, 13, 0),
        ("fici_dizisi", 31, 13, 3),
        ("fici_dizisi", 12, 5, 0),
        ("kuyu", 20, 61, 2),
        ("ucurum", 62, 28, 3),
        ("kova", 15, 8, 0),
        ("cuval", 20, 57, 3),
        ("cuval", 37, 13, 2),
        ("sandik", 7, 59, 2),
        ("cuval", 63, 39, 3),
        ("kova", 53, 8, 2),
        ("cuval", 48, 21, 3),
        ("kutuk", 23, 37, 0),
        ("kutuk", 43, 3, 1),
        ("kaynak_aniti", 2, 34, 0),
        // Harbour quarter (south-east): warehouses, cliffs and barrels around open water.
        ("ev_arkasi", 63, 40, 3),
        ("han", 71, 25, 0),
        ("kaplica_evi", 83, 41, 1),
        ("kizak_ahiri", 90, 25, 0),
        ("tas_kulube", 105, 40, 3),
        ("yikik_hamam", 111, 21, 2),
        ("soyunma_evi", 71, 5, 1),
        ("degirmen", 109, 12, 2),
        ("soyunma_evi", 113, 53, 1),
        ("ucurum", 66, 0, 2),
        ("ev_arkasi", 76, 0, 2),
        ("cam_korusu", 124, 14, 0),
        ("ucurum", 126, 34, 1),
        ("ev_arkasi", 125, 44, 1),
        ("cam_korusu", 110, 3, 0),
        ("cam_korusu", 73, 45, 0),
        ("ucurum", 78, 60, 2),
        ("sauna_ficilari", 98, 33, 0),
        ("kizak_parki", 97, 51, 0),
        ("odun_kesme", 98, 22, 2),
        ("cam_korusu", 101, 58, 0),
        ("kuyu", 74, 55, 0),
        ("cam_korusu", 65, 15, 0),
        ("cam_korusu", 81, 16, 0),
        ("cam_korusu", 100, 10, 0),
        ("cam_korusu", 97, 1, 0),
        ("ucurum", 71, 60, 1),
        ("ev_arkasi", 95, 38, 3),
        ("ev_arkasi", 104, 17, 3),
        ("kaynak_aniti", 68, 41, 1),
        ("kapi_kemeri", 93, 58, 1),
        ("kapi_kemeri", 66, 31, 1),
        ("cam_korusu", 118, 41, 2),
        ("fici_dizisi", 101, 41, 1),
        ("korkuluk", 86, 29, 1),
        ("kar_yigini", 117, 61, 0),
        ("kar_yigini", 115, 36, 2),
        ("cuval", 123, 48, 1),
        ("kova", 69, 3, 2),
        ("sandik", 101, 55, 1),
        ("kova", 110, 19, 1),
        ("sandik", 123, 32, 3),
        ("cuval", 92, 41, 3),
        ("cuval", 87, 29, 1),
        ("tezgah", 64, 6, 0),
        ("kaynak_aniti", 111, 0, 0),
        ("kaynak_aniti", 115, 33, 0),
        ("tezgah", 80, 3, 0),
        // Former spawn corners and edges of the hot-spring quarter.
        ("tezgah", 96, 65, 0),
        ("kaynak_aniti", 79, 125, 0),
        ("tezgah", 70, 86, 0),
        // --- end districts
    };

    static readonly (string model, int west, int south, int width, int depth, int turns)[] FittedPieces =
    {
        // Retaining rocks on the dry bridge island and three other sites.
        ("karli_kaya", 82, 86, 4, 2, 0),
        ("karli_kaya", 120, 116, 3, 3, 0),
        ("karli_kaya", 103, 68, 3, 3, 0),
        ("karli_kaya", 75, 67, 3, 3, 0),

        // Short retaining walls stagger bridge and street approaches.
        ("tas_duvar", 98, 97, 3, 1, 1),
        ("ahsap_duvar", 75, 72, 3, 1, 1),
        ("tas_duvar", 90, 92, 3, 1, 0),
        ("ahsap_duvar", 113, 84, 4, 1, 1),
        ("tas_duvar", 122, 101, 3, 1, 0),
        ("ahsap_duvar", 94, 78, 4, 1, 1),
        ("tas_duvar", 116, 105, 3, 1, 0),
        ("ahsap_duvar", 85, 84, 3, 1, 0),
        ("tas_duvar", 80, 65, 3, 1, 0),
        // --- districts, laid out with a script that kept streets 2 m wide and sightlines short
        // Station quarter (north-west): long sheds, sled yards, timber and copper pipes.
        ("ahsap_duvar", 63, 74, 4, 1, 1),
        ("tas_duvar_kose", 63, 78, 1, 1, 0),
        ("ahsap_duvar", 63, 79, 4, 1, 1),
        ("tas_duvar", 61, 87, 3, 1, 1),
        ("tas_duvar", 61, 96, 4, 1, 1),
        ("tas_duvar", 60, 71, 3, 1, 1),
        ("tas_duvar_kose", 60, 74, 1, 1, 0),
        ("tas_duvar", 60, 75, 3, 1, 1),
        ("tas_duvar_kose", 53, 79, 1, 1, 0),
        ("ahsap_duvar", 50, 79, 3, 1, 0),
        ("ahsap_duvar", 53, 76, 3, 1, 1),
        ("tas_duvar", 33, 70, 3, 1, 1),
        ("tas_duvar_kose", 17, 98, 1, 1, 0),
        ("ahsap_duvar", 18, 98, 4, 1, 0),
        ("ahsap_duvar", 17, 99, 4, 1, 1),
        ("tas_duvar", 30, 96, 4, 1, 1),
        ("tas_duvar_kose", 30, 100, 1, 1, 0),
        ("tas_duvar", 30, 101, 4, 1, 1),
        ("ahsap_duvar", 58, 116, 3, 1, 0),
        ("tas_duvar_kose", 61, 116, 1, 1, 0),
        ("ahsap_duvar", 62, 116, 4, 1, 0),
        ("tas_duvar", 50, 68, 3, 1, 1),
        ("tas_duvar_kose", 50, 71, 1, 1, 0),
        ("tas_duvar", 50, 72, 4, 1, 1),
        ("tas_duvar", 11, 96, 3, 1, 1),
        ("tas_duvar_kose", 11, 99, 1, 1, 0),
        ("tas_duvar", 11, 100, 4, 1, 1),
        ("ahsap_duvar", 11, 118, 3, 1, 1),
        ("tas_duvar", 3, 79, 3, 1, 0),
        ("tas_duvar", 12, 79, 4, 1, 0),
        ("ahsap_duvar", 58, 99, 4, 1, 1),
        ("tas_duvar_kose", 58, 103, 1, 1, 0),
        ("ahsap_duvar", 58, 104, 3, 1, 1),
        ("fener", 58, 70, 1, 1, 0),
        ("ahsap_duvar", 40, 64, 4, 1, 1),
        ("tas_duvar_kose", 40, 68, 1, 1, 0),
        ("ahsap_duvar", 40, 69, 4, 1, 1),
        ("fener", 62, 79, 1, 1, 0),
        ("fener", 60, 93, 1, 1, 0),
        ("fener", 30, 78, 1, 1, 0),
        ("karli_kaya", 53, 71, 3, 3, 0),
        ("fener", 48, 66, 1, 1, 0),
        ("fener", 60, 115, 1, 1, 0),
        ("fener", 35, 65, 1, 1, 0),
        ("fener", 49, 79, 1, 1, 0),
        ("fener", 60, 86, 1, 1, 0),
        ("fener", 27, 95, 1, 1, 0),
        ("fener", 52, 125, 1, 1, 0),
        ("fener", 50, 102, 1, 1, 0),
        ("ahsap_duvar", 54, 113, 4, 1, 1),
        ("karli_kaya", 39, 121, 3, 3, 0),
        ("fener", 63, 71, 1, 1, 0),
        ("tas_duvar", 4, 98, 4, 1, 1),
        ("tas_duvar", 60, 66, 3, 1, 1),
        ("tas_duvar", 53, 112, 4, 1, 1),
        ("karli_kaya", 44, 84, 3, 3, 0),
        ("tas_duvar", 54, 108, 3, 1, 0),
        ("karli_kaya", 31, 88, 3, 3, 0),
        ("tas_duvar", 41, 67, 4, 1, 1),
        ("tas_duvar", 35, 81, 4, 1, 1),
        // Market quarter (south-west): stalls, fountains and tea houses along the canal.
        ("karli_kaya", 59, 18, 3, 3, 0),
        ("karli_kaya", 56, 21, 3, 2, 0),
        ("karli_kaya", 40, 33, 3, 3, 0),
        ("karli_kaya", 55, 60, 4, 3, 0),
        ("karli_kaya", 46, 53, 3, 3, 0),
        ("karli_kaya", 40, 49, 2, 2, 0),
        ("ahsap_duvar", 49, 44, 4, 1, 1),
        ("tas_duvar_kose", 49, 48, 1, 1, 0),
        ("ahsap_duvar", 49, 49, 3, 1, 1),
        ("tas_duvar_kose", 40, 23, 1, 1, 0),
        ("tas_duvar", 36, 23, 4, 1, 0),
        ("tas_duvar", 40, 24, 3, 1, 1),
        ("tas_duvar_kose", 26, 38, 1, 1, 0),
        ("ahsap_duvar", 22, 38, 4, 1, 0),
        ("ahsap_duvar", 26, 39, 3, 1, 1),
        ("tas_duvar", 33, 60, 4, 1, 1),
        ("ahsap_duvar", 49, 5, 4, 1, 0),
        ("tas_duvar_kose", 53, 5, 1, 1, 0),
        ("ahsap_duvar", 54, 5, 4, 1, 0),
        ("tas_duvar_kose", 46, 35, 1, 1, 0),
        ("tas_duvar", 47, 35, 3, 1, 0),
        ("tas_duvar", 46, 36, 4, 1, 1),
        ("tas_duvar", 23, 4, 3, 1, 0),
        ("tas_duvar_kose", 26, 4, 1, 1, 0),
        ("tas_duvar", 27, 4, 4, 1, 0),
        ("tas_duvar_kose", 61, 52, 1, 1, 0),
        ("ahsap_duvar", 62, 52, 3, 1, 0),
        ("ahsap_duvar", 61, 53, 3, 1, 1),
        ("ahsap_duvar", 8, 20, 4, 1, 1),
        ("ahsap_duvar", 12, 41, 4, 1, 1),
        ("tas_duvar_kose", 12, 45, 1, 1, 0),
        ("ahsap_duvar", 12, 46, 4, 1, 1),
        ("tas_duvar", 21, 23, 3, 1, 0),
        ("tas_duvar", 30, 38, 3, 1, 1),
        ("tas_duvar_kose", 30, 41, 1, 1, 0),
        ("tas_duvar", 30, 42, 3, 1, 1),
        ("fener", 37, 54, 1, 1, 0),
        ("fener", 49, 52, 1, 1, 0),
        ("fener", 60, 7, 1, 1, 0),
        ("fener", 45, 36, 1, 1, 0),
        ("fener", 34, 19, 1, 1, 0),
        ("fener", 41, 23, 1, 1, 0),
        ("fener", 58, 49, 1, 1, 0),
        ("fener", 40, 10, 1, 1, 0),
        ("fener", 24, 22, 1, 1, 0),
        ("karli_kaya", 43, 37, 3, 3, 0),
        ("fener", 57, 57, 1, 1, 0),
        ("fener", 37, 37, 1, 1, 0),
        ("karli_kaya", 55, 51, 3, 3, 0),
        ("ahsap_duvar", 32, 45, 4, 1, 1),
        ("tas_duvar", 11, 41, 4, 1, 1),
        ("fener", 24, 33, 1, 1, 0),
        ("fener", 46, 57, 1, 1, 0),
        ("ahsap_duvar", 35, 16, 4, 1, 1),
        ("ahsap_duvar", 41, 24, 3, 1, 0),
        ("tas_duvar", 45, 57, 4, 1, 1),
        ("ahsap_duvar", 20, 22, 4, 1, 0),
        ("karli_kaya", 27, 8, 3, 3, 0),
        ("fener", 36, 30, 1, 1, 0),
        ("fener", 50, 23, 1, 1, 0),
        ("ahsap_duvar", 48, 22, 4, 1, 0),
        ("fener", 36, 44, 1, 1, 0),
        ("tas_duvar", 50, 51, 3, 1, 0),
        // Harbour quarter (south-east): warehouses, cliffs and barrels around open water.
        ("karli_kaya", 64, 19, 3, 2, 0),
        ("karli_kaya", 88, 11, 3, 3, 0),
        ("karli_kaya", 77, 18, 3, 2, 0),
        ("karli_kaya", 68, 20, 2, 3, 0),
        ("tas_duvar", 68, 51, 4, 1, 1),
        ("tas_duvar_kose", 68, 55, 1, 1, 0),
        ("tas_duvar", 68, 56, 4, 1, 1),
        ("tas_duvar", 93, 55, 3, 1, 1),
        ("ahsap_duvar", 124, 45, 4, 1, 1),
        ("tas_duvar_kose", 124, 49, 1, 1, 0),
        ("ahsap_duvar", 124, 50, 4, 1, 1),
        ("tas_duvar", 123, 59, 3, 1, 1),
        ("tas_duvar_kose", 123, 62, 1, 1, 0),
        ("tas_duvar_kose", 82, 38, 1, 1, 0),
        ("ahsap_duvar", 83, 38, 3, 1, 0),
        ("ahsap_duvar", 82, 39, 4, 1, 1),
        ("tas_duvar_kose", 115, 7, 1, 1, 0),
        ("ahsap_duvar", 111, 7, 4, 1, 0),
        ("ahsap_duvar", 115, 8, 4, 1, 1),
        ("tas_duvar", 105, 33, 3, 1, 1),
        ("tas_duvar_kose", 105, 36, 1, 1, 0),
        ("tas_duvar", 105, 37, 3, 1, 1),
        ("tas_duvar", 66, 28, 3, 1, 1),
        ("tas_duvar", 66, 37, 4, 1, 1),
        ("tas_duvar_kose", 92, 37, 1, 1, 0),
        ("tas_duvar", 93, 37, 3, 1, 0),
        ("tas_duvar", 92, 38, 3, 1, 1),
        ("tas_duvar", 108, 58, 3, 1, 1),
        ("fener", 64, 13, 1, 1, 0),
        ("ahsap_duvar", 72, 45, 4, 1, 1),
        ("tas_duvar_kose", 72, 49, 1, 1, 0),
        ("ahsap_duvar", 72, 50, 3, 1, 1),
        ("ahsap_duvar", 80, 10, 3, 1, 0),
        ("ahsap_duvar", 81, 54, 4, 1, 0),
        ("tas_duvar_kose", 85, 54, 1, 1, 0),
        ("ahsap_duvar", 86, 54, 4, 1, 0),
        ("tas_duvar", 123, 36, 4, 1, 1),
        ("ahsap_duvar", 98, 40, 3, 1, 1),
        ("tas_duvar_kose", 98, 43, 1, 1, 0),
        ("ahsap_duvar", 98, 44, 3, 1, 1),
        ("ahsap_duvar", 73, 61, 3, 1, 1),
        ("ahsap_duvar", 83, 24, 3, 1, 0),
        ("tas_duvar_kose", 86, 24, 1, 1, 0),
        ("ahsap_duvar", 87, 24, 3, 1, 0),
        ("fener", 117, 41, 1, 1, 0),
        ("tas_duvar", 90, 21, 4, 1, 0),
        ("tas_duvar_kose", 94, 21, 1, 1, 0),
        ("tas_duvar", 95, 21, 4, 1, 0),
        ("tas_duvar_kose", 65, 2, 1, 1, 0),
        ("tas_duvar", 66, 2, 4, 1, 0),
        ("tas_duvar", 65, 3, 3, 1, 1),
        ("fener", 80, 11, 1, 1, 0),
        ("fener", 100, 57, 1, 1, 0),
        ("fener", 123, 49, 1, 1, 0),
        ("fener", 88, 55, 1, 1, 0),
        ("fener", 68, 35, 1, 1, 0),
        ("fener", 95, 62, 1, 1, 0),
        ("fener", 110, 2, 1, 1, 0),
        ("fener", 88, 23, 1, 1, 0),
        ("fener", 65, 26, 1, 1, 0),
        ("fener", 115, 48, 1, 1, 0),
        ("karli_kaya", 65, 12, 3, 3, 0),
        ("fener", 80, 22, 1, 1, 0),
        ("fener", 101, 16, 1, 1, 0),
        ("ahsap_duvar", 122, 39, 4, 1, 1),
        ("ahsap_duvar", 120, 62, 4, 1, 1),
        ("ahsap_duvar", 105, 56, 4, 1, 1),
        ("karli_kaya", 69, 57, 3, 3, 0),
        ("tas_duvar", 100, 17, 4, 1, 0),
        ("ahsap_duvar", 92, 22, 4, 1, 0),
        ("tas_duvar", 71, 43, 4, 1, 1),
        ("ahsap_duvar", 97, 55, 4, 1, 1),
        ("ahsap_duvar", 124, 59, 4, 1, 1),
        ("tas_duvar", 79, 10, 4, 1, 1),
        ("fener", 89, 18, 1, 1, 0),
        // Former spawn corners and edges of the hot-spring quarter.
        ("tas_duvar", 93, 64, 3, 1, 1),
        ("tas_duvar", 123, 63, 4, 1, 1),
        ("tas_duvar_kose", 73, 64, 1, 1, 0),
        ("ahsap_duvar", 74, 64, 3, 1, 0),
        ("fener", 122, 68, 1, 1, 0),
        ("fener", 114, 64, 1, 1, 0),
        ("fener", 78, 66, 1, 1, 0),
        ("fener", 78, 71, 1, 1, 0),
        ("fener", 96, 94, 1, 1, 0),
        ("ahsap_duvar", 119, 103, 4, 1, 1),
        ("tas_duvar", 76, 70, 3, 1, 0),
        ("tas_duvar", 118, 66, 4, 1, 1),
        ("ahsap_duvar", 105, 122, 4, 1, 0),
        ("tas_duvar", 124, 111, 4, 1, 1),
        ("ahsap_duvar", 119, 68, 4, 1, 1),
        ("fener", 98, 85, 1, 1, 0),
        // --- end districts
    };

    static readonly string[] NewRoofModels =
    {
        "han", "soyunma_evi", "kazan_dairesi", "degirmen", "kizak_ahiri",
    };

    static readonly Vector2Int[] Spawns =
    {
        new Vector2Int(6, 121), new Vector2Int(120, 121), new Vector2Int(6, 6), new Vector2Int(121, 6),
    };

    static readonly Vector2Int CenterCell = new Vector2Int(Size / 2, Size / 2);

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
        CheckClearArea(walkable, CenterCell, 1);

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

        ResizeArena(roots, arena.Find("Walls"), floor, match);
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
        var poses = BuildBuildings(walkable, visuals, kit, doorReport);
        foreach (var (model, area, turns, _) in placements)
        {
            if (FittedPieces.Any(piece => piece.model == model))
            {
                kit.Fit(model, visuals, area, turns * 90, 0f, 2.5f);
                continue;
            }

            Transform part = kit.Instantiate(model, visuals, model);
            bool repeated = poses.TryGetValue(model, out var pose);
            Quaternion turn = Quaternion.Euler(0f, turns * 90f, 0f);
            part.SetPositionAndRotation(Center(area, 0f) + turn * pose.offset,
                turn * Quaternion.Euler(0f, repeated ? pose.yaw : FbxNorthYaw, 0f));
            if (repeated || NewRoofModels.Contains(model))
                AddRoofHider(part, new Rect(area.x, area.y, area.width, area.height), FindRoof(part));
        }

        int coverPieces = DressCover(MaskInteriorCover(grid, placements), visuals, kit);
        string stream = BuildStream(grid, floor, visuals, kit, materials);
        SegmentWalls(arena.Find("Walls"));

        // Shots and sight stop on what is drawn; the plan boxes only block walking (windows and gaps stay open).
        foreach (Transform box in blocks) box.gameObject.layer = 2; // Ignore Raycast
        foreach (var filter in visuals.GetComponentsInChildren<MeshFilter>(true))
            if (filter.sharedMesh != null && !filter.TryGetComponent(out Collider _))
                filter.gameObject.AddComponent<MeshCollider>();

        for (int i = 0; i < pads.Length; i++) MoveToCell(pads[i], Spawns[i]);
        // The match spawns its own towers. This leftover of the Arena scene would be a block bots walk through.
        tower.gameObject.SetActive(false);
        var towerRenderer = tower.GetComponent<MeshRenderer>();
        towerRenderer.enabled = false; // CoverVisuals also draws inactive blocks
        PrefabUtility.RecordPrefabInstancePropertyModifications(tower.gameObject);
        PrefabUtility.RecordPrefabInstancePropertyModifications(towerRenderer);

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
            $"Spawn cells (team order): {string.Join(", ", Spawns.Select(CellLabel))}. Centre: {CellLabel(CenterCell)}.",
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
        if (rows.Length != Size || rows.Any(row => row.Length != Size))
            throw new InvalidDataException($"The Kaplica plan must have {Size} rows of {Size} cells.");

        var grid = new char[Size, Size];
        for (int row = 0; row < Size; row++)
        for (int x = 0; x < Size; x++)
        {
            char symbol = rows[row][x];
            if (!IsFree(symbol) && symbol != '#' && symbol != 'c' && symbol != '~')
                throw new InvalidDataException($"Unknown plan cell '{symbol}' at column {x}, row {row}.");
            int z = Size - 1 - row;
            grid[x, z] = symbol is '~' or '=' or 'r' || InOriginalBuilding(x, z) ? symbol : '.';
        }
        return grid;
    }

    static bool IsFree(char symbol) => ".i=r1234".Contains(symbol);
    static bool InGrid(Vector2Int cell) => cell.x >= 0 && cell.x < Size && cell.y >= 0 && cell.y < Size;
    static string CellLabel(Vector2Int cell) => $"({cell.x}, {cell.y})";

    static bool InOriginalBuilding(int x, int z) => Buildings.Any(building =>
        x >= building.x0 && x <= building.x1 &&
        z >= Size - 1 - building.row1 && z <= Size - 1 - building.row0);

    static List<(string model, RectInt area, int turns, List<Vector2Int> open)> StampPlacements(char[,] grid)
    {
        var footprints = JsonConvert.DeserializeObject<Dictionary<string, string[]>>(File.ReadAllText(FootprintsPath))
            ?? throw new InvalidDataException("Missing Kaplica footprints.");
        // The four original buildings can be repeated: their footprint is the plan's own drawing of them.
        foreach (var (_, model, x0, row0, x1, row1, _) in Buildings)
            footprints[model] = Enumerable.Range(row0, row1 - row0 + 1).Select(row => new string(Enumerable
                .Range(x0, x1 - x0 + 1).Select(x => grid[x, Size - 1 - row]).Select(c => c is '#' or 'c' ? c : '.').ToArray())).ToArray();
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

    // Returns how each model sits on its footprint, so repeats can be placed the same way.
    static Dictionary<string, (Vector3 offset, float yaw)> BuildBuildings(HashSet<Vector2Int> walkable, Transform visuals,
        Kit kit, List<string> report)
    {
        var poses = new Dictionary<string, (Vector3 offset, float yaw)>();
        foreach (var (name, model, x0, row0, x1, row1, doors) in Buildings)
        {
            int west = x0, east = x1;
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
                    'N' => (new Vector2Int(along, north), Vector3.forward),
                    'S' => (new Vector2Int(along, south), Vector3.back),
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

            poses.Add(model, (bestPosition - center, bestYaw));
            var footprint = new Rect(bestPosition.x - width * 0.5f, bestPosition.z - depth * 0.5f, width, depth);
            AddRoofHider(building, footprint, roof);
            string mismatches = blocked.Count == 0 ? ""
                : $" Blocked at {string.Join(", ", blocked.Select(CellLabel))}.";
            report.Add($"{name}: {probes.Count - blocked.Count}/{probes.Count} door cells clear at yaw {bestYaw}°.{mismatches}");
        }
        return poses;
    }

    static void ResizeArena(GameObject[] roots, Transform walls, Transform floor, MatchManager match)
    {
        const float middle = Size * 0.5f;
        var grid = new SerializedObject(match.Grid);
        grid.FindProperty("size").intValue = Size;
        grid.ApplyModifiedPropertiesWithoutUndo();

        floor.position = new Vector3(middle, floor.position.y, middle);
        floor.localScale = new Vector3(Size, floor.localScale.y, Size);
        PrefabUtility.RecordPrefabInstancePropertyModifications(floor);

        foreach (Transform wall in walls)
        {
            Vector3 position = wall.position, size = wall.localScale;
            bool alongX = size.x > size.z;
            float side = (alongX ? position.z : position.x) < 0f ? -0.5f : Size + 0.5f;
            wall.position = alongX ? new Vector3(middle, position.y, side) : new Vector3(side, position.y, middle);
            wall.localScale = alongX ? new Vector3(Size + 2, size.y, 1f) : new Vector3(1f, size.y, Size);
            PrefabUtility.RecordPrefabInstancePropertyModifications(wall);
        }

        // Same opening view as the Arena camera on its 64 m map.
        Transform view = roots.Select(root => root.GetComponentInChildren<Camera>()).First(item => item != null).transform;
        view.position = new Vector3(middle, Size * 69f / 64f, Size * -5.5f / 64f);
        PrefabUtility.RecordPrefabInstancePropertyModifications(view);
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

    static bool[,] MaskInteriorCover(char[,] grid,
        List<(string model, RectInt area, int turns, List<Vector2Int> open)> placements)
    {
        var repeated = placements.Where(piece => Buildings.Any(building => building.model == piece.model)).ToList();
        var cover = new bool[Size, Size];
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size; x++)
            cover[x, z] = grid[x, z] == 'c' && (InOriginalBuilding(x, z)
                || repeated.Any(piece => piece.area.Contains(new Vector2Int(x, z))));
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
