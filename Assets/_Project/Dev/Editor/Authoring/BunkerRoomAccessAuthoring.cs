#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class BunkerRoomAccessAuthoring
{
    const string ScenePath = "Assets/_Project/Scenes/MainBuild/MainMenu.unity";
    const string Prefabs = "Assets/_Project/prefabs/Bunker/";
    [MenuItem("Tools/Subject42/Author optional bunker rooms")]
    public static void Author()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || Enumerable.Range(0, SceneManager.sceneCount).Any(i => SceneManager.GetSceneAt(i).isDirty))
            throw new InvalidOperationException("Finish play and save authored scene edits first.");
        var setup = EditorSceneManager.GetSceneManagerSetup();
        try
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var all = All<Transform>(scene);
            var doors = all.Single(x => x.name == "RoomDoors");
            if (doors.Find("Optional room access") != null) throw new InvalidOperationException("Rooms already authored.");
            var panels = All<BunkerPanelManager>(scene).Single();
            var indicators = All<BunkerInteractionIndicators>(scene).Single();
            RestoreTable(scene, panels, indicators, BunkerStationType.Upgrade, "_newItems/p_bunkerUpgrade1.prefab", "CHILL_ROOM", new Vector2(5,-20));
            RestoreTable(scene, panels, indicators, BunkerStationType.AnomalyStabilizer, "p_AnomalyTable1.prefab", "TROPHIES", new Vector2(25.5f,-25.5f));
            var pixel = AssetDatabase.LoadAllAssetsAtPath("Assets/_Project/art/Orbital/Pixel.png").OfType<Sprite>().Single();
            var host = new GameObject("Optional room access").transform;
            host.SetParent(doors,false);
            // The public deployment path, mission operator and armory remain accessible.
            Room(scene,host,pixel,"Door_Character",BunkerRoomId.CharacterSelection,new Rect(-16,5,12,13),fogArea:new Rect(-17,4,13,16));
            Room(scene,host,pixel,"Door_Chill_Locked",BunkerRoomId.UpgradeStation,new Rect(-16,-33,31,16),fogArea:new Rect(-17,-34,34,21));
            Room(scene,host,pixel,"Door_Trophies_Locked",BunkerRoomId.AnomalyStation,new Rect(22,-31,23,16),fogArea:new Rect(21,-31,26,18));
            Room(scene,host,pixel,"Door_Gallery",BunkerRoomId.Gallery,new Rect(20,-14,27,34),fogArea:new Rect(19,-13,29,35));
            Room(scene,host,pixel,"Door_Arcade_Locked",BunkerRoomId.Arcade,new Rect(-44,-31,23,16),fogArea:new Rect(-45,-31,26,18));
            Room(scene,host,pixel,"Door_Football",BunkerRoomId.Trial,new Rect(-51,4,32,28),new Rect(-46,-12,27,16),new Rect(-51,5,33,23),new Rect(-51,-13,33,18));
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
        finally { EditorSceneManager.RestoreSceneManagerSetup(setup); }
    }
    static T[] All<T>(Scene scene) where T : Component => scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();
    static BunkerStationType Kind(BunkerStation station) => (BunkerStationType)new SerializedObject(station).FindProperty("stationType").intValue;
    static void RestoreTable(Scene scene, BunkerPanelManager panels, BunkerInteractionIndicators indicators, BunkerStationType kind, string path, string room, Vector2 position)
    {
        var wrong = All<BunkerStation>(scene).Single(s => Kind(s) == kind);
        var instance = PrefabUtility.GetNearestPrefabInstanceRoot(wrong.gameObject);
        if (instance == null || !PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(instance).EndsWith("/PF_StationInteraction.prefab", StringComparison.Ordinal))
            throw new InvalidOperationException("Unexpected source for relocated station: " + wrong.name);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs + path);
        if (prefab == null || prefab.GetComponent<BunkerStation>() == null) throw new InvalidOperationException(path);
        var parent = scene.GetRootGameObjects().Single(r => r.name == room).transform;
        Object.DestroyImmediate(instance);
        var table = (GameObject)PrefabUtility.InstantiatePrefab(prefab,parent);
        table.transform.position = position;
        var station = table.GetComponent<BunkerStation>();
        var data = new SerializedObject(station);
        data.FindProperty("panelManager").objectReferenceValue = panels;
        data.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(station);
        indicators.Register(station);
    }
    static void Room(Scene scene, Transform host, Sprite pixel, string doorName, BunkerRoomId id, Rect area, Rect? vestibule = null, Rect? fogArea = null, Rect? fogVestibule = null)
    {
        var gateRoot = All<Transform>(scene).Single(t => t.name == doorName);
        var gate = gateRoot.GetComponentInChildren<BunkerGateVisual>(true);
        if (gate == null) throw new InvalidOperationException(doorName);
        var room = new GameObject(id.ToString()).transform;
        room.SetParent(host,false);
        var fog = new GameObject("Closed room fog"); fog.transform.SetParent(room,false);
        Shade(fog.transform,pixel,fogArea ?? area);
        if (vestibule.HasValue) Shade(fog.transform,pixel,fogVestibule ?? vestibule.Value);
        CutOutGateRecess(fog.transform, gateRoot.GetComponentsInChildren<SpriteRenderer>(true).Single(r => r.name == "Recess"));
        bool InRoom(Component candidate) => area.Contains(candidate.transform.position) || vestibule.HasValue && vestibule.Value.Contains(candidate.transform.position);
        var stations = All<BunkerStation>(scene).Where(s => s.gameObject.activeInHierarchy && InRoom(s)).ToArray();
        var other = All<MonoBehaviour>(scene).Where(b => b != null && b.isActiveAndEnabled &&
            (InRoom(b) && b is IBunkerInteractable && b is not BunkerStation || id == BunkerRoomId.Trial && b is BunkerTrialRoom)).ToArray();
        var access = room.gameObject.AddComponent<BunkerRoomAccess>();
        var so = new SerializedObject(access);
        so.FindProperty("roomId").enumValueIndex = (int)id;
        so.FindProperty("gate").objectReferenceValue = gate;
        so.FindProperty("closedFog").objectReferenceValue = fog;
        so.FindProperty("unlockAfterSurfaceAttempt").boolValue = true;
        var stationList = so.FindProperty("stations"); stationList.arraySize = stations.Length;
        for (int i=0;i<stations.Length;i++) stationList.GetArrayElementAtIndex(i).objectReferenceValue = stations[i];
        var otherList = so.FindProperty("optionalInteractions"); otherList.arraySize = other.Length;
        for (int i=0;i<other.Length;i++) otherList.GetArrayElementAtIndex(i).objectReferenceValue = other[i];
        so.ApplyModifiedPropertiesWithoutUndo();
    }
    // The full opaque recess stays visible and the player retains normal sorting.
    // Only the authored Foreground fog participates in this mask, including adjacent rooms.
    static void CutOutGateRecess(Transform parent, SpriteRenderer recess)
    {
        var cutout = new GameObject("Gate recess cutout");
        cutout.transform.SetParent(parent,false);
        cutout.transform.SetPositionAndRotation(recess.transform.position,recess.transform.rotation);
        cutout.transform.localScale = recess.transform.lossyScale;
        var mask = cutout.AddComponent<SpriteMask>();
        mask.maskSource = SpriteMask.MaskSource.Sprite;
        mask.sprite = recess.sprite;
        mask.alphaCutoff = .5f;
        mask.isCustomRangeActive = true;
        mask.frontSortingLayerID = mask.backSortingLayerID = SortingLayer.NameToID("Foreground");
        mask.backSortingOrder = 499;
        mask.frontSortingOrder = 501;
    }
    static void Shade(Transform parent,Sprite pixel,Rect area)
    {
        var shade = new GameObject("Fog silhouette"); shade.transform.SetParent(parent,false);
        shade.transform.position = area.center;
        shade.transform.localScale = new Vector3(area.width/pixel.bounds.size.x,area.height/pixel.bounds.size.y,1f);
        var sprite = shade.AddComponent<SpriteRenderer>(); sprite.sprite = pixel;
        sprite.color = new Color(0,0,0,.92f); sprite.sortingLayerName = "Foreground"; sprite.sortingOrder = 500;
        sprite.maskInteraction = SpriteMaskInteraction.VisibleOutsideMask;
    }
}
#endif
