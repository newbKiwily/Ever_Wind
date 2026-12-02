using System;

using UnityEngine;

namespace EverWind.Gameplay
{
[CreateAssetMenu(menuName = "EverWind/Action Visual Profile")]
public class ActionVisualProfile : ScriptableObject
{
    public RuntimeAnimatorController Controller;

    public Vector3 VisualOffset;

    public Vector3 VisualEuler;

    public float VisualScale = 1;
    public float DeadHeightOffset;

    public AnimationClip Idle, Run, Damaged, Dead, Attack;

    public GameObject SwingEffect, HitEffect;
    public GameObject RunEffect, ExperienceEffect;
    public Vector3 RunEffectOffset;
    public Vector3 RunEffectScale = Vector3.one;

    public Vector3 EffectOffset = new Vector3(0, 1, 0);
    public Vector3 SwingEffectOffset, SwingEffectRotation, HitEffectOffset, HitEffectRotation;
    public Vector3 SwingEffectScale = Vector3.one, HitEffectScale = Vector3.one;

    public float SwingCue = .2f;

    [Range(.05f, .95f)]
    public float AttackImpactNormalized = .45f;

    public virtual AnimationClip ResolveClip(string state, WeaponAnimation weapon = null)
    {
        if (SkillDefinition.SlotForState(state) != 0) return Attack != null ? Attack : Idle;
        switch (state)
        {
            case "Run": case "CombatRun": return Run != null ? Run : Idle;
            case "Hit": case "Knockback": return Damaged != null ? Damaged : Idle;
            case "Dead": return Dead != null ? Dead : Idle;
            default: return Idle;
        }
    }
}
}
