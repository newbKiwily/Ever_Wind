using TMPro;
using UnityEngine;

public sealed class DeadUI : MonoBehaviour
{
    public TMP_Text Remaining;
    public UIControlButton Revive;
    public void Apply(InGameUIState state)
    {
        Remaining.text = state.ReviveRemaining > 0 ? "부활까지 " + Mathf.CeilToInt(state.ReviveRemaining) + "초" : "다시 일어설 준비가 되었습니다.";
        if (Revive != null) Revive.SetState(new UIControlState { Control = "revive", Enabled = state.Ready && state.Dead && state.ReviveRemaining <= 0 });
    }
}
