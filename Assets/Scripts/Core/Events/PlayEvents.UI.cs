using System;
using UnityEngine;
using EverWind.Gameplay;

public enum InGamePanel { None, Inventory, Craft, Quest, Dead, Growth }
public enum UICommandKind { Skill, UseItem, Unequip, Craft, ClaimQuest, Revive, Logout, UpgradeStat, UpgradeSkill, ChooseClass }
public enum UISlotKind { Inventory, Equipment, Recipe, Ingredient, Quest, Stat, SkillGrowth }
public enum UIProfileState { Normal, Hit, Success, Hurt }

public struct UICommand { public UICommandKind Kind; public int Id; }
public struct UIItemData
{
    public int Id, Count, Slot;
    public string Name, Description;
    public Sprite Icon;
    public bool Usable;
}
public struct UISkillData
{
    public int Id, Rank;
    public int Slot;
    public Sprite Icon;
    public bool Upgradeable;
    public string Name;
    public float Remaining, Duration;
    public bool Available;
}
public struct UIRecipeData
{
    public int Id;
    public string Name;
    public Sprite Icon;
    public bool Available;
    public UIItemData[] Ingredients;
}
public struct UIQuestData
{
    public int Id;
    public string Name, Description;
    public bool Complete, Claimed;
}
public struct UIEnemyData
{
    public int Id;
    public string Name;
    public float Hp, MaxHp;
    public Vector3 ScreenPosition, Position;
}
public struct UIEnemyPosition { public int Id; public Vector3 ScreenPosition; public bool Removed; }
// UI에는 표시값의 복사본만 전달한다. 개체/게임 매니저 참조는 전달하지 않는다.
public sealed class InGameUIState
{
    public bool Ready, Dead;
    public float Hp, MaxHp, ReviveRemaining;
    public bool GrowthLoaded;
    public int CharacterClass;
    public int StatPoints, SkillPoints, AttackPower, DefencePower, SpeedRank;
    public float MoveSpeed;
    public float BaseMoveSpeed;
    public int Level, Experience, RequiredExperience, SelectedTarget, MapId;
    public Vector3 PlayerPosition, MapCenter;
    public float MapRadius;
    public int TutorialPhase = -1;
    public bool TutorialCleared;
    public UIItemData[] Items = Array.Empty<UIItemData>(), Equipment = Array.Empty<UIItemData>();
    public UISkillData[] Skills = Array.Empty<UISkillData>();
    public UIRecipeData[] Recipes = Array.Empty<UIRecipeData>();
    public UIQuestData[] Quests = Array.Empty<UIQuestData>();
    public UIEnemyData[] Enemies = Array.Empty<UIEnemyData>();
}
public struct UISlotData
{
    public UISlotKind Kind;
    public int Key, CommandId;
    public string Name, Description, Count;
    public Sprite Icon;
    public bool Interactable;
}
public struct UIControlState { public string Control; public int Value; public bool Enabled; }
public struct UITooltipData { public string Title, Description; public Vector2 ScreenPosition; public bool Visible; }
public struct UIDamageData { public Vector3 ScreenPosition; public int Amount; }

public static partial class PlayEvents
{
    public const int EnemyHpCapacity = 10;
    public static event Action<UIProfileState, float> UIProfileChanged;
    public static void EvUIProfile(UIProfileState state, float duration) => UIProfileChanged?.Invoke(state, duration);
    public static event Action UIStateRequested;
    public static event Action<InGameUIState> UIStateChanged;
    public static event Action<UIEnemyPosition> UIEnemyPositionChanged;
    public static event Action UINearbyEnemiesRequested;
    public static event Action<UIEnemyData[]> UIEnemyTargetsChanged;
    public static event Action<UICommand> UICommandRequested;
    public static event Action<string> UIControlActivationRequested;
    public static event Action<InGamePanel> UIPanelRequested;
    public static event Action<InGamePanel> UIPanelChanged;
    public static event Action<UIDamageData> UIDamageShown;
    public static event Action<string> UINotice;
    public static void EvUIStateRequested() => UIStateRequested?.Invoke();
    public static void EvUIStateChanged(InGameUIState state) => UIStateChanged?.Invoke(state ?? new InGameUIState());
    public static void EvUIEnemyPosition(UIEnemyPosition position) => UIEnemyPositionChanged?.Invoke(position);
    public static void EvUINearbyEnemiesRequested() => UINearbyEnemiesRequested?.Invoke();
    public static void EvUIEnemyTargets(UIEnemyData[] targets) => UIEnemyTargetsChanged?.Invoke(targets ?? Array.Empty<UIEnemyData>());
    public static void EvUICommand(UICommandKind kind, int id = 0) => UICommandRequested?.Invoke(new UICommand { Kind = kind, Id = id });
    public static void EvUIActivate(string control) => UIControlActivationRequested?.Invoke(control);
    public static void EvUIPanelRequested(InGamePanel panel) => UIPanelRequested?.Invoke(panel);
    public static void EvUIPanelChanged(InGamePanel panel) => UIPanelChanged?.Invoke(panel);
    public static void EvUIDamage(UIDamageData data) => UIDamageShown?.Invoke(data);
    public static void EvUINotice(string text) => UINotice?.Invoke(text);
}
