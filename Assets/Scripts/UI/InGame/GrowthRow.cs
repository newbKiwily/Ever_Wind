using TMPro;
using UnityEngine.UI;

public sealed class GrowthRow : ButtonSlot
{
    public TMP_Text Category, Cost;
    public Image Frame;
    public Button Minus, Plus;
    public GrowthPopup Growth;

    protected override void OnClick()
    {
        Growth.Select(this);
    }
}
