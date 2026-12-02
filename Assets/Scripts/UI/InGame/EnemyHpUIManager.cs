using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class EnemyHpUIManager : MonoBehaviour
{
    public const int PoolCapacity = PlayEvents.EnemyHpCapacity;
    [System.Serializable]
    public struct HpBar
    {
        public GameObject Root;
        public Image Fill;
    }

    public Canvas Canvas;
    public GameObject DamagePrefab;
    public Transform HpPool, DamageRoot;
    public HpBar[] Bars;
    readonly Dictionary<int, int> assigned = new Dictionary<int, int>();

    void OnEnable()
    {
        PlayEvents.UIEnemyTargetsChanged += Assign;
        PlayEvents.UIStateChanged += Apply;
        PlayEvents.UIEnemyPositionChanged += Move;
        PlayEvents.UIDamageShown += Damage;
    }
    void OnDisable()
    {
        PlayEvents.UIEnemyTargetsChanged -= Assign;
        PlayEvents.UIStateChanged -= Apply;
        PlayEvents.UIEnemyPositionChanged -= Move;
        PlayEvents.UIDamageShown -= Damage;
        ReleaseAll();
    }
    void ReleaseAll()
    {
        assigned.Clear();
        foreach (var bar in Bars) bar.Root.SetActive(false);
    }
    void Assign(UIEnemyData[] targets)
    {
        ReleaseAll();
        int index = 0;
        foreach (var target in targets)
        {
            if (index == PoolCapacity || index == Bars.Length) break;
            if (target.Hp <= 0 || assigned.ContainsKey(target.Id)) continue;
            assigned.Add(target.Id, index);
            SetHealth(index, target);
            Move(new UIEnemyPosition { Id = target.Id, ScreenPosition = target.ScreenPosition });
            ++index;
        }
    }
    void Apply(InGameUIState state)
    {
        if (!state.Ready || state.Dead) { ReleaseAll(); return; }
        foreach (var enemy in state.Enemies)
            if (assigned.TryGetValue(enemy.Id, out int index)) SetHealth(index, enemy);
    }
    void SetHealth(int index, UIEnemyData enemy)
    {
        Bars[index].Fill.fillAmount = enemy.MaxHp > 0 ? Mathf.Clamp01(enemy.Hp / enemy.MaxHp) : 0;
    }
    void Move(UIEnemyPosition data)
    {
        if (!assigned.TryGetValue(data.Id, out int index)) return;
        var row = Bars[index].Root;
        if (data.Removed) { row.SetActive(false); assigned.Remove(data.Id); return; }
        row.SetActive(data.ScreenPosition.z > 0);
        if (row.activeSelf) Position(row, data.ScreenPosition);
    }
    void Position(GameObject go, Vector3 screen)
    {
        RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)go.transform.parent, screen, Canvas.worldCamera, out var position);
        ((RectTransform)go.transform).anchoredPosition = position;
    }
    void Damage(UIDamageData data)
    {
        if (data.ScreenPosition.z <= 0 || DamagePrefab == null) return;
        var go = Instantiate(DamagePrefab, DamageRoot != null ? DamageRoot : transform);
        Position(go, data.ScreenPosition);
        go.GetComponent<TMP_Text>().text = data.Amount.ToString();
        Destroy(go, 1);
    }
}
