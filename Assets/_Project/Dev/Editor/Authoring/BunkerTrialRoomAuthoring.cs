#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering.Universal;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

// Makes an inactive scene-local composition of existing nested production prefabs.
// Only the scene bindings and room geometry differ from the actual MVP composition.
public static class BunkerTrialRoomAuthoring
{
    private const string Bunker = "Assets/_Project/Scenes/MainBuild/MainMenu.unity";
    private const string Mvp = "Assets/_Project/Scenes/MainBuild/MVP.unity";
    private const string Prefabs = "Assets/_Project/prefabs/";
    [MenuItem("Tools/Subject42/Author seamless trial room")]
    public static void Author()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || Enumerable.Range(0, SceneManager.sceneCount).Any(i => SceneManager.GetSceneAt(i).isDirty))
            throw new InvalidOperationException("Finish play and save authored scene edits first.");
        var setup = EditorSceneManager.GetSceneManagerSetup();
        try
        {
            var bunker = EditorSceneManager.OpenScene(Bunker, OpenSceneMode.Single);
            var mvp = EditorSceneManager.OpenScene(Mvp, OpenSceneMode.Additive);
            SceneManager.SetActiveScene(bunker);
            var football = bunker.GetRootGameObjects().Single(root => root.name == "FOOTBALL").transform;
            if (football.Find("TrialRoom") != null) throw new InvalidOperationException("Trial room is already authored; edit the existing scene composition.");
            var oldBarrier = All<Transform>(bunker).Single(t => t.name == "FootballMaintenanceBarrier");
            var entrance = football.Find("TrialEntrance");
            entrance.GetComponent<BunkerTrialStation>().enabled = false;
            var sign = entrance.GetComponentInChildren<TMP_Text>(true);
            var left = oldBarrier.gameObject;
            var right = Object.Instantiate(left, oldBarrier.parent);
            var gate = Object.Instantiate(left, oldBarrier.parent);
            Resize(left, "TrialWallWest", -44f, 12f);
            Resize(right, "TrialWallEast", -26f, 12f);
            Resize(gate, "TrialGate", -35f, 6f);
            gate.SetActive(false);
            // Keep the entire southern corridor and mark a deliberate interior threshold.
            var room = new GameObject("TrialRoom"); room.transform.SetParent(football, false);
            var trigger = Box(room.transform, "TrialEntryArea", new Vector2(-35, 18), new Vector2(26, 28));
            var template = new GameObject("TrialCombatTemplate"); template.transform.SetParent(room.transform, false); template.SetActive(false);
            var roomArea = new GameObject("TrialGameplayArea"); roomArea.transform.SetParent(template.transform, false);
            var area = roomArea.AddComponent<GameplayAreaService>();
            var playable = Box(roomArea.transform, "Playable", new Vector2(-35, 19), new Vector2(26, 30));
            var spawn = Box(roomArea.transform, "Spawn", new Vector2(-35, 19), new Vector2(24, 28));
            Set(area, "playableArea", playable); Set(area, "spawnArea", spawn);

            var map = new Dictionary<Object, Object>();
            var sourceArea = All<GameplayAreaService>(mvp).Single();
            map[sourceArea] = area; map[sourceArea.PlayableArea] = playable; map[sourceArea.SpawnArea] = spawn;
            var cameraFollow = All<CameraFollow>(bunker).Single();
            var combatCamera = All<Camera>(mvp).First(c => c.CompareTag("MainCamera"));
            var bunkerCamera = cameraFollow.ControlledCamera;
            if (bunkerCamera == null) bunkerCamera = All<Camera>(bunker).First(c => c.CompareTag("MainCamera"));
            map[combatCamera] = bunkerCamera; map[combatCamera.transform] = bunkerCamera.transform;
            var mapLight = All<Light2D>(mvp).FirstOrDefault(l => l.lightType == Light2D.LightType.Global);
            var bunkerLight = All<Light2D>(bunker).FirstOrDefault(l => l.lightType == Light2D.LightType.Global);
            if (mapLight != null && bunkerLight != null) map[mapLight] = bunkerLight;
            var shake = combatCamera.GetComponent<CameraShake>();
            var bunkerShake = bunkerCamera.GetComponent<CameraShake>();
            if(shake != null && bunkerShake != null) map[shake] = bunkerShake;

            var paths = new[] { "Bootstrap/GameplayRun.prefab", "Bootstrap/GameplayPlayer.prefab", "Bootstrap/GameplayWorld.prefab", "Bootstrap/GameplayEnemies.prefab", "Bootstrap/GameplayRewards.prefab", "UI/HUD/PF_CombatHUD.prefab", "UI/Rewards/PF_RewardChoices.prefab", "UI/Rewards/PF_LootReel.prefab" };
            foreach (var path in paths)
            {
                var sources = All<Transform>(mvp).Where(t => PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject) && PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject) == Prefabs + path).ToArray();
                if (sources.Length != 1) throw new InvalidOperationException(path + " expected one authored MVP instance, found " + sources.Length);
                var source = sources[0];
                var parent = source.parent != null && map.TryGetValue(source.parent, out var mappedParent) ? (Transform)mappedParent : template.transform;
                var target = ((GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs + path), parent)).transform;
                target.name = source.name;
                target.localPosition = source.localPosition;
                target.localRotation = source.localRotation;
                target.localScale = source.localScale;
                // Preserve actual canvas anchors of the production instance.
                if (source is RectTransform srcRect && target is RectTransform dstRect)
                {
                    dstRect.anchorMin = srcRect.anchorMin; dstRect.anchorMax = srcRect.anchorMax; dstRect.pivot = srcRect.pivot;
                    dstRect.sizeDelta = srcRect.sizeDelta; dstRect.anchoredPosition3D = srcRect.anchoredPosition3D;
                }
                target.gameObject.SetActive(source.gameObject.activeSelf);
                Pair(source, target, map);
            }
            // Cross-prefab links must point at this composition. Intra-prefab links remain authored.
            var missing = new List<string>();
            foreach (var pair in map.ToArray())
            {
                if (pair.Key is not MonoBehaviour from || pair.Value is not MonoBehaviour to || !to.transform.IsChildOf(template.transform)) continue;
                var src = new SerializedObject(from); var dst = new SerializedObject(to);
                var reader = src.GetIterator();
                bool modified = false;
                while (reader.NextVisible(true))
                {
                    if (reader.propertyType != SerializedPropertyType.ObjectReference || reader.name == "m_GameObject") continue;
                    var original = reader.objectReferenceValue;
                    if (original == null || EditorUtility.IsPersistent(original)) continue;
                    var targetProp = dst.FindProperty(reader.propertyPath);
                    if (targetProp == null) continue;
                    if (map.TryGetValue(original, out var mapped)) { targetProp.objectReferenceValue = mapped; modified = true; }
                    else if (targetProp.objectReferenceValue == null) missing.Add(from.GetType().Name + "." + reader.propertyPath + " -> " + original.name);
                }
                if (modified) { dst.ApplyModifiedPropertiesWithoutUndo(); PrefabUtility.RecordPrefabInstancePropertyModifications(to); }
            }
            Debug.Log("[Trial authoring] Unmapped optional MVP bindings: " + string.Join("; ", missing.Distinct()));
            var controller = room.AddComponent<BunkerTrialRoom>();
            Set(controller, "entryZone", trigger); Set(controller,"gate",gate); Set(controller,"combatTemplate",template);
            Set(controller,"cameraFollow",cameraFollow); Set(controller,"bunkerCursor",All<BunkerCursorInteractor>(bunker).Single());
            var bunkerHud = All<Transform>(bunker).FirstOrDefault(t => PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject) && PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject) == Prefabs + "UI/Bunker/BunkerHUD.prefab");
            Set(controller,"bunkerHud",bunkerHud != null ? bunkerHud.gameObject : null); Set(controller,"roomLabel",sign);
            Set(controller,"stage",AssetDatabase.LoadAssetAtPath<StageProfileData>("Assets/_Project/Data/Stages/StageProfiles/StageProfile_01.asset"));
            Set(controller,"worldRule",AssetDatabase.LoadAssetAtPath<WorldRuleData>("Assets/_Project/Data/World/Rules/WorldRule_None.asset"));
            Set(controller,"anomaly",AssetDatabase.LoadAssetAtPath<LocalAnomalyData>("Assets/_Project/Data/Anomalies/LocalAnomaly_Stasis.asset"));
            BindMine(controller);
            PolishRoom(bunker, controller);
            EditorSceneManager.MarkSceneDirty(bunker);
            EditorSceneManager.SaveScene(bunker);
        }
        finally { EditorSceneManager.RestoreSceneManagerSetup(setup); }
    }

    [MenuItem("Tools/Subject42/Bind trial mine prefab")]
    public static void BindMineInExistingRoom()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || Enumerable.Range(0, SceneManager.sceneCount).Any(i => SceneManager.GetSceneAt(i).isDirty))
            throw new InvalidOperationException("Finish play and save authored scene edits first.");
        var setup = EditorSceneManager.GetSceneManagerSetup();
        try
        {
            var bunker = EditorSceneManager.OpenScene(Bunker, OpenSceneMode.Single);
            BindMine(All<BunkerTrialRoom>(bunker).Single());
            EditorSceneManager.MarkSceneDirty(bunker);
            EditorSceneManager.SaveScene(bunker);
        }
        finally { EditorSceneManager.RestoreSceneManagerSetup(setup); }
    }
    private static void BindMine(BunkerTrialRoom room)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs + "Enemies/p_Enemy_LandMine1.prefab");
        var mine = prefab != null ? prefab.GetComponent<EnemyBomberMovement>() : null;
        if (mine == null) throw new InvalidOperationException("Existing LandMine game prefab missing its bomber component.");
        Set(room, "minePrefab", mine);
    }

    [MenuItem("Tools/Subject42/Polish trial room with bunker art")]
    public static void PolishExistingRoom()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || Enumerable.Range(0, SceneManager.sceneCount).Any(i => SceneManager.GetSceneAt(i).isDirty))
            throw new InvalidOperationException("Finish play and save authored scene edits first.");
        var setup = EditorSceneManager.GetSceneManagerSetup();
        try
        {
            var bunker = EditorSceneManager.OpenScene(Bunker, OpenSceneMode.Single);
            PolishRoom(bunker, All<BunkerTrialRoom>(bunker).Single());
            EditorSceneManager.MarkSceneDirty(bunker); EditorSceneManager.SaveScene(bunker);
        }
        finally { EditorSceneManager.RestoreSceneManagerSetup(setup); }
    }

    private static void PolishRoom(Scene scene, BunkerTrialRoom room)
    {
        var walls = All<Tilemap>(scene).Single(t => t.name == "FOOTBALL - Walls");
        var referenceFloor = All<Tilemap>(scene).Single(t => t.name == "TilemapFloor1");
        var referenceRenderer = referenceFloor.GetComponent<TilemapRenderer>();
        var old = All<SpriteRenderer>(scene).Single(r => r.name == "FOOTBALL - Floor");
        var floor = All<Tilemap>(scene).SingleOrDefault(t => t.name == "Trial - Floor");
        if (floor == null)
        {
            var go = new GameObject("Trial - Floor", typeof(Tilemap), typeof(TilemapRenderer));
            go.transform.SetParent(walls.transform.parent, false);
            go.transform.localPosition = walls.transform.localPosition;
            go.transform.localRotation = walls.transform.localRotation;
            go.transform.localScale = walls.transform.localScale;
            floor = go.GetComponent<Tilemap>();
        }
        floor.ClearAllTiles(); floor.color = Color.white;
        floor.tileAnchor = referenceFloor.tileAnchor;
        var renderer = floor.GetComponent<TilemapRenderer>();
        renderer.sharedMaterial = referenceRenderer.sharedMaterial;
        renderer.sortingLayerID = referenceRenderer.sortingLayerID;
        renderer.sortingOrder = referenceRenderer.sortingOrder;
        const string tileRoot = "Assets/_Project/art/Sprites/newLowBunker/BunkerLowTilemap/floor/newLowBunker1_";
        int[] paletteIds = { 54,55,56,37,38,39,18,19,20 };
        var palette = paletteIds.Select(id => AssetDatabase.LoadAssetAtPath<TileBase>(tileRoot+id+".asset")).ToArray();
        if (palette.Any(tile => tile == null)) throw new InvalidOperationException("Authored hub floor palette missing.");
        // The actual authored wall rows are y=2..4 and y=25..27. The old black sprite overran the northern wall.
        // Clear only the six-cell entrance from the southern transit strip; the existing side/top walls remain intact.
        for (int y=2;y<=4;y++) for (int x=-38;x<=-33;x++) walls.SetTile(walls.WorldToCell(new Vector3(x+.5f,y+.5f,0)), null);
        var minimum = floor.WorldToCell(new Vector3(-50.5f,5.5f,0));
        var maximum = floor.WorldToCell(new Vector3(-20.5f,24.5f,0));
        minimum.z = maximum.z = 0;
        var fill = new BoundsInt(minimum, new Vector3Int(maximum.x-minimum.x+1,maximum.y-minimum.y+1,1));
        var tiles = new TileBase[fill.size.x*fill.size.y];
        for (int y=0;y<fill.size.y;y++) for (int x=0;x<fill.size.x;x++) tiles[y*fill.size.x+x] = palette[(y%3)*3+x%3];
        floor.SetTilesBlock(fill,tiles);
        for (int y=2;y<=4;y++) for (int x=-38;x<=-33;x++)
            floor.SetTile(floor.WorldToCell(new Vector3(x+.5f,y+.5f,0)),palette[((y-2)%3)*3+((x+38)%3)]);
        // Existing southern vestibule and both doorway links had only black placeholder art.
        for (int y=-10;y<=1;y++) for (int x=-50;x<=-21;x++)
            floor.SetTile(floor.WorldToCell(new Vector3(x+.5f,y+.5f,0)),palette[((y+10)%3)*3+((x+50)%3)]);
        for (int y=-13;y<=-11;y++) for (int x=-34;x<=-31;x++)
            floor.SetTile(floor.WorldToCell(new Vector3(x+.5f,y+.5f,0)),palette[((y+13)%3)*3+((x+34)%3)]);
        for (int y=-2;y<=1;y++) for (int x=-20;x<=-19;x++)
            floor.SetTile(floor.WorldToCell(new Vector3(x+.5f,y+.5f,0)),palette[((y+2)%3)*3+((x+20)%3)]);
        floor.CompressBounds();
        // Actual room geometry, not the oversized football sprite, owns spawn and anomaly bounds.
        var entryArea=room.GetComponentsInChildren<BoxCollider2D>(true).Single(box=>box.name=="TrialEntryArea");
        entryArea.transform.position=new Vector2(-35,14.65f); entryArea.size=new Vector2(26,18.7f);
        var playable=room.GetComponentsInChildren<BoxCollider2D>(true).Single(box=>box.name=="Playable");
        playable.transform.position=new Vector2(-35,14.75f); playable.size=new Vector2(26,18.5f);
        var spawns=room.GetComponentsInChildren<BoxCollider2D>(true).Single(box=>box.name=="Spawn");
        spawns.transform.position=new Vector2(-35,14.75f); spawns.size=new Vector2(24,16.5f);
        old.enabled = false; // archive the old black panel, do not delete the authored source.
        var legacy = All<FootballMinigame>(scene).Single().transform.parent;
        foreach (Transform child in legacy) if (child.name is "Pixel Field" or "Field Markings") child.gameObject.SetActive(false);
        var entryStrip = room.transform.Find("Trial entry line");
        if (entryStrip == null) { entryStrip = new GameObject("Trial entry line").transform; entryStrip.SetParent(room.transform,false); }
        entryStrip.position = new Vector3(-35,5.3f,0f);
        var strip = entryStrip.GetComponent<SpriteRenderer>();
        if (strip == null) strip = entryStrip.gameObject.AddComponent<SpriteRenderer>();
        var wallArt = All<SpriteRenderer>(scene).Single(x=>x.name=="TrialWallWest");
        strip.sprite = wallArt.sprite; strip.sharedMaterial = wallArt.sharedMaterial; strip.drawMode = SpriteDrawMode.Tiled;
        strip.size = new Vector2(6f,.12f); strip.color = new Color(.25f,.9f,.95f,1f);
        strip.sortingLayerID = renderer.sortingLayerID; strip.sortingOrder = renderer.sortingOrder+2;
        Set(room,"summaryPresenter",All<BunkerRunSummaryPresenter>(scene).Single());
    }

    [MenuItem("Tools/Subject42/Restore shared framed reward choices")]
    public static void RestoreRewardFrames()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Finish play first.");
        string path = Prefabs + "UI/Rewards/PF_RewardChoices.prefab";
        var contents = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var panel = contents.GetComponent<UpgradePanelView>();
            var oldCards = panel.CardViews.ToArray();
            if (oldCards.All(card => card.GetComponent<RewardCardButton>() != null))
            {
                foreach (var card in oldCards) EnableAuthoredFrame(card);
                PrefabUtility.SaveAsPrefabAsset(contents,path);
                return;
            }
            var template = AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs + "UI/_UpdateUI/PF_UpgradeCard.prefab");
            var row = (RectTransform)oldCards[0].transform.parent;
            var content = (RectTransform)row.parent;
            var cards = new UpgradeCardView[oldCards.Length];
            for (int i=0;i<oldCards.Length;i++)
            {
                var oldCard = oldCards[i].gameObject;
                var replacement = (GameObject)PrefabUtility.InstantiatePrefab(template,row);
                replacement.name = template.name + " " + (i+1);
                replacement.transform.SetSiblingIndex(oldCard.transform.GetSiblingIndex());
                replacement.transform.localScale = Vector3.one;
                cards[i] = replacement.GetComponent<UpgradeCardView>();
                EnableAuthoredFrame(cards[i]);
                Object.DestroyImmediate(oldCard);
            }
            var so = new SerializedObject(panel); var list = so.FindProperty("cardViews"); list.arraySize = cards.Length;
            for (int i=0;i<cards.Length;i++) list.GetArrayElementAtIndex(i).objectReferenceValue = cards[i];
            so.ApplyModifiedPropertiesWithoutUndo();
            // Preserve the original 300x500 framed cards and make room for their full height.
            row.sizeDelta = new Vector2(row.sizeDelta.x,500f); content.sizeDelta = new Vector2(content.sizeDelta.x,636f);
            foreach (Transform child in content)
                if (child.name is "Title" or "Choice" && child is RectTransform rect) rect.anchoredPosition += Vector2.up*52f;
            PrefabUtility.SaveAsPrefabAsset(contents,path);
        }
        finally { PrefabUtility.UnloadPrefabContents(contents); }
    }

    private static void EnableAuthoredFrame(UpgradeCardView card)
    {
        var frameRoot = card.GetComponentsInChildren<Transform>(true).Single(t=>t.name=="OutlineMask");
        frameRoot.gameObject.SetActive(true);
        PrefabUtility.RecordPrefabInstancePropertyModifications(frameRoot.gameObject);
    }

    private static void Resize(GameObject wall, string name, float x, float width)
    {
        wall.name = name; var pos = wall.transform.position; pos.x = x; wall.transform.position = pos;
        wall.GetComponent<BoxCollider2D>().size = new Vector2(width, 1);
        wall.GetComponent<SpriteRenderer>().size = new Vector2(width, 1);
    }
    private static BoxCollider2D Box(Transform parent, string name, Vector2 center, Vector2 size)
    {
        var o = new GameObject(name); o.transform.SetParent(parent, false); o.transform.position = center;
        var box = o.AddComponent<BoxCollider2D>(); box.isTrigger = true; box.size = size; return box;
    }
    private static IEnumerable<T> All<T>(Scene scene) where T : Component => scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true));
    private static void Set(Component owner, string name, Object value)
    {
        var so = new SerializedObject(owner); var property = so.FindProperty(name);
        if (property == null) throw new InvalidOperationException(owner.GetType().Name + "." + name);
        property.objectReferenceValue = value; so.ApplyModifiedPropertiesWithoutUndo(); PrefabUtility.RecordPrefabInstancePropertyModifications(owner);
    }
    private static void Pair(Transform source, Transform target, Dictionary<Object, Object> map)
    {
        map[source] = target; map[source.gameObject] = target.gameObject;
        var sourceComponents = source.GetComponents<Component>().Where(c => c != null).GroupBy(c => c.GetType());
        foreach (var group in sourceComponents)
        {
            var a = group.ToArray(); var b = target.GetComponents(group.Key);
            for(int i=0;i<Math.Min(a.Length,b.Length);i++) map[a[i]]=b[i];
        }
        var used = new HashSet<Transform>();
        foreach (Transform child in source)
        {
            var match = target.Cast<Transform>().FirstOrDefault(t => t.name == child.name && !used.Contains(t));
            if (match == null) continue;
            used.Add(match); Pair(child, match, map);
        }
    }
}
#endif
