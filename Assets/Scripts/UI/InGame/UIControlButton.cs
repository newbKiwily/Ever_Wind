using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(UnityEngine.UI.Button))]
public class UIControlButton : MonoBehaviour
{
    public string ControlId;
    public bool OpensPanel;
    public InGamePanel Panel;
    public UICommandKind Command;
    public int Value;
    public DisplayUIManager Display;
    public PopupUIManager Popups;
    protected UnityEngine.UI.Button _button;

    protected virtual void Awake()
    {
        _button = GetComponent<UnityEngine.UI.Button>();
        _button.onClick.AddListener(Activate);
    }
    protected virtual void OnEnable() { }
    protected virtual void OnDisable() { }
    protected virtual void OnDestroy() { if (_button != null) _button.onClick.RemoveListener(Activate); }
    public void SetState(UIControlState state)
    {
        if (state.Control != ControlId) return;
        Value = state.Value;
        if (_button == null) _button = GetComponent<UnityEngine.UI.Button>();
        _button.interactable = state.Enabled;
    }
    public void Activate()
    {
        if (!isActiveAndEnabled || _button == null) return;
        OnActivationRequested();
        if (!_button.IsInteractable()) return;
        OnClick();
    }
    protected virtual void OnActivationRequested() { }
    protected virtual void OnClick()
    {
        if (OpensPanel) Popups.Toggle(Panel);
        else if (Display != null) Display.Execute(Command, Value);
        else Popups.Execute(Command, Value);
    }
}
