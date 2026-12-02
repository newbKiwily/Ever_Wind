#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using EverWind.Gameplay;

public static class UIManagementChecks
{
    public static string Run()
    {
        if (Application.isPlaying) throw new InvalidOperationException("Edit Mode only");
        int checks = 0, scans = 0;
        void Check(bool condition, string name) { if (!condition) throw new Exception(name); ++checks; }
        void Call(object target, string method) => target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, null);
        var scene = EditorSceneManager.NewPreviewScene();
        GameObject Make(string name) { var go = new GameObject(name); SceneManager.MoveGameObjectToScene(go, scene); return go; }
        PlayerActionController control = null;
        GameplayIntegration game = null;
        var previousContainer = ContainerInMap.Current;
        GameplayCatalog catalog = null;
        SingleTargetSkill skill = null;
        UIEnemyData[] received = Array.Empty<UIEnemyData>();
        var positions = new List<UIEnemyPosition>();
        Action<UIEnemyData[]> targets = value => { received = value; ++scans; };
        Action<UIEnemyPosition> position = value => positions.Add(value);
        PlayEvents.UIEnemyTargetsChanged += targets;
        PlayEvents.UIEnemyPositionChanged += position;
        try
        {
            var network = Make("Transport").AddComponent<NetworkClient>();
            typeof(NetworkClient).GetProperty("LocalEntityId").SetValue(network, 9);
            typeof(NetworkClient).GetProperty("Ready").SetValue(network, true);
            var registry = Make("Registry").AddComponent<ServerTransmitterManager>();
            registry.Transport = network;
            var player = Make("Player").AddComponent<PlayerServerTransmitter>();
            player.Bind(registry, new ServerMessage { Kind = EventKind.Spawn, Entity = 9, Code = (ushort)EntityKind.Player, Hp = 100, MaxHp = 100 });
            control = player.gameObject.AddComponent<PlayerActionController>();
            control.Actor = player;
            control.Motor = player.gameObject.AddComponent<MovementMotor>();
            player.Controller = control;
            control.Motor.Actor = player; Call(control, "Awake"); Call(control, "OnEnable");
            MonsterServerTransmitter Monster(int id, Vector3 at, float hp = 100)
            {
                var monster = Make("Monster " + id).AddComponent<MonsterServerTransmitter>();
                monster.Bind(registry, new ServerMessage { Kind = EventKind.Spawn, Entity = id, Code = (ushort)EntityKind.Monster, Hp = hp, MaxHp = 100, Position = at });
                return monster;
            }
            var monsters = new List<MonsterServerTransmitter>();
            for (int i = 0; i < 12; ++i) monsters.Add(Monster(200 + i, new Vector3(12 - i, 0, 0)));
            Monster(700, Vector3.right);
            Monster(500, Vector3.zero, 0);
            Monster(501, new Vector3(51, 0, 0));
            Monster(502, new Vector3(0, 51, 0));
            Monster(504, Vector3.zero).gameObject.SetActive(false);
            var resource = Make("Resource").AddComponent<ResourceServerTransmitter>();
            resource.Bind(registry, new ServerMessage { Kind = EventKind.Spawn, Entity = 503, Code = (ushort)EntityKind.Resource, Hp = 100, MaxHp = 100 });
            control.SelectTarget(monsters[5]);
            var all = control.RefreshTargets();
            Check(all.Count == 13, "scan excludes dead, inactive, distant, vertically distant and non-monster entities");
            Check(received.Select(x => x.Id).SequenceEqual(new[] { 211, 700, 210, 209, 208, 207, 206, 205, 204, 203 }), "HP targets are the nearest ten, with ID tie-break");
            Check(control.SelectedTarget == monsters[5], "HP refresh preserves selected lock-on");
            Call(control, "Update"); Call(control, "Update");
            Check(scans == 1, "periodic UI publication never scans nearby monsters");
            PlayEvents.EvUINearbyEnemiesRequested();
            Check(scans == 2, "skill input event invokes the same controller scan");
            Call(control, "PublishEnemyPositions");
            Check(positions.Count == 10 && positions.All(x => !x.Removed), "render publishes positions only for ten assigned targets");
            positions.Clear();
            monsters[11].Receive(new ServerMessage { Kind = EventKind.State, Hp = 0, MaxHp = 100, Mode = PlayerMode.Dead });
            Call(control, "PublishEnemyPositions");
            Check(positions.Any(x => x.Id == 211 && x.Removed), "death is reported at render time without another scan");
            positions.Clear(); Call(control, "PublishEnemyPositions");
            Check(positions.Count == 9, "vacant slot waits for the next input scan");
            PlayEvents.EvUINearbyEnemiesRequested();
            Check(received.Length == 10 && received.All(x => x.Id != 211) && received.Last().Id == 202, "next scan refills from sorted living candidates");
            int beforeCombat = scans;
            control.Motor.Actor = player;
            Call(control, "Awake");
            player.Receive(new ServerMessage { Kind = EventKind.State, Hp = 100, MaxHp = 100, Mode = PlayerMode.Combat });
            Call(control, "Update");
            Check(scans == beforeCombat + 1 && received.Length == 10, "confirmed combat entry scans once");
            Call(control, "Update");
            Check(scans == beforeCombat + 1, "remaining in combat does not scan each frame");
            player.Receive(new ServerMessage { Kind = EventKind.State, Hp = 100, MaxHp = 100, Mode = PlayerMode.NonCombat });
            Call(control, "Update");
            Check(received.Length == 0, "combat exit returns all assignments");
            PlayEvents.EvUINearbyEnemiesRequested();
            var container = Make("Content").AddComponent<ContainerInMap>();
            typeof(ContainerInMap).GetProperty("Current").SetValue(null, container);
            catalog = ScriptableObject.CreateInstance<GameplayCatalog>();
            skill = ScriptableObject.CreateInstance<SingleTargetSkill>(); skill.Id = 1; skill.Reach = 1;
            catalog.Skills = new[] { new GameplayCatalog.SkillEntry { Id = 1, Definition = skill, Reach = 1 } };
            typeof(ContainerInMap).GetProperty("Catalog").SetValue(container, catalog);
            game = registry.gameObject.AddComponent<GameplayIntegration>(); game.Registry = registry;
            Call(game, "OnEnable");
            InGameUIState state = null;
            Action<InGameUIState> capture = value => state = value;
            PlayEvents.UIStateChanged += capture;
            try
            {
                PlayEvents.EvUIStateRequested();
                Check(state != null && state.Ready && state.Hp == 100 && state.Skills.Length == 1, "gameplay publishes current UI state directly");
                registry.Receive(new ServerMessage { Kind = EventKind.Growth, Entity = 9, Code = 1 });
                registry.Receive(new ServerMessage { Kind = EventKind.SkillRank, Entity = 9, Definition = 1, Code = 1 });
                player.Receive(new ServerMessage { Kind = EventKind.State, Hp = 100, MaxHp = 100, Mode = PlayerMode.Combat });
                control.AutoApproach = false;
                PlayEvents.EvUICommand(UICommandKind.Skill, 1);
                Check(control.LastResult == "OutOfRange", "UI skill command directly reaches gameplay attack validation");
                Call(game, "OnDisable");
                Check(state != null && !state.Ready, "gameplay disable clears UI state directly");
            }
            finally { PlayEvents.UIStateChanged -= capture; }
            typeof(NetworkClient).GetProperty("Ready").SetValue(network, false);
            Call(control, "PublishEnemyPositions");
            Check(received.Length == 0, "disconnect clears tracked targets");
            return "PASS: " + checks + " controller scan, ordering, capacity, input, render, death and disconnect checks";
        }
        finally
        {
            if (control != null) Call(control, "OnDisable");
            if (game != null) Call(game, "OnDisable");
            typeof(ContainerInMap).GetProperty("Current").SetValue(null, previousContainer);
            PlayEvents.UIEnemyTargetsChanged -= targets;
            PlayEvents.UIEnemyPositionChanged -= position;
            EditorSceneManager.ClosePreviewScene(scene);
            if (catalog != null) UnityEngine.Object.DestroyImmediate(catalog);
            if (skill != null) UnityEngine.Object.DestroyImmediate(skill);
        }
    }
}
#endif
