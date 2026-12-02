using System;
using UnityEngine;

namespace EverWind.Gameplay
{
    [CreateAssetMenu(menuName = "EverWind/Player Visual Profile")]
    public sealed class PlayerVisualProfile : ActionVisualProfile
    {
        public AnimationClip Gather, Craft, Success, Knockback;
        [Serializable]
        public struct WeaponEntry
        {
            public WeaponLocate Model;
            public WeaponAnimation Animation;
        }
        public WeaponEntry[] Weapons = Array.Empty<WeaponEntry>();
        public int DefaultWeapon;
        public WeaponAnimation DefaultAnimation => Weapons != null && DefaultWeapon >= 0 && DefaultWeapon < Weapons.Length ? Weapons[DefaultWeapon].Animation : null;

        public override AnimationClip ResolveClip(string state, WeaponAnimation weapon = null)
        {
            if (state == "Idle" || state == "Run") return base.ResolveClip(state, weapon);
            var combat = weapon != null ? weapon.ResolveClip(state) : null;
            if (combat != null) return combat;
            switch (state)
            {
                case "Gather": return Gather != null ? Gather : Idle;
                case "Craft": return Craft != null ? Craft : Gather != null ? Gather : Idle;
                case "Success": return Success != null ? Success : Idle;
                case "Knockback": return Knockback != null ? Knockback : Damaged;
                default: return base.ResolveClip(state, weapon);
            }
        }
    }
}
