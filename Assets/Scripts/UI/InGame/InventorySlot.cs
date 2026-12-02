public sealed class InventorySlot : ButtonSlot { protected override void OnClick(){Popups.Execute(UICommandKind.UseItem,Value);} }
