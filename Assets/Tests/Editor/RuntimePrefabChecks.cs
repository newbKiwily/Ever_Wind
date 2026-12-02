#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using EverWind.Gameplay;

public static class RuntimePrefabChecks
{
    const string Folder = "Assets/Scripts/GamePlayEdit/RuntimePrefabs/";
    static readonly string[] Names = { "LocalPlayer", "OtherPlayer", "Monster", "Resource", "Wall", "Zone", "Placement", "Boundary" };
    static void Check(bool condition, string name, ref int checks) { if (!condition) throw new Exception(name); ++checks; }
    public static string RunEdit()
    {
        int checks = 0;
        var prefabs = Names.Select(n => AssetDatabase.LoadAssetAtPath<GameObject>(Folder + n + ".prefab")).ToArray();
        Check(prefabs.All(p => p != null && !p.activeSelf), "all root assets exist and defer activation until binding", ref checks);
        Check(prefabs.All(p => p.GetComponent<ServerTransmitter>() == null), "transmitters remain runtime-only", ref checks);
        Check(prefabs.All(p => p.GetComponentsInChildren<Transform>(true).All(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) == 0)), "no missing scripts", ref checks);
        var local = prefabs[0]; var remote = prefabs[1];
        Check(local.GetComponent<PlayerActionController>().Motor == local.GetComponent<MovementMotor>(), "local motor/controller reference serialized", ref checks);
        Check(remote.GetComponent<PlayerActionController>() == null && remote.GetComponent<MovementMotor>() == null, "remote prefab has no local input/motor", ref checks);
        Check(prefabs.Take(3).All(p => p.GetComponent<CapsuleCollider>().isTrigger), "actor interaction colliders preconfigured", ref checks);
        Check(prefabs[3].GetComponent<BoxCollider>() != null && prefabs[4].GetComponent<BoxCollider>() != null, "resource and wall boxes preconfigured", ref checks);
        Check(prefabs[5].GetComponent<SphereCollider>().isTrigger, "zone trigger preconfigured", ref checks);
        Check(new[] { prefabs[5], prefabs[7] }.All(p => p.GetComponent<LineRenderer>() != null && p.GetComponent<LineRenderer>().sharedMaterial != null), "debug rings and materials preconfigured", ref checks);
        var localBody = local.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == "unitychan_body");
        var otherBody = remote.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == "unitychan_body");
        Check(localBody.sharedMaterial != otherBody.sharedMaterial, "remote clothes have a separate saved material", ref checks);
        Check(otherBody.sharedMaterials.Length == 2 && otherBody.sharedMaterials[1] == localBody.sharedMaterial, "hands retain original skin material", ref checks);
        Check(otherBody.sharedMesh.vertexCount == localBody.sharedMesh.vertexCount && otherBody.sharedMesh.subMeshCount == 2 && otherBody.sharedMesh.triangles.Length == localBody.sharedMesh.triangles.Length, "clothes/skin split preserves geometry", ref checks);
        var original = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Scripts/GamePlayEdit/Characters/Player/PlayerVisual.prefab");
        Check(PrefabUtility.GetCorrespondingObjectFromSource(local.transform.Find("Visual").gameObject) == original && PrefabUtility.GetCorrespondingObjectFromSource(remote.transform.Find("Visual").gameObject) == original, "both roles retain linked original visual", ref checks);
        return "PASS: " + checks + " prefab composition, nested visual, materials and collider checks";
    }
    public static async Task<string> RunPlay()
    {
        if (!Application.isPlaying || ContainerInMap.Current != null || NetworkClient.Current != null) throw new Exception("Use an isolated Play Mode scene");
        int checks = 0;
        GameObject session = new GameObject("Runtime Prefab Checks"); session.SetActive(false);
        var network = session.AddComponent<NetworkClient>();
        var container = session.AddComponent<ContainerInMap>();
        var loader = session.AddComponent<WorldLoader>();
        var registry = session.AddComponent<ServerTransmitterManager>();
        registry.Transport = network; registry.DebugGeometry = true;
        loader.Container = container; loader.Registry = registry; container.Loader = loader;
        var world = new GameObject("Test World"); world.transform.SetParent(session.transform, false);
        typeof(WorldLoader).GetField("worldRoot", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(loader, world);
        var input = InputManager.Current; bool locked = input.IsLocked(); input.LockMoveAndAttack();
        try
        {
            session.SetActive(true);
            typeof(NetworkClient).GetProperty("LocalEntityId").SetValue(network, 9);
            typeof(NetworkClient).GetProperty("Ready").SetValue(network, true);
            typeof(ContainerInMap).GetProperty("Catalog").SetValue(container, AssetDatabase.LoadAssetAtPath<GameplayCatalog>("Assets/Scripts/GamePlayEdit/Common/Catalog.asset"));
            var assets = (Dictionary<string, AsyncOperationHandle>)typeof(ContainerInMap).GetField("commonAssets", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(container);
            async Task<AssetReferenceGameObject> Root(string name)
            {
                string guid = AssetDatabase.AssetPathToGUID(Folder + name + ".prefab");
                var handle = Addressables.LoadAssetAsync<UnityEngine.Object>(guid); assets.Add(guid, handle); await handle.Task;
                if (handle.Status != AsyncOperationStatus.Succeeded || !string.IsNullOrEmpty(AssetDatabase.GetAssetPath(handle.Result))) throw new Exception("Expected a built root prefab bundle: " + name);
                return new AssetReferenceGameObject(guid);
            }
            foreach (string name in Names) typeof(ContainerInMap).GetField(name + "Root").SetValue(container, await Root(name));
            void Supply(string path)
            {
                string guid = AssetDatabase.AssetPathToGUID(path);
                assets.Add(guid, Addressables.ResourceManager.CreateCompletedOperation<UnityEngine.Object>(AssetDatabase.LoadMainAssetAtPath(path), null));
            }
            string profilePath = "Assets/Scripts/GamePlayEdit/Characters/Player/PlayerProfile.asset";
            container.PlayerProfile = new AssetReferenceT<ActionVisualProfile>(AssetDatabase.AssetPathToGUID(profilePath)); Supply(profilePath);
            string indicatorPath = "Assets/Scripts/GamePlayEdit/UI/World/TargetIndicatorVisual.prefab";
            container.TargetIndicatorVisual = new AssetReferenceGameObject(AssetDatabase.AssetPathToGUID(indicatorPath)); Supply(indicatorPath);
            string monsterPath = "Assets/Scripts/GamePlayEdit/Characters/Monsters/Skeleton/SkeletonVisual.prefab";
            string monsterProfilePath = "Assets/Scripts/GamePlayEdit/Characters/Monsters/Skeleton/SkeletonProfile.asset";
            container.MonsterVisuals = new[] { new AssetReferenceGameObject(AssetDatabase.AssetPathToGUID(monsterPath)) }; Supply(monsterPath);
            container.MonsterProfiles = new[] { new AssetReferenceT<ActionVisualProfile>(AssetDatabase.AssetPathToGUID(monsterProfilePath)) }; Supply(monsterProfilePath);
            var resource = container.Catalog.Visuals.First(v => v.ResourceReference != null && v.ResourceReference.RuntimeKeyIsValid());
            Supply(AssetDatabase.GUIDToAssetPath(resource.ResourceReference.AssetGUID));
            var spawnMethod = typeof(WorldLoader).GetMethod("Spawn", BindingFlags.Instance | BindingFlags.NonPublic);
            ServerTransmitter Spawn(int id, EntityKind kind, Vector3 at, int definition = 0)
            {
                spawnMethod.Invoke(loader, new object[] { new ServerMessage { Kind = EventKind.Spawn, Entity = id, Code = (ushort)kind, Position = at, Definition = definition, Hp = 100, MaxHp = 100, Radius = .7f, Duration = 6, Value = 5, Velocity = new Vector3(2, 3, 4) } });
                registry.TryGet(id, out var actor); return actor;
            }
            var local = (PlayerServerTransmitter)Spawn(9, EntityKind.Player, Vector3.zero);
            var remote = Spawn(10, EntityKind.Player, new Vector3(3, 0, 0));
            foreach (var player in new[] { local, remote })
            {
                var weapons = player.GetComponentsInChildren<WeaponLocate>(true);
                Check(weapons.Length == 1 && weapons[0].Back != null && weapons[0].Hand != null,
                    "packed player contains one configured weapon", ref checks);
                var weapon = weapons[0];
                weapon.Apply(true, true);
                Check(Quaternion.Angle(weapon.transform.localRotation,
                    Quaternion.Euler(weapon.HandEuler) * Quaternion.Euler(weapon.CombatRunEuler)) < .01f &&
                    Quaternion.Angle(Quaternion.identity, Quaternion.Euler(weapon.CombatRunEuler)) > 89.9f,
                    "combat run applies additional weapon rotation", ref checks);
                weapon.Apply(true);
                Check(Quaternion.Angle(weapon.transform.localRotation, Quaternion.Euler(weapon.HandEuler)) < .01f,
                    "stopping restores hand rotation without reparenting", ref checks);
                player.Receive(new ServerMessage { Kind = EventKind.State, Hp = 100, MaxHp = 100, Position = player.transform.position, Mode = PlayerMode.Combat });
            }
            await Task.Delay(200);
            foreach (var player in new[] { local, remote })
            {
                var weapon = player.GetComponentInChildren<WeaponLocate>(true);
                Check(weapon.transform.parent == weapon.Hand, "combat equips packed weapon in hand", ref checks);
                player.Receive(new ServerMessage { Kind = EventKind.State, Hp = 100, MaxHp = 100, Position = player.transform.position, Mode = PlayerMode.NonCombat });
            }
            await Task.Delay(200);
            foreach (var player in new[] { local, remote })
            {
                var weapon = player.GetComponentInChildren<WeaponLocate>(true);
                Check(weapon.transform.parent == weapon.Back, "noncombat returns packed weapon to back", ref checks);
                Check(Vector3.Distance(weapon.transform.localPosition, weapon.BackPosition) < .0001f &&
                    Quaternion.Angle(weapon.transform.localRotation, Quaternion.Euler(weapon.BackEuler)) < .01f,
                    "returning to back restores configured position and rotation", ref checks);
            }
            Check(local.gameObject.activeSelf && local.Controller != null && local.Controller.Actor == local && local.Controller.Motor.Actor == local, "local actor bound before activation", ref checks);
            Check(remote is OtherPlayerServerTransmitter && remote.GetComponent<PlayerActionController>() == null && remote.GetComponent<MovementMotor>() == null, "remote role cannot process local input", ref checks);
            Check(local.GetComponents<Collider>().Length == 1 && remote.GetComponents<Collider>().Length == 1, "no duplicate player colliders", ref checks);
            Check(Mathf.Approximately(local.GetComponent<CapsuleCollider>().radius, .7f) && Mathf.Approximately(local.GetComponent<MovementMotor>().MoveSpeed, 6), "server radius and speed overwrite prefab defaults", ref checks);
            var localRenderer = local.GetComponentsInChildren<Renderer>().First(r => r.name == "unitychan_body");
            var remoteRenderer = remote.GetComponentsInChildren<Renderer>().First(r => r.name == "unitychan_body");
            Check(localRenderer.sharedMaterial != remoteRenderer.sharedMaterial && remoteRenderer.sharedMaterials.Length == 2, "packed remote appearance and skin materials retained", ref checks);
            Check(local.GetComponentsInChildren<Animator>().Length == 1 && remote.GetComponentsInChildren<Animator>().Length == 1, "exactly one visual per role", ref checks);
            var monster = Spawn(11, EntityKind.Monster, new Vector3(5, 0, 0));
            Check(monster is MonsterServerTransmitter && monster.GetComponents<CapsuleCollider>().Length == 1, "monster uses configured root", ref checks);
            loader.Despawn(11);
            Check(!monster.gameObject.activeSelf && !registry.TryGet(11, out _), "monster despawn returns inactive actor", ref checks);
            var reused = Spawn(11, EntityKind.Monster, new Vector3(6, 0, 0));
            Check(reused == monster && reused.gameObject.activeSelf && reused.HpValue() == 100, "monster reuses configured components and resets state", ref checks);
            var node = Spawn(12, EntityKind.Resource, new Vector3(8, 0, 0), resource.Item);
            Check(node is ResourceServerTransmitter && node.GetComponents<BoxCollider>().Length == 1, "resource box preconfigured", ref checks);
            var wall = Spawn(13, EntityKind.Wall, new Vector3(12, 0, 0));
            Check(wall.GetComponent<BoxCollider>().size == new Vector3(4, 6, 8), "wall dimensions remain server-driven", ref checks);
            var zone = Spawn(14, EntityKind.Zone, new Vector3(15, 0, 0));
            Check(zone.GetComponent<SphereCollider>().isTrigger && Mathf.Approximately(zone.GetComponent<SphereCollider>().radius, .7f) && zone.GetComponents<LineRenderer>().Length == 1, "zone radius and debug ring configured", ref checks);
            var boundary = Spawn(15, EntityKind.Boundary, Vector3.zero);
            Check(boundary != null && boundary.GetComponents<LineRenderer>().Length == 1, "boundary uses existing line renderer", ref checks);
            var placement = Spawn(16, EntityKind.Placement, new Vector3(18, 0, 0));
            Check(placement != null && placement.GetComponents<Collider>().Length == 0, "placement root has no artificial collision shape", ref checks);
            local.Receive(new ServerMessage { Kind = EventKind.Stats, Hp = 100, MaxHp = 100, Value = 8 });
            Check(Mathf.Approximately(local.GetComponent<MovementMotor>().MoveSpeed, 8), "local movement still accepts server stat updates", ref checks);
            remote.Receive(new ServerMessage { Kind = EventKind.State, Hp = 100, MaxHp = 100, Position = new Vector3(4, 0, 0), Mode = PlayerMode.NonCombat });
            await Task.Delay(200);
            Check(remote.transform.position.x > 3.1f && remote.transform.position.x <= 4.01f, "remote interpolation works without a local motor", ref checks);
            Check(local.GetComponentInChildren<Animator>().isInitialized && Mathf.Approximately(local.GetComponentInChildren<Animator>().GetFloat("ActionSpeed"), 1), "Animator initializes parameters on the first active frames", ref checks);
            Check(local.gameObject.activeInHierarchy && remote.gameObject.activeInHierarchy, "roles survive normal player-loop frames", ref checks);
            return "PASS: " + checks + " real-bundle and WorldLoader spawn, binding, role, appearance, collider and reuse checks";
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(session);
            if (!locked) input.UnlockMoveAndAttack();
        }
    }
    static float HpValue(this ServerTransmitter actor) => ((AliveServerTransmitter)actor).Hp;
}
#endif
