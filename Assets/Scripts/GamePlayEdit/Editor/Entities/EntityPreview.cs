using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using EverWind.Gameplay;
using Object = UnityEngine.Object;

namespace EverWind.EntityEditing
{
    // Animation and visual particles only; no gameplay objects or hit simulation.
    public sealed class EntityPreview : IDisposable
    {
        readonly PreviewRenderUtility preview;
        readonly GameObject root;
        GameObject model, modelSource, swing, swingSource, hit, hitSource;
        Avatar avatarSource;
        Animator animator;
        AnimationClip clip;
        PlayableGraph graph;
        AnimationClipPlayable motion;
        Vector2 orbit = new Vector2(145, 15);
        float distance = 6;
        Vector3 focus = Vector3.up;
        public static readonly string[] States = { "Skill1", "Skill2", "Skill3", "Skill4", "Ulti", "CombatIdle", "CombatRun", "Idle", "Run", "Gather", "Craft", "Success", "Hit", "Knockback", "Dead" };
        WeaponLocate weapon;
        WeaponLocate weaponSource;
        string stateName = "Idle";

        public EntityPreview()
        {
            preview = new PreviewRenderUtility();
            root = new GameObject("Entity attack preview"); preview.AddSingleGO(root);
            preview.camera.fieldOfView = 35;
            preview.lights[0].intensity = 1.2f;
            preview.lights[0].transform.rotation = Quaternion.Euler(40, 40, 0);
            preview.lights[1].intensity = .8f;
        }

        public static float Duration(EntityEditorData data, int slot)
        {
            var attack = data.Clip(States[slot]);
            float length = attack != null ? attack.length : 1;
            if (slot >= 5) return Mathf.Max(.1f, length);
            return Mathf.Max(.1f, length, data.Kind == EntityEditorKind.Monster ? data.SwingCue + ParticleDuration(data.SwingEffect) : 0, length * data.AttackImpactNormalized + ParticleDuration(data.HitEffect));
        }
        static float ParticleDuration(GameObject prefab)
        {
            float duration = 0;
            if (prefab != null) foreach (var ps in prefab.GetComponentsInChildren<ParticleSystem>(true))
            {
                var m = ps.main;
                duration = Mathf.Max(duration, (m.startDelay.constantMax + (m.loop ? 2 : m.duration) + m.startLifetime.constantMax) / Mathf.Max(.01f, m.simulationSpeed));
            }
            return duration;
        }

        public void Evaluate(EntityEditorData data, int slot, float time)
        {
            if (modelSource != data.Model || avatarSource != data.Avatar)
            {
                if (graph.IsValid()) graph.Destroy(); clip = null;
                if (model != null) Object.DestroyImmediate(model);
                weapon = null; weaponSource = null;
                modelSource = data.Model; avatarSource = data.Avatar;
                model = data.Model != null ? Object.Instantiate(data.Model, root.transform) : null;
                animator = model != null ? model.GetComponentInChildren<Animator>(true) : null;
                if (model != null)
                {
                    Prepare(model);
                    foreach (var existing in model.GetComponentsInChildren<WeaponLocate>(true)) existing.gameObject.SetActive(false);
                }
                if (model != null && animator == null) animator = model.AddComponent<Animator>();
                if (animator != null)
                {
                    animator.applyRootMotion = false; animator.fireEvents = false;
                    if (data.Avatar != null) animator.avatar = data.Avatar;
                    animator.runtimeAnimatorController = null;
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                }
            }
            var selectedWeapon = data.SelectedWeapon?.Model;
            if (weaponSource != selectedWeapon)
            {
                if (weapon != null) Object.DestroyImmediate(weapon.gameObject);
                if (model != null) foreach (var existing in model.GetComponentsInChildren<WeaponLocate>(true)) existing.gameObject.SetActive(false);
                weaponSource = selectedWeapon;
                weapon = selectedWeapon != null && model != null ? Object.Instantiate(selectedWeapon, model.transform) : null;
                if (weapon != null) { weapon.gameObject.SetActive(true); Prepare(weapon.gameObject); weapon.Bind(animator); }
            }
            string state = States[slot];
            stateName = state;
            var attack = data.Clip(state);
            if (animator != null && attack != null)
            {
                if (clip != attack)
                {
                    if (graph.IsValid()) graph.Destroy(); clip = attack;
                    graph = PlayableGraph.Create("EverWind entity attack preview"); graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    motion = AnimationClipPlayable.Create(graph, clip); motion.SetApplyFootIK(false); motion.SetApplyPlayableIK(false);
                    AnimationPlayableOutput.Create(graph, "Attack", animator).SetSourcePlayable(motion); graph.Play();
                }
                motion.SetTime(Mathf.Clamp(time, 0, Mathf.Max(0, attack.length - .00001f))); graph.Evaluate(0);
            }
            else if (graph.IsValid()) { graph.Destroy(); clip = null; }
            bool combatStance = state == "CombatIdle" || state == "CombatRun";
            if (weapon != null) weapon.Apply(SkillDefinition.SlotForState(state) != 0 || combatStance, state == "CombatRun");
            if (model != null)
            {
                model.transform.localPosition = data.VisualOffset; model.transform.localRotation = Quaternion.Euler(data.VisualEuler);
                model.transform.localScale = data.Model.transform.localScale * data.VisualScale;
                var renderers = model.GetComponentsInChildren<Renderer>();
                if (renderers.Length > 0)
                {
                    var bounds = renderers[0].bounds; foreach (var r in renderers) bounds.Encapsulate(r.bounds);
                    focus = bounds.center;
                }
            }
            UpdateParticle(ref swing, ref swingSource, slot < 5 && data.Kind == EntityEditorKind.Monster ? data.SwingEffect : null, data.EffectOffset + data.SwingEffectOffset, data.SwingEffectRotation, data.SwingEffectScale, time - data.SwingCue);
            float impact = (attack != null ? attack.length : 1) * data.AttackImpactNormalized;
            UpdateParticle(ref hit, ref hitSource, slot < 5 ? data.HitEffect : null, data.EffectOffset + data.HitEffectOffset, data.HitEffectRotation, data.HitEffectScale, time - impact);
        }

        static void Prepare(GameObject instance)
        {
            foreach (var c in instance.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            foreach (var b in instance.GetComponentsInChildren<MonoBehaviour>(true)) if (b != null) b.enabled = false;
            foreach (var a in instance.GetComponentsInChildren<Animator>(true)) { a.applyRootMotion = false; a.fireEvents = false; }
            foreach (var ps in instance.GetComponentsInChildren<ParticleSystem>(true))
            {
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                ps.useAutoRandomSeed = false; ps.randomSeed = 1;
                var m = ps.main; m.playOnAwake = false; m.stopAction = ParticleSystemStopAction.None; m.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            }
        }

        void UpdateParticle(ref GameObject instance, ref GameObject source, GameObject prefab, Vector3 offset, Vector3 rotation, Vector3 scale, float elapsed)
        {
            if (source != prefab)
            {
                if (instance != null) Object.DestroyImmediate(instance);
                source = prefab; instance = prefab != null ? Object.Instantiate(prefab, root.transform) : null;
                if (instance != null) Prepare(instance);
            }
            if (instance == null) return;
            instance.transform.SetPositionAndRotation(offset, Quaternion.Euler(rotation));
            instance.transform.localScale = Vector3.Scale(prefab.transform.localScale, scale);
            instance.SetActive(elapsed >= 0);
            if (elapsed >= 0) foreach (var ps in instance.GetComponentsInChildren<ParticleSystem>(true)) ps.Simulate(elapsed, false, true, false);
        }

        public void Draw(Rect rect, bool showAttackParticle = true)
        {
            if (rect.width < 2 || rect.height < 2) return;
            var e = Event.current;
            if (rect.Contains(e.mousePosition))
            {
                if (e.type == EventType.MouseDrag && e.button == 1) { orbit.x += e.delta.x; orbit.y = Mathf.Clamp(orbit.y + e.delta.y, -80, 80); e.Use(); }
                if (e.type == EventType.ScrollWheel) { distance = Mathf.Clamp(distance + e.delta.y * .2f, .2f, 100); e.Use(); }
            }
            preview.camera.transform.rotation = Quaternion.Euler(orbit.y, orbit.x, 0);
            preview.camera.transform.position = focus - preview.camera.transform.forward * distance;
            preview.camera.nearClipPlane = .01f; preview.camera.farClipPlane = 1000;
            if (e.type == EventType.Repaint)
            {
                preview.BeginPreview(rect, GUIStyle.none);
                Texture image; try { preview.Render(true); } finally { image = preview.EndPreview(); }
                GUI.DrawTexture(rect, image, ScaleMode.StretchToFill, false);
            }
            GUI.Label(new Rect(rect.x + 8, rect.y + 6, rect.width - 16, 22), stateName +
                (SkillDefinition.SlotForState(stateName) != 0 ? showAttackParticle ? " · 공격/피격 파티클" : " · 피격 파티클" : "") +
                " | 우클릭 회전 / 휠 확대", EditorStyles.whiteLabel);
        }

        public void Dispose()
        {
            if (graph.IsValid()) graph.Destroy();
            preview.Cleanup();
        }
    }
}
