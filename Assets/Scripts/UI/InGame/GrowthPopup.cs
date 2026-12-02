using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using EverWind.Gameplay;

public sealed class GrowthPopup : MonoBehaviour
{
    public GrowthRow[] Stats, Skills;
    public TMP_Text StatPoints, SkillPoints, Changes;
    public Sprite NormalFrame, SelectedFrame;
    public Button ApplyButton, CloseButton;
    public PopupUIManager Popups;
    static readonly string[] Names = { "베기", "강타", "윈드밀", "분노", SkillDefinition.AnimationState(5) };
    static readonly string[] StatNames = { "공격력", "방어력", "이동 속도" };
    readonly int[] stats = new int[3], skills = new int[5];
    InGameUIState state;
    int selected = -1;
    int SkillId(int index) => state != null && state.Skills.Length > index ? state.Skills[index].Id : index + 1;

    public static string SkillName(int id, string fallback) => id >= 1 && id <= Names.Length ? Names[id - 1] : fallback;
    public void Select(GrowthRow row)
    {
        if (state == null || row.Kind != UISlotKind.SkillGrowth) return;
        selected = row.Key;
        Apply(state);
    }
    public void Adjust(GrowthRow row, int delta)
    {
        if (state == null) return;
        var draft = row.Kind == UISlotKind.Stat ? stats : skills;
        var rows = row.Kind == UISlotKind.Stat ? Stats : Skills;
        if (row.Key < 0 || row.Key >= rows.Length || rows[row.Key] != row) return;
        if (!(delta > 0 ? row.Plus : row.Minus).interactable) return;
        draft[row.Key] += delta;
        if (draft == skills) selected = row.Key;
        Apply(state);
    }
    void OnDisable()
    {
        Array.Clear(stats, 0, stats.Length);
        Array.Clear(skills, 0, skills.Length);
        selected = -1;
        state = null;
    }
    void Close() => Popups.Toggle(InGamePanel.None);
    public void Commit()
    {
        if (state == null || !ApplyButton.interactable) return;
        ApplyButton.interactable = false;
        for (int i = 0; i < stats.Length; i++)
            for (int n = 0; n < stats[i]; n++) Popups.Execute(UICommandKind.UpgradeStat, i + 1);
        for (int i = 0; i < skills.Length; i++)
            for (int n = 0; n < skills[i]; n++) Popups.Execute(UICommandKind.UpgradeSkill, SkillId(i));
        Close();
    }
    public void Apply(InGameUIState latest)
    {
        if (state != null && (state.Ready != latest.Ready || state.StatPoints != latest.StatPoints || state.SkillPoints != latest.SkillPoints))
        {
            Array.Clear(stats, 0, stats.Length);
            Array.Clear(skills, 0, skills.Length);
            selected = -1;
        }
        state = latest;
        int remainingStats = latest.StatPoints - stats.Sum();
        int remainingSkills = latest.SkillPoints - skills.Sum();
        StatPoints.text = "남은 포인트   <color=#FFE153>" + remainingStats + "</color>";
        SkillPoints.text = "남은 포인트   <color=#FFE153>" + remainingSkills + "</color>";
        bool valid = latest.GrowthLoaded && latest.Ready && !latest.Dead && remainingStats >= 0 && remainingSkills >= 0;
        string summary = "";
        for (int i = 0; i < Stats.Length; i++)
        {
            bool capped = i == 2 && latest.SpeedRank + stats[i] >= 5;
            if (i == 2 && latest.SpeedRank + stats[i] > 5) valid = false;
            float speed = latest.MoveSpeed + latest.BaseMoveSpeed * .075f * stats[2];
            Stats[i].Apply(new UISlotData
            {
                Kind = UISlotKind.Stat, Key = i, CommandId = i + 1,
                Name = StatNames[i],
                Count = i == 2 ? speed.ToString("0.##") : ((i == 0 ? latest.AttackPower : latest.DefencePower) + stats[i]).ToString(),
                Interactable = latest.Ready && !latest.Dead && latest.GrowthLoaded
            });
            Stats[i].CountText.color = stats[i] > 0 ? Accent : Color.white;
            Stats[i].Minus.interactable = stats[i] > 0;
            Stats[i].Plus.interactable = latest.Ready && !latest.Dead && latest.GrowthLoaded && remainingStats > 0 && !capped;
            if (stats[i] > 0) summary += StatNames[i] + " +" + stats[i] + "   ";
        }
        // Development progression reserves one point for each unregistered skill (slots 2–5).
        int reserved = Enumerable.Range(2, 4).Count(slot => !latest.Skills.Any(s => s.Slot == slot));
        for (int i = 0; i < Skills.Length; i++)
        {
            var skill = Array.Find(latest.Skills, s => s.Slot == i + 1);
            int rank = skill.Rank + skills[i];
            var row = Skills[i];
            row.Apply(new UISlotData
            {
                Kind = UISlotKind.SkillGrowth, Key = i, CommandId = skill.Id,
                Name = skill.Name, Count = skill.Upgradeable ? rank + " / 5" : "준비 중",
                Icon = skill.Icon,
                Description = skill.Upgradeable ? "랭크 " + rank + " / 5" : "스킬 등록 준비 중",
                Interactable = latest.Ready && !latest.Dead && latest.GrowthLoaded
            });
            row.Cost.text = skill.Upgradeable ? "1" : "—";
            row.CountText.color = skills[i] > 0 ? Accent : Color.white;
            row.Frame.sprite = selected == i ? SelectedFrame : NormalFrame;
            row.Minus.interactable = skills[i] > 0;
            row.Plus.interactable = latest.Ready && !latest.Dead && latest.GrowthLoaded && skill.Upgradeable && rank < 5 && remainingSkills > reserved;
            if (skills[i] > 0)
            {
                valid &= skill.Upgradeable && rank <= 5 && remainingSkills >= reserved;
                summary += skill.Name + " +" + skills[i] + "   ";
            }
        }
        Changes.text = summary.Length == 0 ? "변경 없음" : summary.TrimEnd();
        ApplyButton.interactable = valid && summary.Length > 0;
    }
    static readonly Color Accent = new Color(.40f, .90f, .22f);
}
