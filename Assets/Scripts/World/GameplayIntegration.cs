using System;

using System.Collections;

using System.Collections.Generic;

using System.Linq;

using UnityEngine;

namespace EverWind.Gameplay
{
[DefaultExecutionOrder(-150)]
public sealed class GameplayIntegration : MonoBehaviour
{
    public static GameplayIntegration Active { get; private set; }
    public ServerTransmitterManager Registry;

    public InputManager Input;

    public QuestManager Quests;

    public Action<int, ushort> ApplyTutorialStep;



    public GameplayCatalog Catalog => Registry.Catalog;

    public PlayerServerTransmitter Player => Registry.LocalActor;

    public int TutorialPhase { get; private set; } = -1;
    public ushort TutorialEvidence { get; private set; }
    public bool CameraTutorialCompleted => cameraDone;

    public int EscapeConsumedFrame { get; private set; } = -1;

    public float ReviveRemaining { get; private set; }
    public string LastMessage { get; private set; } = "";

    public readonly Dictionary<int, int> Equipment = new Dictionary<int, int>();

    readonly Queue<ServerMessage> queued = new Queue<ServerMessage>();

    readonly HashSet<string> hits = new HashSet<string>();

    bool initialized;
    ActionKind profileAction;
    ulong profileActionId;

    float cameraTime;

    bool cameraDone;

    public SkillCooldownChanged GetSkillCooldown(int skill)
    {
        if (Registry.Progression.Skills.TryGetValue(skill, out PlayerProgression.SkillProgress progress))
        {
            return new SkillCooldownChanged { Skill = skill, EndsAt = progress.CooldownEndsAt, Duration = progress.Cooldown };
        }

        return new SkillCooldownChanged { Skill = skill, EndsAt = 0, Duration = Catalog != null ? Catalog.Cooldown(skill) : 0 };
    }

    void Awake()
    {
        Active = this;

        var session = ContainerInMap.Current;

        if (session == null)
        {
            UnityEngine.SceneManagement.SceneManager.LoadSceneAsync("LogIn");

            return;
        }

        Registry.Transport = session.Transport;

    }

    IEnumerator Start()
    {
        if (Registry.Transport == null)
        {
            yield break;
        }

        yield return null;

        Input.Init();
        Quests.Init();

        initialized = true;

        while (queued.Count > 0)
            Handle(queued.Dequeue());
    }

    public void Receive(ServerMessage m)
    {
        if (!initialized)
        {
            queued.Enqueue(m);

            return;
        }

        Handle(m);
    }

    void Handle(ServerMessage m)
    {
        bool own = m.Entity == Registry.Transport.LocalEntityId;
        if (own && m.Kind == EventKind.Hit) PlayEvents.EvUIProfile(UIProfileState.Hit, .4f);
        if (own && m.Kind == EventKind.ActionStarted) { profileAction = (ActionKind)m.Code; profileActionId = m.ActionId; }
        if (own && (m.Kind == EventKind.ActionEnded || m.Kind == EventKind.ActionCancelled) && m.ActionId == profileActionId)
        {
            if (m.Kind == EventKind.ActionEnded && (profileAction == ActionKind.Gather || profileAction == ActionKind.Craft))
                PlayEvents.EvUIProfile(UIProfileState.Success, 1f);
            profileAction = ActionKind.None; profileActionId = 0;
        }

        if (m.Kind == EventKind.Welcome)
        {
            profileAction = ActionKind.None; profileActionId = 0;
            Equipment.Clear();
            hits.Clear();
        }

        if (m.Kind == EventKind.Equipment && own)
        {
            if (m.Definition == 0)
            {
                Equipment.Remove(m.Code);
            }
            else
                Equipment[m.Code] = m.Definition;
        }

        if (m.Kind == EventKind.Quest && own)
            Quests.ApplyServerProgress(m.Definition, m.Code, (int)m.Value, (m.Flags & 1) != 0, (m.Flags & 2) != 0);
        if (m.Kind == EventKind.Tutorial && own)
        {
            TutorialPhase = m.Definition;
            TutorialEvidence = m.Flags;

            ApplyTutorialStep?.Invoke(TutorialPhase, m.Flags);
        }

        if (m.Kind == EventKind.Stats && own)
        {
            ReviveRemaining = m.Duration;
        }


    }

    void LateUpdate()
    {
        if (!initialized || Player == null)
        {
            return;
        }

        if (ReviveRemaining > 0)
        {
            ReviveRemaining = Mathf.Max(0, ReviveRemaining - Time.deltaTime);
        }
    }

    void Update()
    {
        if (Time.unscaledTime >= nextUIRefresh) { nextUIRefresh = Time.unscaledTime + .1f; PublishUIState(); }
        if (!initialized)
        {
            return;
        }

        if (TutorialPhase == 0 && !cameraDone && UnityEngine.Input.GetMouseButton(1))
        {
            cameraTime += Time.deltaTime;

            if (cameraTime >= 5)
            {
                cameraDone = true;

                PlayEvents.EvCameraCompleted();
            }
        }
    }

    public void Send(Request r)
    {
        if (Player == null)
        {
            return;
        }

        Player.Send(r, m =>
        {
            if (m.Error != ResultCode.None)
            {
                LastMessage = m.Error.ToString();
                PlayEvents.EvUINotice(LastMessage);

                Debug.Log("[Gameplay] " + r.Kind + ": " + m.Error);

            }
        });
    }

    public void Use(InventoryItem item)
    {
        int id = Catalog.ItemId(item);

        if (id == 0)
        {
            return;
        }

        Send(new Request { Kind = item is EquipmentItem ? RequestKind.Equip : RequestKind.UseItem, Definition = id, Position = Player.transform.position, Target = Mathf.RoundToInt(Player.transform.eulerAngles.y * 100) });
    }

    public void Unequip(EquipmentItem.EquipmentType slot) => Send(new Request { Kind = RequestKind.Unequip, Definition = (int)slot });

    public void Craft(CraftItemRecipe recipe)
    {
        int id = Catalog.RecipeId(recipe);

        if (id > 0)
        {
            Player?.GetComponent<PlayerActionController>().RequestCraft(id);
        }
    }

    public void Attack(int index)
    {
        if (Catalog.HasSkill(index + 1))
        {
            Player?.GetComponent<PlayerActionController>().RequestAttack(Registry.Progression.SkillId(index + 1));
        }
    }

    public void Claim(int quest) => Send(new Request { Kind = RequestKind.ClaimQuest, Definition = quest });
    public void AdvanceTutorial(int phase) => Send(new Request { Kind = RequestKind.Tutorial, Definition = phase });
    public void Revive() => Send(new Request { Kind = RequestKind.Revive });

    public void Preview(bool visible)
    {
        var camera = Camera.main?.GetComponent<GameplayCameraController>();

        if (camera != null && camera.PreviewCamera != null)
        {
            camera.PreviewCamera.SetActive(visible);
        }
    }

    public void ShowDamage(Vector3 position, ServerMessage m)
    {
        string key = m.Epoch + ":" + m.ActionId + ":" + m.Entity + ":" + m.ServerTime.ToString("R") + ":" + m.Hp.ToString("R");

        if (!hits.Add(key))
        {
            return;
        }

        if (hits.Count > 2048)
        {
            hits.Clear();
        }


        if (Camera.main != null) PlayEvents.EvUIDamage(new UIDamageData { ScreenPosition = Camera.main.WorldToScreenPoint(position + Vector3.up * 1.5f), Amount = Mathf.RoundToInt(m.Value) });
    }

    float nextUIRefresh;
    void OnEnable()
    {
        PlayEvents.UIStateRequested += PublishUIState;
        PlayEvents.UICommandRequested += ExecuteUICommand;
    }
    void OnDisable()
    {
        PlayEvents.UIStateRequested -= PublishUIState;
        PlayEvents.UICommandRequested -= ExecuteUICommand;
        PlayEvents.EvUIStateChanged(new InGameUIState());
    }
    void ExecuteUICommand(UICommand command)
    {
        if (Registry == null || Registry.Transport == null || !Registry.Transport.Ready || Player == null) return;
        if (ContainerInMap.Current == null || Catalog == null) return;
        var catalog = Catalog;
        switch (command.Kind)
        {
        case UICommandKind.Skill: Attack(command.Id - 1); break;
        case UICommandKind.UseItem:
            var item = catalog.Item(command.Id);
            if (item != null && Registry.Inventory.TryGetValue(command.Id, out int count) && count > 0) Use(item);
            break;
        case UICommandKind.Unequip: Unequip((EquipmentItem.EquipmentType)command.Id); break;
        case UICommandKind.Craft:
            foreach (var recipe in catalog.Recipes) if (recipe.Id == command.Id) { Craft(recipe.Definition); break; }
            break;
        case UICommandKind.ClaimQuest: Quests.ClaimReward(command.Id); break;
        case UICommandKind.UpgradeStat: Send(new Request { Kind = RequestKind.UpgradeStat, Definition = command.Id }); break;
        case UICommandKind.UpgradeSkill: Send(new Request { Kind = RequestKind.UpgradeSkill, Definition = command.Id }); break;
        case UICommandKind.ChooseClass: Send(new Request { Kind = RequestKind.ChooseClass, Definition = command.Id }); break;
        case UICommandKind.Revive: Revive(); break;
        case UICommandKind.Logout: Registry.Transport.Logout(); break;
        }
    }
    UIItemData Item(int id, int count, int slot = 0)
    {
        var definition = Registry.Catalog.Item(id);
        return new UIItemData { Id = id, Count = count, Slot = slot, Name = definition != null ? definition.ItemName : id.ToString(), Description = definition != null ? definition.ItemInstruction : "", Icon = definition != null ? definition.ItemImage : null, Usable = definition is IUsableItem };
    }
    public void PublishUIState()
    {
        var state = new InGameUIState();
        if (Registry == null || Registry.Transport == null || ContainerInMap.Current == null || Registry.Catalog == null) { PlayEvents.EvUIStateChanged(state); return; }
        var player = Registry.LocalActor;
        state.Ready = Registry.Transport.Ready && player != null;
        state.Hp = player != null ? player.Hp : 0; state.MaxHp = player != null ? player.MaxHp : 0;
        state.Dead = player != null && player.Mode == PlayerMode.Dead;
        state.ReviveRemaining = ReviveRemaining;
        state.Level = Registry.Progression.Level; state.Experience = Registry.Progression.Experience; state.RequiredExperience = Registry.Progression.RequiredExperience;
        var progression = Registry.Progression;
        state.GrowthLoaded = progression.IsLoaded;
        state.CharacterClass = progression.CharacterClass;
        state.StatPoints = progression.StatPoints;
        state.SkillPoints = progression.SkillPoints;
        state.AttackPower = progression.AttackPower;
        state.DefencePower = progression.DefencePower;
        state.MoveSpeed = progression.MoveSpeed;
        state.BaseMoveSpeed = progression.BaseMoveSpeed;
        state.SpeedRank = progression.MoveSpeedRank;
        state.MapCenter = Registry.MapCenter; state.MapRadius = Registry.MapRadius;
        state.MapId = Registry.CurrentMap;
        state.TutorialPhase = TutorialPhase;
        state.TutorialCleared = state.TutorialPhase == 0 ? CameraTutorialCompleted : state.TutorialPhase > 0 && state.TutorialPhase < 8 && (TutorialEvidence & (1 << state.TutorialPhase)) != 0;
        state.PlayerPosition = player != null ? player.transform.position : Vector3.zero;
        state.SelectedTarget = player != null && player.Controller != null && player.Controller.SelectedTarget != null ? player.Controller.SelectedTarget.EntityId : 0;
        var items = new List<UIItemData>();
        foreach (var entry in Registry.Inventory) if (entry.Value > 0) items.Add(Item(entry.Key, entry.Value));
        items.Sort((a, b) => a.Id.CompareTo(b.Id)); state.Items = items.ToArray();
        var equipment = new List<UIItemData>();
        foreach (var entry in Equipment) equipment.Add(Item(entry.Value, 1, entry.Key));
        state.Equipment = equipment.ToArray();
        var skills = new List<UISkillData>();
        foreach (var entry in Registry.Catalog.Skills)
        {
            if (!Enumerable.Range(1, 5).Any(slot => progression.SkillId(slot) == entry.Id)) continue;
            var cooldown = GetSkillCooldown(entry.Id);
            Registry.Progression.Skills.TryGetValue(entry.Id, out var growth);
            skills.Add(new UISkillData { Id = entry.Id, Slot = entry.Definition != null ? entry.Definition.AnimationSlot : entry.Id, Icon = entry.Definition != null ? entry.Definition.Icon : null, Upgradeable = entry.Definition != null && entry.Definition.CanExecute, Name = progression.CharacterClass == 2 ? entry.Definition.name : GrowthPopup.SkillName(entry.Id, entry.Definition != null ? entry.Definition.name : entry.Id.ToString()), Rank = growth != null ? growth.Rank : 0, Available = state.Ready && !state.Dead && entry.Definition != null && entry.Definition.CanExecute && Registry.Progression.CanUseSkill(entry.Id), Remaining = (float)Math.Max(0, cooldown.EndsAt - Registry.Transport.EstimatedServerTime), Duration = cooldown.Duration });
        }
        state.Skills = skills.OrderBy(s => s.Slot).ToArray();
        var recipes = new List<UIRecipeData>();
        foreach (var entry in Registry.Catalog.Recipes)
        {
            var definition = entry.Definition; if (definition == null) continue;
            var ingredients = new List<UIItemData>(); bool available = state.Ready && !state.Dead;
            foreach (var ingredient in definition.Ingredients)
            {
                int id = Registry.Catalog.ItemId(ingredient.IngredientItem);
                Registry.Inventory.TryGetValue(id, out int owned);
                var data = Item(id, ingredient.Amount); data.Description = "보유 " + owned + " / 필요 " + ingredient.Amount;
                ingredients.Add(data); available &= id > 0 && owned >= ingredient.Amount;
            }
            Sprite icon = null;
            foreach (var item in Registry.Catalog.Items) if (item.Definition != null && (item.Definition.ItemName == definition.ResultItemName || item.Definition.name == definition.ResultItemName)) { icon = item.Definition.ItemImage; break; }
            recipes.Add(new UIRecipeData { Id = entry.Id, Name = definition.ResultItemName, Icon = icon, Available = available, Ingredients = ingredients.ToArray() });
        }
        state.Recipes = recipes.ToArray();
        var quests = new List<UIQuestData>();
        if (Quests != null) foreach (var progress in Quests.ActiveQuests)
        {
            if (progress.Quest == null) continue;
            quests.Add(new UIQuestData { Id = progress.Quest.QuestId, Name = progress.Quest.QuestName, Description = progress.Quest.QuestDescription, Complete = progress.IsCompleted, Claimed = progress.RewardClaimed });
        }
        state.Quests = quests.ToArray();
        state.Enemies = Player != null && Player.Controller != null ? Player.Controller.EnemyValues() : Array.Empty<UIEnemyData>();
        PlayEvents.EvUIStateChanged(state);
    }

    void OnDestroy()
    {
        ApplyTutorialStep = null;
        if (Active == this)
        {
            Active = null;
        }
    }
}
}
