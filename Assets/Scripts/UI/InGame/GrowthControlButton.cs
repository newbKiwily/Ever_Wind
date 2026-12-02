public sealed class GrowthControlButton : UIControlButton
{
    public GrowthPopup Growth;
    public GrowthRow Row;
    public int Delta;

    protected override void OnClick()
    {
        if (Row != null) Growth.Adjust(Row, Delta);
        else Growth.Commit();
    }
}
