using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Tilemaps;

// Builds the bunker showcase wing: imports the atlas, slices tiles+props,
// creates layer palettes and prop prefabs, assembles a 3-room wing prefab and
// a separate test scene, then renders a preview PNG. Main scene is untouched.
public static class BunkerShowcaseAuthoring
{
    const string Root = "Assets/_Project/art/Sprites/Environment/BunkerShowcase";
    const string Atlas = Root + "/BunkerShowcaseAtlas.png";
    const string TilesDir = Root + "/Tiles";
    const string PalDir = Root + "/Palettes";
    const string PropDir = "Assets/_Project/prefabs/Bunker/Showcase";
    const string WingPrefab = "Assets/_Project/prefabs/Bunker/Showcase/p_BunkerShowcaseWing.prefab";
    const string ScenePath = "Assets/_Project/Scenes/Showcase/BunkerShowcase.unity";
    const string PreviewPath = "C:/Users/GERA/.qwen/tmp/bunker/preview.png";
    const int AtlasH = 512;

    // name -> top-origin rect (x, y, w, h)
    static readonly Dictionary<string, int[]> Rects = new Dictionary<string, int[]>
    {
        {"floor_metal", new[]{0,0,32,32}}, {"floor_metal_var", new[]{32,0,32,32}},
        {"floor_concrete", new[]{64,0,32,32}}, {"floor_concrete_var", new[]{96,0,32,32}},
        {"floor_grate", new[]{128,0,32,32}}, {"floor_hazard", new[]{160,0,32,32}},
        {"floor_dark", new[]{192,0,32,32}}, {"floor_stain", new[]{224,0,32,32}},
        {"wall_face", new[]{0,32,32,32}}, {"wall_cap", new[]{32,32,32,32}},
        {"wall_left", new[]{64,32,32,32}}, {"wall_right", new[]{96,32,32,32}},
        {"wall_corner_tl", new[]{128,32,32,32}}, {"wall_corner_tr", new[]{160,32,32,32}},
        {"floor_cable", new[]{0,64,32,32}}, {"floor_vent", new[]{32,64,32,32}}, {"rug", new[]{64,64,32,32}},
        {"bed", new[]{0,256,64,40}}, {"sofa", new[]{64,256,64,36}}, {"table", new[]{128,256,48,32}},
        {"chair", new[]{176,256,24,28}}, {"terminal", new[]{200,256,40,40}}, {"server", new[]{240,256,32,56}},
        {"locker", new[]{272,256,32,56}}, {"capsule", new[]{304,256,40,64}}, {"lamp", new[]{344,256,24,40}},
        {"plant", new[]{368,256,28,36}}, {"crate", new[]{400,256,32,32}},
        {"trophyShelf", new[]{0,320,48,48}}, {"researchDesk", new[]{48,320,56,40}}, {"pipes", new[]{104,320,64,24}},
        {"wires", new[]{168,320,48,24}}, {"ventFan", new[]{216,320,32,32}}, {"coffee", new[]{248,320,28,36}},
        {"doorPanel", new[]{280,320,32,40}}, {"doorFrame", new[]{312,320,36,44}},
        {"ceilLamp", new[]{348,320,32,16}}, {"microscope", new[]{380,320,24,28}},
        {"bookshelf", new[]{408,320,32,48}}, {"barrel", new[]{440,320,24,32}}, {"wallScreen", new[]{464,320,40,28}},
        {"plantFlower", new[]{440,256,28,36}},
    };

    static readonly string[] TileNames =
    {
        "floor_metal","floor_metal_var","floor_concrete","floor_concrete_var","floor_grate",
        "floor_hazard","floor_dark","floor_stain","wall_face","wall_cap","wall_left","wall_right",
        "wall_corner_tl","wall_corner_tr","floor_cable","floor_vent","rug"
    };

    static readonly string[] PropNames =
    {
        "bed","sofa","table","chair","terminal","server","locker","capsule","lamp","plant","crate",
        "trophyShelf","researchDesk","pipes","wires","ventFan","coffee","doorPanel","doorFrame","ceilLamp","microscope",
        "bookshelf","barrel","wallScreen","plantFlower"
    };

    [MenuItem("Tools/Subject42/Dev/Authoring/Environment/Build bunker showcase")]
    public static void Run()
    {
        AssetDatabase.Refresh();
        var errors = new List<string>();
        var sprites = ImportAndSlice(errors);

        Directory.CreateDirectory(TilesDir);
        Directory.CreateDirectory(PalDir);
        Directory.CreateDirectory(PropDir);
        Directory.CreateDirectory("Assets/_Project/Scenes/Showcase");
        AssetDatabase.Refresh();

        var tiles = MakeTiles(sprites, errors);
        MakePalettes(tiles, errors);
        var propPrefabs = MakePropPrefabs(sprites, errors);
        BuildWing(tiles, propPrefabs, errors);
        BuildSceneAndRender(errors);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        if (errors.Count > 0)
            throw new Exception("BunkerShowcaseAuthoring failed:\n" + string.Join("\n", errors));
        Debug.Log("BUNKER SHOWCASE OK: wing prefab + palettes + prop prefabs + test scene; preview at " + PreviewPath);
    }

    static Dictionary<string, Sprite> ImportAndSlice(List<string> errors)
    {
        var importer = AssetImporter.GetAtPath(Atlas) as TextureImporter;
        if (importer == null) { errors.Add("atlas missing"); return new Dictionary<string, Sprite>(); }
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Multiple;
        importer.spritePixelsPerUnit = 32;
        importer.filterMode = FilterMode.Point;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        var meta = new SpriteMetaData[Rects.Count];
        var i = 0;
        foreach (var kv in Rects)
        {
            var r = kv.Value;
            meta[i].name = kv.Key;
            meta[i].rect = new Rect(r[0], AtlasH - r[1] - r[3], r[2], r[3]);
            bool isTile = TileNames.Contains(kv.Key);
            meta[i].alignment = isTile ? (int)SpriteAlignment.Center : (int)SpriteAlignment.BottomCenter;
            meta[i].pivot = isTile ? new Vector2(.5f, .5f) : new Vector2(.5f, 0f);
            i++;
        }
        importer.spritesheet = meta;
        importer.SaveAndReimport();
        var result = new Dictionary<string, Sprite>();
        foreach (var s in AssetDatabase.LoadAllAssetsAtPath(Atlas).OfType<Sprite>())
            result[s.name] = s;
        foreach (var name in Rects.Keys)
            if (!result.ContainsKey(name)) errors.Add("sprite not loaded: " + name);
        return result;
    }

    static Dictionary<string, Tile> MakeTiles(Dictionary<string, Sprite> sprites, List<string> errors)
    {
        var tiles = new Dictionary<string, Tile>();
        foreach (var name in TileNames)
        {
            if (!sprites.TryGetValue(name, out var sp)) continue;
            var path = $"{TilesDir}/{name}.asset";
            var tile = AssetDatabase.LoadAssetAtPath<Tile>(path);
            if (tile == null) { tile = ScriptableObject.CreateInstance<Tile>(); AssetDatabase.CreateAsset(tile, path); }
            tile.sprite = sp;
            tile.color = Color.white;
            tile.colliderType = Tile.ColliderType.None;
            EditorUtility.SetDirty(tile);
            tiles[name] = tile;
        }
        return tiles;
    }

    static void MakePalettes(Dictionary<string, Tile> tiles, List<string> errors)
    {
        var groups = new Dictionary<string, string[]>
        {
            {"Ground", new[]{"floor_metal","floor_metal_var","floor_concrete","floor_concrete_var","floor_grate","floor_hazard","floor_dark","floor_stain"}},
            {"Walls", new[]{"wall_face","wall_cap","wall_left","wall_right","wall_corner_tl","wall_corner_tr"}},
            {"Decor", new[]{"floor_cable","floor_vent","rug"}},
        };
        foreach (var g in groups)
        {
            var go = new GameObject(g.Key);
            var grid = go.AddComponent<Grid>();
            grid.cellSize = Vector3.one;
            var tmGo = new GameObject("Layer1");
            tmGo.transform.SetParent(go.transform, false);
            var tm = tmGo.AddComponent<Tilemap>();
            var tr = tmGo.AddComponent<TilemapRenderer>();
            tr.sortingOrder = 0;
            for (var k = 0; k < g.Value.Length; k++)
                if (tiles.TryGetValue(g.Value[k], out var t)) tm.SetTile(new Vector3Int(k, 0, 0), t);
            PrefabUtility.SaveAsPrefabAsset(go, $"{PalDir}/{g.Key}.prefab");
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    static Dictionary<string, GameObject> MakePropPrefabs(Dictionary<string, Sprite> sprites, List<string> errors)
    {
        var prefabs = new Dictionary<string, GameObject>();
        foreach (var name in PropNames)
        {
            if (!sprites.TryGetValue(name, out var sp)) continue;
            var go = new GameObject("p_sc_" + name);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sp;
            sr.sortingLayerName = "Midground";
            sr.sortingOrder = 1;
            if (name == "lamp" || name == "ceilLamp")
            {
                var lightGo = new GameObject("Light2D");
                lightGo.transform.SetParent(go.transform, false);
                lightGo.transform.localPosition = new Vector3(0, name == "lamp" ? 1.1f : .3f, 0);
                var l = lightGo.AddComponent<Light2D>();
                l.lightType = Light2D.LightType.Point;
                var so = new SerializedObject(l);
                var layersProp = so.FindProperty("m_ApplyToSortingLayers");
                var layerIds = SortingLayer.layers.Select(sl => sl.id).ToArray();
                layersProp.arraySize = layerIds.Length;
                for (var k = 0; k < layerIds.Length; k++)
                    layersProp.GetArrayElementAtIndex(k).intValue = layerIds[k];
                so.ApplyModifiedPropertiesWithoutUndo();
                l.blendStyleIndex = 1;
                l.color = new Color(1f, .8f, .5f);
                l.intensity = 1.8f;
                l.pointLightOuterRadius = 6f;
                l.pointLightInnerRadius = 1.2f;
                l.falloffIntensity = .5f;
            }
            var path = $"{PropDir}/p_sc_{name}.prefab";
            PrefabUtility.SaveAsPrefabAsset(go, path);
            UnityEngine.Object.DestroyImmediate(go);
            prefabs[name] = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }
        return prefabs;
    }

    static void BuildWing(Dictionary<string, Tile> tiles, Dictionary<string, GameObject> props, List<string> errors)
    {
        var go = new GameObject("p_BunkerShowcaseWing");
        _wingRoot = go.transform;
        var grid = go.AddComponent<Grid>();
        grid.cellSize = Vector3.one;
        var ground = NewLayer(go, "Ground", "Background", 0);
        var decor = NewLayer(go, "Decor", "Background", 1);
        var walls = NewLayer(go, "Walls", "Midground", 0);

        // rooms: interior bounds (x0,y0,x1,y1)
        var rest = new[] { 2, 16, 15, 23 };
        var capsule = new[] { 20, 16, 33, 23 };
        var corridor = new[] { 2, 11, 33, 14 };
        var research = new[] { 2, 2, 33, 9 };

        FillFloor(ground, rest, "floor_metal", "floor_metal_var");
        FillFloor(ground, capsule, "floor_dark", "floor_metal");
        FillFloor(ground, corridor, "floor_concrete", "floor_concrete_var");
        FillFloor(ground, research, "floor_metal", "floor_stain");

        RoomWalls(walls, rest, new[] { 8, 9 });      // door gap south
        RoomWalls(walls, capsule, new[] { 26, 27 });
        RoomWalls(walls, research, null);
        // corridor north wall already room south walls; corridor south = research north wall
        for (var x = corridor[0]; x <= corridor[2]; x++)
        {
            if (x < rest[0] - 1 || x > rest[2] + 1) SetWall(walls, x, 15, "wall_cap");
            if (x < capsule[0] - 1 || x > capsule[2] + 1) SetWall(walls, x, 15, "wall_cap");
        }
        for (var x = research[0]; x <= research[2]; x++)
            if (x < 16 || x > 17) SetWall(walls, x, 10, "wall_face");
        // research door gap at x16,17 y10
        // corridor side caps
        for (var y = 11; y <= 14; y++) { SetWall(walls, 1, y, "wall_cap"); SetWall(walls, 34, y, "wall_cap"); }

        // decor
        for (var x = 6; x <= 11; x++) for (var y = 18; y <= 20; y++) decor.SetTile(new Vector3Int(x, y, 0), tiles["rug"]);
        decor.SetTile(new Vector3Int(8, 15, 0), tiles["floor_hazard"]);
        decor.SetTile(new Vector3Int(9, 15, 0), tiles["floor_hazard"]);
        decor.SetTile(new Vector3Int(26, 15, 0), tiles["floor_hazard"]);
        decor.SetTile(new Vector3Int(27, 15, 0), tiles["floor_hazard"]);
        decor.SetTile(new Vector3Int(16, 10, 0), tiles["floor_hazard"]);
        decor.SetTile(new Vector3Int(17, 10, 0), tiles["floor_hazard"]);
        for (var x = 4; x <= 30; x += 6) decor.SetTile(new Vector3Int(x, 12, 0), tiles["floor_cable"]);
        decor.SetTile(new Vector3Int(20, 8, 0), tiles["floor_vent"]);

        // props: name, tileX, tileY (bottom-center pivot)
        Place(props, "sofa", 4, 21); Place(props, "table", 8, 19); Place(props, "chair", 11, 18);
        Place(props, "plant", 2, 22); Place(props, "lamp", 14, 22); Place(props, "coffee", 13, 16);
        Place(props, "crate", 2, 16); Place(props, "trophyShelf", 12, 22);
        Place(props, "capsule", 21, 17); Place(props, "capsule", 25, 17); Place(props, "capsule", 29, 17);
        Place(props, "server", 33, 21); Place(props, "terminal", 31, 16); Place(props, "locker", 20, 21);
        Place(props, "ceilLamp", 24, 23); Place(props, "ceilLamp", 29, 23);
        Place(props, "researchDesk", 4, 4); Place(props, "researchDesk", 11, 4); Place(props, "microscope", 6, 6);
        Place(props, "terminal", 17, 4); Place(props, "trophyShelf", 28, 4); Place(props, "server", 33, 7);
        Place(props, "locker", 2, 7); Place(props, "ventFan", 22, 8); Place(props, "plant", 33, 2);
        Place(props, "pipes", 6, 9); Place(props, "wires", 14, 9); Place(props, "crate", 24, 2);
        Place(props, "ceilLamp", 8, 9); Place(props, "ceilLamp", 18, 9); Place(props, "ceilLamp", 28, 9);
        Place(props, "ceilLamp", 8, 14); Place(props, "ceilLamp", 18, 14); Place(props, "ceilLamp", 28, 14);
        Place(props, "lamp", 2, 14); Place(props, "lamp", 33, 14);
        // denser dressing
        Place(props, "bookshelf", 6, 22); Place(props, "bookshelf", 9, 22);
        Place(props, "barrel", 15, 16); Place(props, "chair", 6, 18); Place(props, "plant", 15, 22);
        Place(props, "sofa", 11, 16); Place(props, "wallScreen", 3, 23);
        Place(props, "locker", 22, 21); Place(props, "barrel", 33, 16); Place(props, "wallScreen", 24, 23);
        Place(props, "plant", 20, 16); Place(props, "server", 31, 21);
        Place(props, "bookshelf", 2, 4); Place(props, "bookshelf", 33, 4); Place(props, "wallScreen", 20, 8);
        Place(props, "barrel", 26, 2); Place(props, "barrel", 28, 2); Place(props, "crate", 30, 2);
        Place(props, "researchDesk", 24, 4); Place(props, "microscope", 26, 6); Place(props, "chair", 13, 3);
        Place(props, "chair", 6, 3); Place(props, "plant", 16, 2); Place(props, "terminal", 9, 7);
        Place(props, "barrel", 2, 11); Place(props, "crate", 33, 11); Place(props, "plant", 18, 11);
        Place(props, "plantFlower", 12, 16); Place(props, "plantFlower", 22, 16); Place(props, "plantFlower", 20, 2);
        Place(props, "plantFlower", 14, 2); Place(props, "plantFlower", 5, 14); Place(props, "plantFlower", 30, 14);
        // doors (frame + panel) at gaps
        Place(props, "doorFrame", 8, 15); Place(props, "doorPanel", 8, 15);
        Place(props, "doorFrame", 26, 15); Place(props, "doorPanel", 26, 15);
        Place(props, "doorFrame", 16, 10); Place(props, "doorPanel", 16, 10);

        PrefabUtility.SaveAsPrefabAsset(go, WingPrefab);
        UnityEngine.Object.DestroyImmediate(go);
    }

    static Tilemap NewLayer(GameObject parent, string name, string layer, int order)
    {
        var child = new GameObject(name);
        child.transform.SetParent(parent.transform, false);
        var tm = child.AddComponent<Tilemap>();
        var tr = child.AddComponent<TilemapRenderer>();
        tr.sortingLayerName = layer;
        tr.sortingOrder = order;
        return tm;
    }

    static void FillFloor(Tilemap tm, int[] r, string a, string b)
    {
        for (var x = r[0]; x <= r[2]; x++)
            for (var y = r[1]; y <= r[3]; y++)
                tm.SetTile(new Vector3Int(x, y, 0), ((x + y) % 7 == 0) ? GetTile(b) : GetTile(a));
    }

    static Dictionary<string, Tile> _tileCache;
    static Tile GetTile(string name)
    {
        if (_tileCache == null)
        {
            _tileCache = new Dictionary<string, Tile>();
            foreach (var t in AssetDatabase.LoadAllAssetsAtPath(TilesDir).OfType<Tile>()) _tileCache[t.name] = t;
            foreach (var path in AssetDatabase.FindAssets("t:Tile", new[] { TilesDir }))
            {
                var t = AssetDatabase.LoadAssetAtPath<Tile>(AssetDatabase.GUIDToAssetPath(path));
                if (t != null) _tileCache[t.name] = t;
            }
        }
        return _tileCache.TryGetValue(name, out var tile) ? tile : null;
    }

    static void SetWall(Tilemap tm, int x, int y, string tile) => tm.SetTile(new Vector3Int(x, y, 0), GetTile(tile));

    static void RoomWalls(Tilemap tm, int[] r, int[] doorGap)
    {
        for (var x = r[0] - 1; x <= r[2] + 1; x++)
        {
            SetWall(tm, x, r[3] + 1, "wall_face");           // north face
            bool gap = doorGap != null && x >= doorGap[0] && x <= doorGap[1];
            if (!gap) SetWall(tm, x, r[1] - 1, "wall_cap");  // south cap
        }
        for (var y = r[1]; y <= r[3]; y++)
        {
            SetWall(tm, r[0] - 1, y, "wall_cap");
            SetWall(tm, r[2] + 1, y, "wall_cap");
        }
        SetWall(tm, r[0] - 1, r[3] + 1, "wall_corner_tl");
        SetWall(tm, r[2] + 1, r[3] + 1, "wall_corner_tr");
    }

    static Transform _wingRoot;
    static void Place(Dictionary<string, GameObject> props, string name, int tx, int ty)
    {
        if (!props.TryGetValue(name, out var prefab)) return;
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        inst.name = name;
        inst.transform.SetParent(_wingRoot, false);
        inst.transform.localPosition = new Vector3(tx + .5f, ty, 0);
    }

    static void BuildSceneAndRender(List<string> errors)
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var wing = AssetDatabase.LoadAssetAtPath<GameObject>(WingPrefab);
        if (wing == null) { errors.Add("wing prefab missing"); return; }
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(wing);
        inst.transform.position = Vector3.zero;

        var camGo = new GameObject("PreviewCamera");
        var cam = camGo.AddComponent<Camera>();
        cam.orthographic = true;
        cam.orthographicSize = 14;
        camGo.transform.position = new Vector3(18, 13, -10);
        cam.backgroundColor = new Color(.07f, .08f, .11f);
        cam.clearFlags = CameraClearFlags.SolidColor;
        var camData = cam.GetUniversalAdditionalCameraData();
        camData.renderType = CameraRenderType.Base;

        var ambientGo = new GameObject("AmbientLight");
        var ambient = ambientGo.AddComponent<Light2D>();
        ambient.lightType = Light2D.LightType.Global;
        ambient.color = new Color(.85f, .83f, .8f);
        ambient.intensity = .7f;

        // render preview
        var rt = new RenderTexture(1024, 768, 24, RenderTextureFormat.ARGB32);
        cam.targetTexture = rt;
        cam.Render();
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(1024, 768, TextureFormat.RGBA32, false);
        tex.ReadPixels(new Rect(0, 0, 1024, 768), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;
        File.WriteAllBytes(PreviewPath, tex.EncodeToPNG());
        cam.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(rt);
        UnityEngine.Object.DestroyImmediate(tex);

        EditorSceneManager.SaveScene(scene, ScenePath);
    }
}
