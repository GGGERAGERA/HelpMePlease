using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;

// Authoring pass for Mila: imports the 8+8 frame sheet, builds Idle/Move clips,
// a Speed-driven controller and a graphic prefab matching the Vika composition.
public static class MilaAuthoring
{
    const string Sheet = "Assets/_Project/art/Sprites/Aseprite/newCharacter5/Mila1.png";
    const string AnimRoot = "Assets/_Project/art/animations/Player/Mila";
    const string PrefabPath = "Assets/_Project/prefabs/Characters/p_Mila.prefab";
    const int Cell = 64;
    const int Cols = 8;
    const int Rows = 2;
    const float VisualScale = 0.9375f;

    [MenuItem("Tools/Subject42/Dev/Authoring/Characters/Author Mila")]
    public static void Run()
    {
        AssetDatabase.Refresh();
        var errors = new List<string>();
        var sprites = SetupSheet(errors);

        System.IO.Directory.CreateDirectory(AnimRoot);
        AssetDatabase.Refresh();

        var idle = MakeClip($"{AnimRoot}/MilaIdle.anim", sprites.GetRange(0, 8), .15f, errors);
        var move = MakeClip($"{AnimRoot}/MilaMove.anim", sprites.GetRange(8, 8), .1f, errors);
        var controller = MakeController($"{AnimRoot}/Mila.controller", idle, move, errors);

        if (sprites.Count == 16 && controller != null)
        {
            var go = new GameObject("p_Mila");
            var graphic = new GameObject("Graphic");
            graphic.transform.SetParent(go.transform, false);
            var group = graphic.AddComponent<SortingGroup>();
            group.sortingLayerName = "Player";
            group.sortingOrder = 0;
            var animator = graphic.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            var visual = new GameObject("Visual");
            visual.transform.SetParent(graphic.transform, false);
            visual.transform.localScale = Vector3.one * VisualScale;
            var renderer = visual.AddComponent<SpriteRenderer>();
            renderer.sprite = sprites[0];
            renderer.sortingLayerName = "Default";
            renderer.sortingOrder = 0;
            PrefabUtility.SaveAsPrefabAsset(go, PrefabPath);
            UnityEngine.Object.DestroyImmediate(go);
        }
        else
        {
            errors.Add("Mila prefab skipped: missing sprites or controller");
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        if (errors.Count > 0)
            throw new Exception("MilaAuthoring failed:\n" + string.Join("\n", errors));
        Debug.Log("MILA AUTHORING OK: p_Mila prefab + Idle/Move clips + Speed controller at " + AnimRoot);
    }

    static List<Sprite> SetupSheet(List<string> errors)
    {
        var importer = AssetImporter.GetAtPath(Sheet) as TextureImporter;
        if (importer == null)
        {
            errors.Add("missing texture " + Sheet);
            return new List<Sprite>();
        }
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Multiple;
        importer.spritePixelsPerUnit = 32;
        importer.filterMode = FilterMode.Point;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        var sheet = new SpriteMetaData[Cols * Rows];
        for (var r = 0; r < Rows; r++)
        {
            for (var c = 0; c < Cols; c++)
            {
                var i = r * Cols + c;
                sheet[i].name = $"Mila1_{i:D2}";
                sheet[i].rect = new Rect(c * Cell, (Rows - 1 - r) * Cell, Cell, Cell);
                sheet[i].alignment = (int)SpriteAlignment.BottomCenter;
                sheet[i].pivot = new Vector2(.5f, 0f);
            }
        }
        importer.spritesheet = sheet;
        importer.SaveAndReimport();
        var sprites = AssetDatabase.LoadAllAssetsAtPath(Sheet).OfType<Sprite>()
            .OrderByDescending(s => s.rect.y).ThenBy(s => s.rect.x).ToList();
        if (sprites.Count != Cols * Rows)
            errors.Add($"{Sheet}: expected {Cols * Rows} sprites, got {sprites.Count}");
        return sprites;
    }

    static AnimationClip MakeClip(string path, List<Sprite> frames, float step, List<string> errors)
    {
        if (frames.Count != 8)
        {
            errors.Add($"clip {path}: expected 8 frames, got {frames.Count}");
            return null;
        }
        if (AssetDatabase.LoadAssetAtPath<AnimationClip>(path) != null)
            AssetDatabase.DeleteAsset(path);
        var clip = new AnimationClip { frameRate = 60, name = System.IO.Path.GetFileNameWithoutExtension(path) };
        var keys = new ObjectReferenceKeyframe[frames.Count + 1];
        for (var i = 0; i < frames.Count; i++)
        {
            keys[i].time = i * step;
            keys[i].value = frames[i];
        }
        keys[frames.Count].time = frames.Count * step;
        keys[frames.Count].value = frames[0];
        AnimationUtility.SetObjectReferenceCurve(clip,
            EditorCurveBinding.PPtrCurve("Visual", typeof(SpriteRenderer), "m_Sprite"), keys);
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        AssetDatabase.CreateAsset(clip, path);
        return clip;
    }

    static AnimatorController MakeController(string path, AnimationClip idle, AnimationClip move, List<string> errors)
    {
        if (idle == null || move == null)
        {
            errors.Add("controller skipped: missing clips");
            return null;
        }
        if (AssetDatabase.LoadAssetAtPath<AnimatorController>(path) != null)
            AssetDatabase.DeleteAsset(path);
        var controller = AnimatorController.CreateAnimatorControllerAtPath(path);
        controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
        var root = controller.layers[0].stateMachine;
        var idleState = root.AddState("Idle");
        idleState.motion = idle;
        var moveState = root.AddState("Move");
        moveState.motion = move;
        moveState.speed = 2;
        root.defaultState = idleState;
        var toMove = idleState.AddTransition(moveState);
        toMove.AddCondition(AnimatorConditionMode.Greater, .1f, "Speed");
        toMove.hasExitTime = false;
        toMove.duration = 0;
        var toIdle = moveState.AddTransition(idleState);
        toIdle.AddCondition(AnimatorConditionMode.Less, .1f, "Speed");
        toIdle.hasExitTime = false;
        toIdle.duration = 0;
        return controller;
    }
}
