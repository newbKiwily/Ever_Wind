using System;
using UnityEditor;
using UnityEngine;
using EverWind.Gameplay;
using System.Collections.Generic;

namespace EverWind.EntityEditing
{
    public enum EntityEditorKind { Resource, Player, Monster }

    [Serializable]
    public sealed class EntityEditorData
    {
        public EntityEditorKind Kind;
        public string Name = "NewEntity";
        public GameObject Model;
        public Avatar Avatar;
        public SceneAsset RegistrationScene;
        public int DefinitionId = 1, VisualId, ItemId = 1, Capacity = 1;
        public int Attack = 10, Defence, MaxHp = 100, Experience = 10, AttackSkillId = 1;
        public float MoveSpeed = 2.5f, Radius = .5f, GatherTime = 5, RefillDelay = 10, AttackCooldown = 1.8f;
        public Vector3 VisualOffset, VisualEuler;
        public float VisualScale = 1, DeadHeightOffset, SwingCue = .2f, AttackImpactNormalized = .45f;
        public GameObject SwingEffect, HitEffect;
        public GameObject RunEffect, ExperienceEffect;
        public Vector3 RunEffectOffset;
        public Vector3 RunEffectScale = Vector3.one;
        public Vector3 EffectOffset = Vector3.up;
        public Vector3 SwingEffectOffset, SwingEffectRotation, HitEffectOffset, HitEffectRotation;
        public Vector3 SwingEffectScale = Vector3.one, HitEffectScale = Vector3.one;
        public AnimationClip Idle, Run, CombatIdle, CombatRun, Gather, Craft, Hit, Knockback, Dead, Success;
        public AnimationClip[] Skills = new AnimationClip[5];
        public AnimationClip[] SkillFallbacks = new AnimationClip[5];
        [Serializable]
        public sealed class WeaponData
        {
            public WeaponLocate Model;
            public WeaponAnimation Source;
            public AnimationClip CombatIdle, CombatRun;
            public AnimationClip[] Skills = new AnimationClip[5];

            public AnimationClip Clip(string state)
            {
                if (state == "CombatIdle") return CombatIdle;
                if (state == "CombatRun") return CombatRun;
                int slot = SkillDefinition.SlotForState(state);
                if (Skills != null && slot >= 1 && slot <= Skills.Length) return Skills[slot - 1];
                return null;
            }

            public static WeaponData Load(WeaponLocate model, WeaponAnimation source) => new WeaponData
            {
                Model = model, Source = source, CombatIdle = source != null ? source.CombatIdle : null,
                CombatRun = source != null ? source.CombatRun : null,
                Skills = source != null && source.Skills != null ? (AnimationClip[])source.Skills.Clone() : new AnimationClip[5]
            };
        }
        public List<WeaponData> Weapons = new List<WeaponData>();
        public int WeaponIndex;
        public WeaponData SelectedWeapon => Kind == EntityEditorKind.Player && WeaponIndex >= 0 && WeaponIndex < Weapons.Count ? Weapons[WeaponIndex] : null;
        public bool ReplaceResourceVisual;
        public bool AlignRendererBottom = true;
        public float HeightOffset, RespawnSeconds = 10;
        public string SourceVisualPath, SourceProfilePath, SourceControllerPath, SourcePlacementPath, SourceContent;
        public string SourceName;
        public EntityEditorKind SourceKind;
        public int SourceDefinitionId, SourceVisualId, SourceItemId;
        public string[] SourceAssetHashes;
        public string[] SourceWeaponPaths = Array.Empty<string>();
        public int PlacementInstanceId;
        public Vector3 SourceModelScale = Vector3.one;
        public bool Editing => !string.IsNullOrEmpty(SourceVisualPath);
        public string VisualPath => Editing ? SourceVisualPath : Folder + "/" + Name + "Visual.prefab";
        public string ProfilePath => Editing && !string.IsNullOrEmpty(SourceProfilePath) ? SourceProfilePath : Folder + "/" + Name + "Profile.asset";
        public string ControllerPath => Editing && !string.IsNullOrEmpty(SourceControllerPath) ? SourceControllerPath : Folder + "/" + Name + ".overrideController";
        public string PlacementPath => Editing ? SourcePlacementPath : Folder + "/" + Name + "Placement.prefab";

        public string Folder => Editing ? System.IO.Path.GetDirectoryName(SourceVisualPath).Replace('\\', '/') : "Assets/Scripts/GamePlayEdit/Entities/" + Kind + "/" + Name;
        public bool Alive => Kind != EntityEditorKind.Resource;

        public AnimationClip Clip(string state)
        {
            var weaponClip = SelectedWeapon?.Clip(state);
            if (weaponClip != null) return weaponClip;
            int slot = SkillDefinition.SlotForState(state);
            if (slot != 0)
                return Kind == EntityEditorKind.Player && SkillFallbacks != null && SkillFallbacks.Length >= slot && SkillFallbacks[slot - 1] != null
                    ? SkillFallbacks[slot - 1] : Skills[slot - 1] != null ? Skills[slot - 1] : Skills[0];
            switch (state)
            {
                case "Idle": return Idle;
                case "Run": return Run;
                case "CombatIdle": return CombatIdle != null ? CombatIdle : Idle;
                case "CombatRun": return CombatRun != null ? CombatRun : Run;
                case "Gather": return Gather != null ? Gather : Idle;
                case "Craft": return Craft != null ? Craft : Gather != null ? Gather : Idle;
                case "Hit": return Hit;
                case "Knockback": return Knockback != null ? Knockback : Hit;
                case "Dead": return Dead;
                case "Success": return Success != null ? Success : Idle;
                default: throw new InvalidOperationException("지원하지 않는 Animator 상태: " + state);
            }
        }
    }
}
