using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Authoring pass for the Krot resident and the newProps1 bunker set:
// configures sprite import, builds animation clips and graphic prefabs.
public static class NewArtAuthoring
{
    const string Residents = "Assets/_Project/art/Sprites/BunkerResidents";
    const string PropsArt = "Assets/_Project/art/Sprites/Environment/newProps1";
    const string AnimRoot = "Assets/_Project/art/animations/Krot";
    const string PrefabRoot = "Assets/_Project/prefabs/Bunker";
    const string CharacterPrefab = "Assets/_Project/prefabs/Characters/p_Krot.prefab";

    static readonly string[] PropNames =
    {
        "MetalLocker1", "Workbench1", "Generator1", "FuelBarrel1", "CrateStack1", "VentFan1"
    };

    [MenuItem("Tools/Subject42/Dev/Authoring/Environment/Author new art (Krot + props)")]
    public static void Run()
    {
        AssetDatabase.Refresh();
        var errors = new List<string>();

        var idle = SetupSheet($"{Residents}/07_Krot_idle_48.png", 48, 4, errors);
        var walk = SetupSheet($"{Residents}/07_Krot_walk_48.png", 48, 8, errors);

        System.IO.Directory.CreateDirectory(AnimRoot);
        AssetDatabase.Refresh();

        var idleClip = MakeClip($"{AnimRoot}/KrotIdle.anim", idle, new[] { 0f, .22f, .44f, .56f }, errors);
        var walkClip = MakeClip($"{AnimRoot}/KrotWalk.anim", walk, Enumerable.Range(0, 8).Select(i => i * .1f).ToArray(), errors);
        var controller = MakeController($"{AnimRoot}/Krot.controller", idleClip, walkClip, errors);

        if (idle.Count > 0 && controller != null)
        {
            var go = new GameObject("p_Krot");
            var visual = new GameObject("Visual");
            visual.transform.SetParent(go.transform, false);
            var renderer = visual.AddComponent<SpriteRenderer>();
            renderer.sprite = idle[0];
            renderer.sortingLayerName = "Player";
            var animator = go.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            PrefabUtility.SaveAsPrefabAsset(go, CharacterPrefab);
            UnityEngine.Object.DestroyImmediate(go);
        }
        else
        {
            errors.Add("Krot prefab skipped: missing sprites or controller");
        }

        var material = AssetDatabase.LoadAssetAtPath<Material>(
            "Assets/_Project/art/Sprites/Environment/ColdAsh/ColdAshLit.mat");
        if (material == null)
            errors.Add("ColdAshLit.mat not found");

        foreach (var prop in PropNames)
        {
            var sprite = SetupSingle($"{PropsArt}/{prop}.png", errors);
            if (sprite == null || material == null)
                continue;
            var go = new GameObject("p_bunker" + prop);
            var visual = new GameObject("Visual");
            visual.transform.SetParent(go.transform, false);
            var renderer = visual.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.sharedMaterial = material;
            renderer.sortingLayerName = "Default";
            renderer.sortingOrder = 5;
            PrefabUtility.SaveAsPrefabAsset(go, $"{PrefabRoot}/p_bunker{prop}.prefab");
            UnityEngine.Object.DestroyImmediate(go);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        if (errors.Count > 0)
            throw new Exception("NewArtAuthoring failed:\n" + string.Join("\n", errors));
        Debug.Log($"NEW ART AUTHORING OK: Krot prefab + {PropNames.Length} prop prefabs, clips and controller at {AnimRoot}");
    }

    static List<Sprite> SetupSheet(string path, int cell, int frames, List<string> errors)
    {
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null)
        {
            errors.Add("missing texture " + path);
            return new List<Sprite>();
        }
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Multiple;
        importer.spritePixelsPerUnit = 32;
        importer.filterMode = FilterMode.Point;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        var sheet = new SpriteMetaData[frames];
        for (var i = 0; i < frames; i++)
        {
            sheet[i].name = System.IO.Path.GetFileNameWithoutExtension(path) + "_" + i;
            sheet[i].rect = new Rect(i * cell, 0, cell, cell);
            sheet[i].alignment = (int)SpriteAlignment.Center;
            sheet[i].pivot = new Vector2(.5f, .5f);
        }
        importer.spritesheet = sheet;
        importer.SaveAndReimport();
        var sprites = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>()
            .OrderBy(s => s.name, StringComparer.Ordinal).ToList();
        if (sprites.Count != frames)
            errors.Add($"{path}: expected {frames} sprites, got {sprites.Count}");
        return sprites;
    }

    static Sprite SetupSingle(string path, List<string> errors)
    {
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null)
        {
            errors.Add("missing texture " + path);
            return null;
        }
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = 32;
        importer.filterMode = FilterMode.Point;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        importer.SaveAndReimport();
        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        if (sprite == null)
            errors.Add("sprite not loaded " + path);
        return sprite;
    }

    static AnimationClip MakeClip(string path, List<Sprite> sprites, float[] times, List<string> errors)
    {
        if (sprites.Count == 0 || sprites.Count != times.Length)
        {
            errors.Add($"clip {path}: sprite/time count mismatch");
            return null;
        }
        if (AssetDatabase.LoadAssetAtPath<AnimationClip>(path) != null)
            AssetDatabase.DeleteAsset(path);
        var clip = new AnimationClip { frameRate = 60, name = System.IO.Path.GetFileNameWithoutExtension(path) };
        var keys = new ObjectReferenceKeyframe[sprites.Count];
        for (var i = 0; i < sprites.Count; i++)
        {
            keys[i].time = times[i];
            keys[i].value = sprites[i];
        }
        AnimationUtility.SetObjectReferenceCurve(clip,
            EditorCurveBinding.PPtrCurve("Visual", typeof(SpriteRenderer), "m_Sprite"), keys);
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        AssetDatabase.CreateAsset(clip, path);
        return clip;
    }

    static AnimatorController MakeController(string path, AnimationClip idle, AnimationClip walk, List<string> errors)
    {
        if (idle == null || walk == null)
        {
            errors.Add("controller skipped: missing clips");
            return null;
        }
        if (AssetDatabase.LoadAssetAtPath<AnimatorController>(path) != null)
            AssetDatabase.DeleteAsset(path);
        var controller = AnimatorController.CreateAnimatorControllerAtPath(path);
        controller.AddParameter("Walking", AnimatorControllerParameterType.Bool);
        var root = controller.layers[0].stateMachine;
        var idleState = root.AddState("Idle");
        idleState.motion = idle;
        var walkState = root.AddState("Walk");
        walkState.motion = walk;
        root.defaultState = idleState;
        var toWalk = idleState.AddTransition(walkState);
        toWalk.AddCondition(AnimatorConditionMode.If, 0, "Walking");
        toWalk.hasExitTime = false;
        toWalk.duration = 0;
        var toIdle = walkState.AddTransition(idleState);
        toIdle.AddCondition(AnimatorConditionMode.IfNot, 0, "Walking");
        toIdle.hasExitTime = false;
        toIdle.duration = 0;
        return controller;
    }
}
