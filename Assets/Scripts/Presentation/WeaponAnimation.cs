using UnityEngine;

namespace EverWind.Gameplay
{
    [CreateAssetMenu(menuName = "EverWind/Weapon Animation")]
    public sealed class WeaponAnimation : ScriptableObject
    {
        public AnimationClip CombatIdle, CombatRun;
        public AnimationClip Idle, Run;
        public AnimationClip[] Skills = new AnimationClip[5];

        public AnimationClip ResolveClip(string state)
        {
            if (state == "CombatIdle") return CombatIdle;
            if (state == "CombatRun") return CombatRun;
            if (state == "Idle") return Idle;
            if (state == "Run") return Run;
            int slot = SkillDefinition.SlotForState(state);
            if (Skills != null && slot >= 1 && slot <= Skills.Length) return Skills[slot - 1];
            return null;
        }
    }
}
