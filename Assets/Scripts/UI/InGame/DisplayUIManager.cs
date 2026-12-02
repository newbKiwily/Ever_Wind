using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class DisplayUIManager : MonoBehaviour
{
    public TMP_Text Health, Growth, Target, Notice;
    public Image HpBar;
    public RectTransform MinimapPlayer;
    public SkillButton[] Skills;
    public UIControlButton[] Controls;
    public PopupUIManager Popups;
    public PlayerProfileUI Profile;
    public MinimapView Map;
    public TextRenderManager Tutorial;
    public GameObject ClassChoice;
    public Image GrowthIcon;
    public Sprite WarriorGrowthIcon, MageGrowthIcon;
    InGameUIState latest = new InGameUIState();
    float noticeUntil;

    void OnEnable()
    {
        PlayEvents.UIStateChanged += Apply;
        PlayEvents.UIProfileChanged += ChangeProfile;
        PlayEvents.UINotice += ShowNotice;
        PlayEvents.UIControlActivationRequested += ActivateControl;
        PlayEvents.EvUIStateRequested();
    }
    void OnDisable()
    {
        PlayEvents.UIStateChanged -= Apply;
        PlayEvents.UIProfileChanged -= ChangeProfile;
        PlayEvents.UINotice -= ShowNotice;
        PlayEvents.UIControlActivationRequested -= ActivateControl;
    }
    void Apply(InGameUIState state)
    {
        latest = state;
        if (ClassChoice != null) ClassChoice.SetActive(state.Ready && state.GrowthLoaded && state.CharacterClass == 0);
        if (GrowthIcon != null) GrowthIcon.sprite = state.CharacterClass == 2 ? MageGrowthIcon : WarriorGrowthIcon;
        Health.text = state.Ready ? Mathf.CeilToInt(state.Hp) + " / " + Mathf.CeilToInt(state.MaxHp) : "접속 준비 중";
        HpBar.fillAmount = state.MaxHp > 0 ? Mathf.Clamp01(state.Hp / state.MaxHp) : 0;
        Growth.text = "Lv. " + state.Level + "    EXP " + state.Experience + " / " + state.RequiredExperience;
        if (Target != null) { Target.text = ""; Target.gameObject.SetActive(false); }
        if (Skills != null) foreach (var skill in Skills) if (skill != null) skill.Apply(state);
        if (Profile != null) Profile.Apply(state);
        if (Map != null) Map.Apply(state);
        if (Tutorial != null) Tutorial.Apply(state);
    }
    void Update()
    {
        if (noticeUntil > 0 && Time.unscaledTime >= noticeUntil) { noticeUntil = 0; if (Notice != null) Notice.text = ""; }
        if (!latest.Ready || latest.Dead || latest.CharacterClass == 0 || InputManager.IsTyping) return;
        int skill = InputManager.Current.GetAttackKeyDown();
        if (skill > 0) ActivateControl("skill:" + skill);
    }
    void ActivateControl(string id)
    {
        if (Controls != null) foreach (var control in Controls)
            if (control != null && control.ControlId == id) { control.Activate(); return; }
    }
    public void ScanNearbyEnemies()
    {
        if (latest.Ready && !latest.Dead) PlayEvents.EvUINearbyEnemiesRequested();
    }
    public void Execute(UICommandKind kind, int id = 0) => PlayEvents.EvUICommand(kind, id);
    void ChangeProfile(UIProfileState state, float duration) { if (Profile != null) Profile.Change(state, duration); }
    void ShowNotice(string text) { if (Notice != null) Notice.text = text; noticeUntil = Time.unscaledTime + 3; }
}
