using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.EventSystems;

public sealed class SkillButton : UIControlButton, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    public Image CooldownImage;
    public Image Icon;
    public TMP_Text Label;
    bool available;
    float endsAt, duration;
    string skillName;
    int rank;

    protected override void OnDisable()
    {
        if (Popups != null) Popups.ShowTooltip(default);
        endsAt = duration = 0;
        if (CooldownImage != null) CooldownImage.enabled = false;
    }
    public void Apply(InGameUIState state)
    {
        available = false; skillName = null; endsAt = duration = 0;
        Label.text = Value.ToString();
        foreach (var skill in state.Skills) if (skill.Slot == Value)
        {
            if (Icon != null) { Icon.sprite = skill.Icon; Icon.enabled = skill.Icon != null; }
            available = skill.Available; endsAt = Time.unscaledTime + skill.Remaining;
            duration = skill.Duration; skillName = skill.Name; rank = skill.Rank; break;
        }
        Update();
    }
    void Update()
    {
        float remaining = Mathf.Max(0, endsAt - Time.unscaledTime);
        if (CooldownImage != null)
        {
            CooldownImage.enabled = remaining > 0 && duration > 0;
            CooldownImage.fillAmount = duration > 0 ? Mathf.Clamp01(remaining / duration) : 0;
        }
        if (_button != null) _button.interactable = available && remaining <= 0;
    }
    protected override void OnActivationRequested() { if (Display != null) Display.ScanNearbyEnemies(); }
    protected override void OnClick() { Display.Execute(UICommandKind.Skill, Value); }
    public void OnPointerClick(PointerEventData e)
    {
        // Button.onClick runs for usable skills. Disabled skills still refresh the HP-bar candidates.
        if (e.button == PointerEventData.InputButton.Left && _button != null && !_button.IsInteractable()) Activate();
    }
    public void OnPointerEnter(PointerEventData e)
    {
        if (Popups != null && !string.IsNullOrEmpty(skillName))
            Popups.ShowTooltip(new UITooltipData { Visible = true, Title = skillName, Description = "랭크 " + rank + "\n단축키 " + Value, ScreenPosition = e.position });
    }
    public void OnPointerExit(PointerEventData e) { if (Popups != null) Popups.ShowTooltip(default); }
}
