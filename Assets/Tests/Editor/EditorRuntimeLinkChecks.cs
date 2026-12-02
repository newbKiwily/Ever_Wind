#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EverWind.EntityEditing;
using EverWind.Gameplay;
using EverWind.ItemEditing;
using EverWind.MapEditing;
using EverWind.SkillEditing;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class EditorRuntimeLinkChecks
{
    const string Roots = "Assets/Scripts/GamePlayEdit/RuntimePrefabs/";
    static readonly string[] RootNames = { "LocalPlayer", "OtherPlayer", "Monster", "Resource", "Wall", "Zone", "Placement", "Boundary" };
    static void Check(bool ok, string name, ref int count) { if (!ok) throw new Exception(name); ++count; }
    static ContainerInMap Container(Scene scene) => scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<ContainerInMap>(true)).Single();
    static void Registration(string path, Action<ContainerInMap> action, bool save = false)
    {
        var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
        try
        {
            action(Container(scene));
            if (save) { EditorSceneManager.MarkSceneDirty(scene); if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Test scene save failed"); }
        }
        finally { EditorSceneManager.CloseScene(scene, true); }
    }
    static SkinnedMeshRenderer Body(GameObject prefab) => prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(r => r.name == "unitychan_body");
    static EntityEditorData NewPlayer(string name, SceneAsset registration, GameObject model, ActionVisualProfile profile)
    {
        var row = EntityContentFile.Read().Row("player", 0);
        var data = new EntityEditorData { Kind = EntityEditorKind.Player, Name = name, RegistrationScene = registration, Model = model,
            Avatar = model.GetComponentInChildren<Animator>(true).avatar, Attack = int.Parse(row[1]), Defence = int.Parse(row[2]) };
        EntityEditorGenerate.CopyProfile(data, profile);
        data.Skills[0] = data.Run;
        if (data.Weapons.Count > 0) data.Weapons[0].Skills[0] = data.Run;
        return data;
    }

    public static string Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Run in Edit Mode");
        int checks = 0;
        var registration = AssetDatabase.LoadAssetAtPath<SceneAsset>(EntityEditorGenerate.DefaultScenePath);
        foreach (var kind in new[] { EntityEditorKind.Player, EntityEditorKind.Monster, EntityEditorKind.Resource })
        {
            var entity = EntityEditorGenerate.Load(kind, kind == EntityEditorKind.Player ? 0 : 1, registration);
            EntityEditorGenerate.Validate(entity);
            Check(entity.Model != null && entity.SourceAssetHashes.Length >= (kind == EntityEditorKind.Player ? 5 : 1), kind + " editor loads and validates current registration", ref checks);
        }
        var catalog = AssetDatabase.LoadAssetAtPath<GameplayCatalog>(SkillEditorGenerate.CatalogPath);
        foreach (var entry in catalog.Skills)
        {
            var skill = SkillEditorGenerate.Load(catalog, entry.Definition);
            try { SkillEditorGenerate.Validate(skill); }
            finally { Object.DestroyImmediate(skill.Draft); }
        }
        Check(catalog.Skills.Length > 0, "registered skills load and validate", ref checks);
        var content = EntityContentFile.Read();
        Check(catalog.Items.All(e => ItemRecipeEditorGenerate.ItemId(catalog, content, e.Definition) == e.Id), "item editor IDs still resolve through catalog", ref checks);
        Check(MapEditorExport.Definitions(MapEditorExport.ContentPath, MapPlacementKind.Monster).Contains(1) && MapEditorExport.Definitions(MapEditorExport.ContentPath, MapPlacementKind.Resource).Contains(1), "map editor retains monster/resource definition links", ref checks);

        var settings = AddressableAssetSettingsDefaultObject.Settings;
        string settingsPath = AssetDatabase.GetAssetPath(settings), groupPath = AssetDatabase.GetAssetPath(settings.DefaultGroup);
        var protectedPaths = RootNames.Select(n => Roots + n + ".prefab").Concat(new[] { EntityEditorGenerate.DefaultScenePath,
            "Assets/Scripts/GamePlayEdit/Characters/Player/PlayerVisual.prefab", "Assets/Scripts/GamePlayEdit/Characters/Player/PlayerProfile.asset",
            "Assets/Scripts/GamePlayEdit/Characters/Player/SwordWeaponAnimation.asset",
            "Assets/Scripts/GamePlayEdit/Animation/Player/PlayerProfile.overrideController", AssetDatabase.GetAssetPath(catalog), MapEditorExport.ContentPath,
            settingsPath, groupPath }).Where(File.Exists).Distinct().ToDictionary(p => p, File.ReadAllBytes);
        var originalEntries = settings.groups.Where(g => g != null).SelectMany(g => g.entries).Select(e => e.guid).ToHashSet();
        string token = Guid.NewGuid().ToString("N");
        string folder = "Assets/Tests/RuntimeLinks_" + token;
        string scenePath = folder + "/Registration.unity", localPath = folder + "/Local.prefab", remotePath = folder + "/Remote.prefab";
        var generatedFolders = new List<string>();
        Scene active = SceneManager.GetActiveScene();
        GameplayCatalog legacyCatalog = null;
        try
        {
            AssetDatabase.CreateFolder("Assets/Tests", "RuntimeLinks_" + token);
            if (!AssetDatabase.CopyAsset(EntityEditorGenerate.DefaultScenePath, scenePath) || !AssetDatabase.CopyAsset(Roots + "LocalPlayer.prefab", localPath) || !AssetDatabase.CopyAsset(Roots + "OtherPlayer.prefab", remotePath)) throw new IOException("Could not isolate test assets");
            Registration(scenePath, c =>
            {
                c.LocalPlayerRoot = new AssetReferenceGameObject(AssetDatabase.AssetPathToGUID(localPath));
                c.OtherPlayerRoot = new AssetReferenceGameObject(AssetDatabase.AssetPathToGUID(remotePath));
            }, true);
            var testScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath);
            var originalModel = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Scripts/GamePlayEdit/Characters/Player/PlayerVisual.prefab");
            var originalProfile = EntityEditorGenerate.LoadPlayerProfile();
            var originalRemoteBody = Body(AssetDatabase.LoadAssetAtPath<GameObject>(remotePath));
            var remoteMesh = originalRemoteBody.sharedMesh;
            var remoteMaterials = originalRemoteBody.sharedMaterials;
            var indicator = AssetDatabase.LoadAssetAtPath<GameObject>(localPath).GetComponent<PlayerActionController>().TargetIndicatorPrefab;
            var data = NewPlayer("RuntimeLinks_" + token, testScene, originalModel, originalProfile);
            string alternatePath = folder + "/AlternateSword.prefab";
            if (!AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(data.Weapons[0].Model), alternatePath)) throw new IOException("Weapon copy failed");
            var alternate = EntityEditorData.WeaponData.Load(AssetDatabase.LoadAssetAtPath<GameObject>(alternatePath).GetComponent<WeaponLocate>(), null);
            alternate.CombatIdle = data.Idle; alternate.CombatRun = data.Run; alternate.Skills[0] = data.Idle;
            data.Weapons.Add(alternate);
            generatedFolders.Add(data.Folder);
            string visualPath = EntityEditorGenerate.Generate(data);
            var savedVisual = AssetDatabase.LoadAssetAtPath<GameObject>(visualPath);
            var local = AssetDatabase.LoadAssetAtPath<GameObject>(localPath);
            var remote = AssetDatabase.LoadAssetAtPath<GameObject>(remotePath);
            Check(savedVisual.GetComponentsInChildren<WeaponLocate>(true).Length == 2 &&
                savedVisual.GetComponentsInChildren<WeaponLocate>(true).Count(w => w.gameObject.activeSelf) == 1,
                "player Generate saves both weapon models and one default", ref checks);
            using (var simulation = new EntityPreview())
            {
                data.WeaponIndex = 1;
                simulation.Evaluate(data, 0, .1f);
                var fields = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                Check((AnimationClip)typeof(EntityPreview).GetField("clip", fields).GetValue(simulation) == data.Idle,
                    "entity simulation selects alternate weapon skill clip", ref checks);
                var shownWeapon = (WeaponLocate)typeof(EntityPreview).GetField("weapon", fields).GetValue(simulation);
                Check(shownWeapon.transform.parent == shownWeapon.Hand, "entity simulation equips selected weapon", ref checks);
                Check(shownWeapon.GetComponentsInChildren<ParticleSystem>(true).All(p => !p.isPlaying && !p.useAutoRandomSeed),
                    "weapon autoplay particles stop before deterministic preview setup", ref checks);
                simulation.Evaluate(data, 6, .1f);
                Check((AnimationClip)typeof(EntityPreview).GetField("clip", fields).GetValue(simulation) == data.Run,
                    "entity simulation selects alternate combat run", ref checks);
                data.WeaponIndex = 0;
            }
            Check(PrefabUtility.GetCorrespondingObjectFromSource(local.transform.Find("Visual").gameObject) == savedVisual && PrefabUtility.GetCorrespondingObjectFromSource(remote.transform.Find("Visual").gameObject) == savedVisual, "new player Generate reconnects both nested visuals", ref checks);
            Check(!local.activeSelf && !remote.activeSelf && local.GetComponent<PlayerActionController>().Motor == local.GetComponent<MovementMotor>() && remote.GetComponent<MovementMotor>() == null && remote.GetComponent<PlayerActionController>() == null, "role compositions remain intact after Generate", ref checks);
            Check(local.GetComponent<PlayerActionController>().TargetIndicatorPrefab == indicator && local.GetComponent<ServerTransmitter>() == null && remote.GetComponent<ServerTransmitter>() == null, "fixed references and runtime-only transmitters preserved", ref checks);
            Check(Body(remote).sharedMesh == remoteMesh && Body(remote).sharedMaterials.SequenceEqual(remoteMaterials), "compatible remote blue clothes and original skin survive new visual wrapper", ref checks);
            Check(settings.FindAssetEntry(AssetDatabase.AssetPathToGUID(localPath)) != null && settings.FindAssetEntry(AssetDatabase.AssetPathToGUID(remotePath)) != null, "both runtime roots are Addressable after Generate", ref checks);
            Registration(scenePath, c => Check(c.PlayerVisual.AssetGUID == AssetDatabase.AssetPathToGUID(visualPath) && c.PlayerProfile.AssetGUID == AssetDatabase.AssetPathToGUID(data.ProfilePath), "registration scene stores generated visual/profile", ref checks));

            var edit = EntityEditorGenerate.Load(EntityEditorKind.Player, 0, testScene);
            Check(edit.Weapons.Count == 2 && edit.Weapons[1].Skills[0] == data.Idle && edit.Weapons[1].Source != null,
                "existing player editor restores weapon list and clips", ref checks);
            string guid = AssetDatabase.AssetPathToGUID(visualPath);
            edit.VisualOffset = new Vector3(.12f, .2f, -.1f); edit.VisualScale = .8f;
            EntityEditorGenerate.Generate(edit);
            Check(AssetDatabase.AssetPathToGUID(visualPath) == guid && EntityEditorGenerate.LoadPlayerProfile(testScene).VisualOffset == edit.VisualOffset && Mathf.Approximately(EntityEditorGenerate.LoadPlayerProfile(testScene).VisualScale, .8f), "existing edit keeps GUID and updates registered profile", ref checks);
            Check(Body(AssetDatabase.LoadAssetAtPath<GameObject>(remotePath)).sharedMaterials.SequenceEqual(remoteMaterials), "remote appearance survives existing edit", ref checks);
            var removed = edit.Weapons[1];
            edit.Weapons.RemoveAt(1);
            EntityEditorGenerate.Generate(edit);
            Check(EntityEditorGenerate.Load(EntityEditorKind.Player, 0, testScene).Weapons.Count == 1,
                "existing player can remove a weapon without stale fingerprint rejection", ref checks);
            removed.Source = null;
            edit.Weapons.Add(removed);
            EntityEditorGenerate.Generate(edit);
            Check(EntityEditorGenerate.Load(EntityEditorKind.Player, 0, testScene).Weapons.Count == 2,
                "existing player can add a weapon and save again", ref checks);

            var source = catalog.Skills.First().Definition;
            var legacy = Object.Instantiate(source); legacy.AuthoredTiming = false; legacy.Animation = null; legacy.AnimationSlot = 1;
            AssetDatabase.CreateAsset(legacy, folder + "/LegacySkill.asset");
            legacyCatalog = Object.Instantiate(catalog);
            legacyCatalog.Skills = new[] { new GameplayCatalog.SkillEntry { Id = legacy.Id, Definition = legacy } };
            var loaded = SkillEditorGenerate.Load(legacyCatalog, legacy, testScene);
            try
            {
                Check(loaded.Draft.Animation == edit.Run && loaded.Draft.Animation != originalProfile.ResolveClip("Skill1"), "legacy skill reads registered player profile, not old fixed path", ref checks);
                using (var preview = new SkillPreview(testScene))
                {
                    preview.Evaluate(loaded.Draft, .2f);
                    var previewModel = (GameObject)typeof(SkillPreview).GetField("model", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(preview);
                    Check(previewModel.transform.localPosition == edit.VisualOffset && previewModel.transform.localScale == savedVisual.transform.localScale * edit.VisualScale, "skill preview applies current profile offset and scale", ref checks);
                    Check(previewModel.GetComponentsInChildren<Transform>(true).Length == savedVisual.GetComponentsInChildren<Transform>(true).Length &&
                        previewModel.GetComponentsInChildren<MonoBehaviour>(true).All(c => c is WeaponLocate),
                        "skill preview follows generated local visual with weapon presentation", ref checks);
                }
            }
            finally { Object.DestroyImmediate(loaded.Draft); }

            var stale = EntityEditorGenerate.Load(EntityEditorKind.Player, 0, testScene);
            var rootContents = PrefabUtility.LoadPrefabContents(localPath);
            try { rootContents.GetComponent<CapsuleCollider>().height = 3; PrefabUtility.SaveAsPrefabAsset(rootContents, localPath); }
            finally { PrefabUtility.UnloadPrefabContents(rootContents); }
            bool rejected = false;
            try { EntityEditorGenerate.Validate(stale); }
            catch (InvalidOperationException e) { rejected = e.Message.Contains("원본 에셋이 변경"); }
            Check(rejected, "stale editor cannot overwrite manually changed runtime prefab", ref checks);

            var fail = NewPlayer("RuntimeLinksFail_" + token, testScene, originalModel, originalProfile);
            generatedFolders.Add(fail.Folder);
            var beforeFailure = new[] { localPath, remotePath, scenePath, MapEditorExport.ContentPath }.ToDictionary(p => p, File.ReadAllBytes);
            bool failed = false;
            using (new FileStream(MapEditorExport.ContentPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try { EntityEditorGenerate.Generate(fail); }
                catch (IOException) { failed = true; }
                catch (UnauthorizedAccessException) { failed = true; }
            }
            Check(failed, "injected final content-write failure reached rollback", ref checks);
            Check(beforeFailure.All(p => File.ReadAllBytes(p.Key).SequenceEqual(p.Value)), "failed new Generate restores both roots, registration and content", ref checks);
            Check(!AssetDatabase.IsValidFolder(fail.Folder), "failed new Generate removes its new output assets", ref checks);
        }
        finally
        {
            if (legacyCatalog != null) Object.DestroyImmediate(legacyCatalog);
            var openTest = SceneManager.GetSceneByPath(scenePath);
            if (openTest.IsValid() && openTest.isLoaded) EditorSceneManager.CloseScene(openTest, true);
            foreach (var entry in settings.groups.Where(g => g != null).SelectMany(g => g.entries).Where(e => !originalEntries.Contains(e.guid)).ToArray()) settings.RemoveAssetEntry(entry.guid);
            AssetDatabase.SaveAssetIfDirty(settings.DefaultGroup);
            if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
            foreach (string path in generatedFolders) if (AssetDatabase.IsValidFolder(path)) AssetDatabase.DeleteAsset(path);
            foreach (string path in new[] { MapEditorExport.ContentPath, groupPath, settingsPath,
                "Assets/Scripts/GamePlayEdit/Characters/Player/SwordWeaponAnimation.asset" })
            {
                File.WriteAllBytes(path, protectedPaths[path]);
                if (path.StartsWith("Assets/", StringComparison.Ordinal)) AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }
            if (active.IsValid() && active.isLoaded) SceneManager.SetActiveScene(active);
        }
        Check(protectedPaths.All(p => File.ReadAllBytes(p.Key).SequenceEqual(p.Value)), "all production prefabs, scene, source visual/profile, catalog, content and Addressables settings unchanged", ref checks);
        return "PASS: " + checks + " editor registration, new/edit generation, role/appearance preservation, legacy skill profile and failure rollback checks";
    }
}
#endif
