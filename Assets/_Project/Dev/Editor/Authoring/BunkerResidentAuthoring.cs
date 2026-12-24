#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Bring two of the already prepared 50px character art candidates into the playable hub.
public static class BunkerResidentAuthoring
{
    private const string ScenePath = "Assets/_Project/Scenes/MainBuild/MainMenu.unity";
    private const string Source = "Artifacts/Subject42Character/BunkerResidents_20261031/sprites/";
    private const string Destination = "Assets/_Project/art/Sprites/BunkerResidents/";
    [MenuItem("Tools/Subject42/Author bunker residents")]
    public static void Author()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || Enumerable.Range(0,SceneManager.sceneCount).Any(i=>SceneManager.GetSceneAt(i).isDirty))
            throw new InvalidOperationException("Finish play and save authored scene edits first.");
        var setup = EditorSceneManager.GetSceneManagerSetup();
        try
        {
            var scene = EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
            var all = scene.GetRootGameObjects().SelectMany(root=>root.GetComponentsInChildren<Transform>(true)).ToArray();
            var drunk = all.Single(t=>t.name=="Drunkard1" && PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject));
            var appearance = drunk.GetComponentsInChildren<SpriteRenderer>(true).First(r=>r.sprite != null && r.sprite.name.StartsWith("Drunkard"));
            Configure(drunk.gameObject,"drunkard",BunkerResidentMilestone.SurfaceCompletion,null);
            var hub = scene.GetRootGameObjects().Single(root=>root.name=="HUB").transform;
            var container = hub.Find("Residents");
            if(container == null) { container = new GameObject("Residents").transform; container.SetParent(hub,false); }
            Resident(container, "Iskra", "iskra", "02_Iskra_idle_50.png", new Vector2(-38.9f,.2f), BunkerResidentMilestone.TrialRecord, appearance);
            Resident(container, "Klyuch", "klyuch", "06_Klyuch_idle_50.png", new Vector2(3.1f,-10.3f), BunkerResidentMilestone.SurfaceCompletion, appearance);
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
        }
        finally { EditorSceneManager.RestoreSceneManagerSetup(setup); }
    }
    private static void Resident(Transform parent,string name,string id,string asset,Vector2 position,BunkerResidentMilestone milestone,SpriteRenderer template)
    {
        Directory.CreateDirectory(Destination);
        string path=Destination+asset;
        if(!File.Exists(path)) File.Copy(Source+asset,path,false);
        AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
        var importer=(TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType=TextureImporterType.Sprite;
        importer.spriteImportMode=SpriteImportMode.Single;
        importer.spritePixelsPerUnit=32;
        importer.filterMode=FilterMode.Point;
        importer.mipmapEnabled=false;
        importer.textureCompression=TextureImporterCompression.Uncompressed;
        importer.alphaIsTransparency=true;
        var settings=new TextureImporterSettings(); importer.ReadTextureSettings(settings);
        settings.spriteAlignment=(int)SpriteAlignment.BottomCenter; settings.spritePivot=new Vector2(.5f,0f);
        importer.SetTextureSettings(settings); importer.SaveAndReimport();
        var existing=parent.Find(name);
        var actor=existing!=null ? existing.gameObject : null;
        if(actor==null) { actor=new GameObject(name); actor.transform.SetParent(parent,false); }
        actor.transform.position=position; actor.transform.localScale=Vector3.one*2f;
        var renderer=actor.GetComponent<SpriteRenderer>(); if(renderer==null) renderer=actor.AddComponent<SpriteRenderer>();
        renderer.sprite=AssetDatabase.LoadAssetAtPath<Sprite>(path);
        renderer.sharedMaterial=template.sharedMaterial;
        renderer.sortingLayerID=template.sortingLayerID; renderer.sortingOrder=template.sortingOrder;
        Configure(actor,id,milestone,renderer);
    }
    private static void Configure(GameObject actor,string id,BunkerResidentMilestone milestone,SpriteRenderer facing)
    {
        var npc=actor.GetComponent<BunkerNpcResident>(); if(npc==null) npc=actor.AddComponent<BunkerNpcResident>();
        var so=new SerializedObject(npc);
        so.FindProperty("residentId").stringValue=id;
        so.FindProperty("milestone").enumValueIndex=(int)milestone;
        so.FindProperty("facingGraphic").objectReferenceValue=facing;
        if(id=="iskra") so.FindProperty("radius").floatValue=4f;
        so.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(npc);
    }
}
#endif
