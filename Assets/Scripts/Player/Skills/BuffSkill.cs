namespace EverWind.Gameplay
{
public sealed class BuffSkill : SkillDefinition
{
    public float BuffDuration = 10;
    public float BuffTime = .5f;
    public float AttackBonus, DefenceBonus, MoveSpeedBonus;

    public override bool CanExecute => true;

    void OnEnable()
    {
        Kind = SkillKind.Buff;
        Reach = 0;
        Damage = 0;
        RequiresTarget = false;
    }
}
}
