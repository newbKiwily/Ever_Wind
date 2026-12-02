using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;

public abstract class Slot : UIControlButton, IPointerEnterHandler, IPointerExitHandler
{
    public UISlotKind Kind;
    public int Key;
    public UnityEngine.UI.Image ItemImage;
    public TMP_Text CountText, NameText;
    protected UISlotData data;

    protected override void OnDisable() { if (Popups != null) Popups.ShowTooltip(default); }
    public void Apply(UISlotData value)
    {
        data = value; Value = value.CommandId;
        if (ItemImage != null) { ItemImage.sprite = value.Icon; ItemImage.enabled = value.Icon != null; }
        if (CountText != null) CountText.text = value.Count;
        if (NameText != null) NameText.text = value.Name;
        if (_button == null) _button = GetComponent<UnityEngine.UI.Button>();
        _button.interactable = value.Interactable;
    }
    public void OnPointerEnter(PointerEventData e)
    {
        if (Popups != null && !string.IsNullOrEmpty(data.Name))
            Popups.ShowTooltip(new UITooltipData { Visible = true, Title = data.Name, Description = data.Description, ScreenPosition = e.position });
    }
    public void OnPointerExit(PointerEventData e) { if (Popups != null) Popups.ShowTooltip(default); }
}
