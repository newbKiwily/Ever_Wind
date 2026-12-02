using System;
using TMPro;
using UnityEngine;

[DefaultExecutionOrder(-140)]
public sealed class PopupUIManager : MonoBehaviour
{
    [Serializable] public struct PanelEntry { public InGamePanel Kind; public GameObject Root; }
    public PanelEntry[] Panels;
    public UIListPanel[] Lists;
    public UIControlButton[] Controls;
    public GrowthPopup Growth;
    public DeadUI Death;
    public GameObject Tooltip;
    public TMP_Text TooltipTitle, TooltipDescription;
    public Canvas Canvas;
    InGamePanel current;
    bool ready, dead;
    InGameUIState latest = new InGameUIState();

    void OnEnable()
    {
        latest = new InGameUIState(); ready = dead = false;
        PlayEvents.UIPanelRequested += Toggle;
        PlayEvents.UIStateChanged += Apply;
        PlayEvents.UIControlActivationRequested += ActivateControl;
        SetPanel(InGamePanel.None);
        PlayEvents.EvUIStateRequested();
    }
    void OnDisable()
    {
        PlayEvents.UIPanelRequested -= Toggle;
        PlayEvents.UIStateChanged -= Apply;
        PlayEvents.UIControlActivationRequested -= ActivateControl;
        PlayEvents.EvUIPanelChanged(InGamePanel.None);
    }
    void Update()
    {
        if (!latest.Ready || latest.CharacterClass == 0 || InputManager.IsTyping) return;
        var input = InputManager.Current;
        if (!latest.Dead)
        {
            if (input.GetInventoryKeyDown()) Toggle(InGamePanel.Inventory);
            if (input.GetCraftUIKeyDown()) Toggle(InGamePanel.Craft);
            if (input.GetGrowthKeyDown()) Toggle(InGamePanel.Growth);
            if (input.GetQuestUIKeyDown()) Toggle(InGamePanel.Quest);
        }
        if (input.GetUICloseKeyDown()) Toggle(InGamePanel.None);
    }
    public void Toggle(InGamePanel panel)
    {
        if (latest.Dead && panel != InGamePanel.Dead) return;
        SetPanel(current == panel ? InGamePanel.None : panel);
    }
    void SetPanel(InGamePanel panel)
    {
        current = panel;
        if (Panels != null) foreach (var entry in Panels)
            if (entry.Root != null && entry.Root.activeSelf != (entry.Kind == panel)) entry.Root.SetActive(entry.Kind == panel);
        ShowTooltip(default);
        RefreshViews();
        PlayEvents.EvUIPanelChanged(panel);
    }
    void Apply(InGameUIState state)
    {
        bool reset = ready && !state.Ready;
        bool deathChanged = dead != state.Dead;
        latest = state; ready = state.Ready; dead = state.Dead;
        if (deathChanged) SetPanel(state.Dead ? InGamePanel.Dead : InGamePanel.None);
        else if (reset) SetPanel(InGamePanel.None);
        else RefreshViews();
    }
    void RefreshViews()
    {
        if (Lists != null) foreach (var view in Lists)
            if (view != null && view.isActiveAndEnabled) view.Apply(latest);
        if (Growth != null && Growth.isActiveAndEnabled) Growth.Apply(latest);
        if (Death != null && Death.isActiveAndEnabled) Death.Apply(latest);
    }
    void ActivateControl(string id)
    {
        if (Controls != null) foreach (var control in Controls)
            if (control != null && control.ControlId == id) { control.Activate(); return; }
    }
    public void SelectRecipe(int id)
    {
        if (Lists != null) foreach (var view in Lists)
            if (view is CraftUI craft && craft.isActiveAndEnabled) { craft.Select(id); return; }
    }
    public void Execute(UICommandKind kind, int id = 0) => PlayEvents.EvUICommand(kind, id);
    public void ShowTooltip(UITooltipData data)
    {
        if (Tooltip == null) return;
        Tooltip.SetActive(data.Visible);
        if (!data.Visible) return;
        TooltipTitle.text = data.Title; TooltipDescription.text = data.Description;
        var rect = (RectTransform)Tooltip.transform;
        RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)Canvas.transform, data.ScreenPosition, Canvas.worldCamera, out var point);
        var bounds = ((RectTransform)Canvas.transform).rect;
        rect.anchoredPosition = new Vector2(Mathf.Clamp(point.x + 18, bounds.xMin, bounds.xMax - rect.rect.width), Mathf.Clamp(point.y - 18, bounds.yMin + rect.rect.height, bounds.yMax));
    }
}

