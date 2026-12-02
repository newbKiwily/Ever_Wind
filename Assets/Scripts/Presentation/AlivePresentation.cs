using System.Collections.Generic;

using UnityEngine;

namespace EverWind.Gameplay
{
public sealed class AlivePresentation
{
    private System.Action<Vector3, ServerMessage> reportDamage;
    private readonly AliveServerTransmitter actor;

    private readonly ActionVisualProfile profile;

    private readonly Animator animator;
    private readonly WeaponLocate[] weapons;
    private readonly Vector3 visualLocalPosition;

    private readonly HashSet<ulong> seen = new HashSet<ulong>();

    private readonly Queue<ulong> seenOrder = new Queue<ulong>();

    private Vector3 lastPosition;

    private ulong action;

    private ActionKind kind;

    private int skill;

    private SkillDefinition skillDefinition;

    private double start, hitUntil, knockbackUntil;
    private double successUntil;

    private float duration;
    private float hitDuration;
    private float knockbackDuration;

    private bool swing;
    private bool castPlayed;
    private GameObject castVisual;
    private readonly Dictionary<int, (double End, GameObject Visual)> buffVisuals = new Dictionary<int, (double, GameObject)>();
    private readonly List<int> expiredBuffVisuals = new List<int>();
    private GameObject runVisual;
    private ParticleSystem[] runParticles;
    private bool runEmitting, deathPlayed;
    private Vector3 roCenter;
    private Vector3 skillEffectCenter;
    private AnimatorOverrideController skillController;
    private WeaponAnimation weaponAnimation;
    private readonly List<KeyValuePair<AnimationClip, AnimationClip>> overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>();

    public uint PresentedActionCount { get; private set; }
    public bool HasAction => action != 0;
    public void Dispose()
    {
        reportDamage = null;
        ClearVisuals();
    }

    private void ClearVisuals()
    {
        ClearCastEffect();
        ClearBuffEffects();
        if (runVisual != null) { runVisual.SetActive(false); Object.Destroy(runVisual); }
        runVisual = null;
        runParticles = null;
        runEmitting = false;
        if (skillController != null) Object.Destroy(skillController);
        skillController = null;
    }
    public bool IsKnockedBack => actor.Mode != PlayerMode.Dead && (actor.Transport != null ? actor.Transport.EstimatedServerTime : Time.unscaledTimeAsDouble) < knockbackUntil;

    private WeaponAnimation CurrentWeapon()
    {
        foreach (var weapon in weapons)
            if (weapon != null && weapon.gameObject.activeSelf) return weapon.Animation;
        return null;
    }

    private AnimationClip ResolveClip(string state)
    {
        if (kind == ActionKind.Attack && skillDefinition is BuffSkill buff && buff.Animation != null && state == StateName())
            return buff.Animation;
        var weaponClip = weaponAnimation != null ? weaponAnimation.ResolveClip(state) : null;
        if (weaponClip != null) return weaponClip;
        if (kind == ActionKind.Attack && skillDefinition != null && skillDefinition.Animation != null && state == StateName())
            return skillDefinition.Animation;
        return profile != null ? profile.ResolveClip(state, weaponAnimation) : null;
    }

    private void RefreshController()
    {
        weaponAnimation = CurrentWeapon();
        if (animator == null || profile == null || profile.Controller == null) return;
        if (skillController == null)
        {
            var source = profile.Controller as AnimatorOverrideController;
            skillController = new AnimatorOverrideController(source != null ? source.runtimeAnimatorController : profile.Controller);
            overrides.Clear();
            skillController.GetOverrides(overrides);
        }
        for (int i = 0; i < overrides.Count; ++i)
            overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(overrides[i].Key, ResolveClip(overrides[i].Key.name));
        skillController.ApplyOverrides(overrides);
        animator.runtimeAnimatorController = skillController;
    }

    public void InterruptSuccess()
    {
        successUntil = 0;

        if (animator != null && animator.runtimeAnimatorController != null)
        {
            animator.SetBool("Success", false);
        }
    }

    public AlivePresentation(AliveServerTransmitter actor, ActionVisualProfile profile, Animator animator, System.Action<Vector3, ServerMessage> reportDamage = null)
    {
        this.reportDamage = reportDamage;
        this.actor = actor;

        this.profile = profile;

        this.animator = animator;
        weapons = animator != null ? animator.GetComponentsInChildren<WeaponLocate>(true) : System.Array.Empty<WeaponLocate>();
        visualLocalPosition = animator != null ? animator.transform.localPosition : Vector3.zero;

        if (animator != null && profile != null)
        {
            RefreshController();

            animator.applyRootMotion = false;

            animator.fireEvents = false;
        }

        lastPosition = actor.transform.position;
    }

    private void ResetForSpawn(Vector3 position)
    {
        ClearVisuals();
        seen.Clear();
        seenOrder.Clear();

        action = 0;

        kind = ActionKind.None;

        skill = 0;
        skillDefinition = null;

        start = 0;
        hitUntil = 0;
        knockbackUntil = 0;
        successUntil = 0;

        duration = 0;

        hitDuration = 0;
        knockbackDuration = 0;

        swing = false;

        deathPlayed = actor.Mode == PlayerMode.Dead;

        lastPosition = position;

        PresentedActionCount = 0;

        if (animator != null && animator.runtimeAnimatorController != null)
        {
            RefreshController();
            animator.transform.localPosition = visualLocalPosition;
            animator.Rebind();

            // Inactive prefab instances receive parameters on their first active Tick.
            if (animator.isInitialized) animator.SetFloat("ActionSpeed", 1);
        }
    }

    public void Handle(ServerMessage message)
    {
        if (message.Kind == EventKind.ClassState)
        {
            int index = message.Definition == 2 ? 1 : 0;
            if (profile is PlayerVisualProfile playerProfile && playerProfile.Weapons != null && index < playerProfile.Weapons.Length)
            {
                var selected = playerProfile.Weapons[index].Animation;
                foreach (var weapon in weapons)
                    weapon.gameObject.SetActive(selected != null && weapon.Animation != null && weapon.Animation.name == selected.name);
            }
            RefreshController();
        }
        if (message.Kind == EventKind.Spawn)
        {
            ResetForSpawn(message.Position);
        }

        if (message.Kind == EventKind.ActionStarted)
        {
            InterruptSuccess();
            if (!seen.Add(message.ActionId))
            {
                return;
            }

            seenOrder.Enqueue(message.ActionId);

            if (seenOrder.Count > 256)
            {
                seen.Remove(seenOrder.Dequeue());
            }

            ++PresentedActionCount;
            ClearCastEffect();
            castPlayed = false;
            roCenter = message.Velocity;

            action = message.ActionId;

            kind = (ActionKind)message.Code;

            skill = message.Definition;
            // 채집의 아이템 ID와 제작법 ID를 공격 스킬 ID로 해석하지 않는다.
            skillDefinition = kind == ActionKind.Attack && actor.Kind == EntityKind.Player ? actor.Registry?.Catalog?.Skill(skill) : null;
            skillEffectCenter = actor.Registry != null && actor.Registry.TryGet(message.Target, out var effectTarget)
                ? effectTarget.transform.position : actor.transform.position;

            start = message.Value;

            duration = message.Duration;

            swing = false;

            if (animator != null)
            {
                RefreshController();
                animator.SetInteger("ActionSlot", Slot());

                animator.SetBool("ActionRunning", true);

                animator.ResetTrigger("ActionStart");

                animator.SetTrigger("ActionStart");
            }

            if (actor.Registry != null && actor.Registry.TryGet(message.Target, out var target))
            {
                Vector3 direction = target.transform.position - actor.transform.position;

                direction.y = 0;

                if (direction.sqrMagnitude > .001f)
                {
                    actor.transform.rotation = Quaternion.LookRotation(direction);
                }
            }
        }

        if ((message.Kind == EventKind.ActionEnded || message.Kind == EventKind.ActionCancelled) && action == message.ActionId)
        {
            ClearCastEffect();
            if (message.Kind == EventKind.ActionEnded && (kind == ActionKind.Gather || kind == ActionKind.Craft))
            {
                var success = profile != null ? profile.ResolveClip("Success") : null;
                successUntil = (actor.Transport != null ? actor.Transport.EstimatedServerTime : Time.unscaledTimeAsDouble) + (success != null ? success.length : 0);
            }

            action = 0;

            if (animator != null)
            {
                animator.SetBool("ActionRunning", false);

                animator.ResetTrigger("ActionStart");
            }
        }

        double now = actor.Transport != null ? actor.Transport.EstimatedServerTime : Time.unscaledTimeAsDouble;

        if (message.Kind == EventKind.BuffApplied && actor.Mode != PlayerMode.Dead)
        {
            double end = message.ServerTime + message.Duration;
            if (end > now && actor.Registry?.Catalog?.Skill(message.Definition) is BuffSkill buff && buff.CastEffect != null)
            {
                if (buffVisuals.TryGetValue(message.Definition, out var current) && current.Visual != null)
                    buffVisuals[message.Definition] = (end, current.Visual);
                else
                    buffVisuals[message.Definition] = (end, SpawnEffect(buff.CastEffect, followCaster: true, offset: buff.CastEffectOffset, rotation: buff.CastEffectRotation, scale: buff.CastEffectScale, loop: true));
            }
        }

        if (message.Mode == PlayerMode.Dead && (message.Kind == EventKind.Hit || message.Kind == EventKind.State))
        {
            ClearCastEffect();
            ClearBuffEffects();
        }

        if (message.Kind == EventKind.State || message.Kind == EventKind.Spawn)
        {
            bool knocked = (message.Flags & (ushort)HitReaction.Knockback) != 0;

            knockbackUntil = knocked ? message.ServerTime + message.HitTime : 0;

            if (knocked && knockbackDuration <= 0)
            {
                knockbackDuration = message.HitTime;
            }

            if ((message.Flags & (ushort)HitReaction.Hit) != 0)
            {
                hitUntil = message.ServerTime + message.HitTime;

                if (hitDuration <= 0)
                {
                    hitDuration = message.HitTime;
                }
            }
            else if (!knocked)
            {
                hitUntil = 0;
            }
        }

        if (message.Kind == EventKind.Hit)
        {
            if (message.Mode == PlayerMode.Dead && actor.Kind == EntityKind.Monster && !deathPlayed)
            {
                deathPlayed = true;
                if (profile != null && profile.ExperienceEffect != null && profile.ExperienceEffect.GetComponent<ExperienceParticles>() != null && actor.Registry != null &&
                    actor.Registry.TryGet(message.Target, out var recipient) && recipient.Kind == EntityKind.Player)
                {
                    // Keep the effect in the map after the monster is hidden or reused.
                    var effect = Object.Instantiate(profile.ExperienceEffect, message.Position + Vector3.up * .6f, Quaternion.identity, actor.transform.parent);
                    effect.GetComponent<ExperienceParticles>().Begin(recipient.transform);
                }
            }
            InterruptSuccess();
            if (message.Mode == PlayerMode.Dead)
            {
                hitUntil = 0;
                knockbackUntil = 0;
            }
            else if ((message.Flags & (ushort)HitReaction.Knockback) != 0)
            {
                hitUntil = 0;

                knockbackUntil = message.ServerTime + message.Duration;
                knockbackDuration = message.Duration;

                var pushDirection = message.Velocity;
                pushDirection.y = 0;

                if (pushDirection.sqrMagnitude > .001f)
                {
                    // 실제 밀림의 반대쪽을 바라봐 뒤로 밀리는 동작과 방향을 맞춘다.
                    actor.transform.rotation = Quaternion.LookRotation(-pushDirection);
                }

                animator?.ResetTrigger("HitStart");
            }
            else if ((message.Flags & (ushort)HitReaction.DamageOnly) != 0)
            {
                // 공격 중 피해 전용 반응은 남아 있던 일반 피격 모션도 종료한다.
                // 이미 진행 중인 넉백의 종료 시각과 표현은 유지한다.
                if (now >= knockbackUntil)
                {
                    hitUntil = 0;

                    animator?.ResetTrigger("HitStart");
                }
            }
            else if (now >= knockbackUntil)
            {
                hitDuration = message.Duration;

                hitUntil = message.ServerTime + message.Duration;

                if (animator != null && now < hitUntil)
                {
                    animator.ResetTrigger("HitStart");

                    animator.SetTrigger("HitStart");
                }
            }

            SpawnEffect(profile != null ? profile.HitEffect : null, offset: profile != null ? profile.HitEffectOffset : Vector3.zero, rotation: profile != null ? profile.HitEffectRotation : Vector3.zero, scale: profile != null ? profile.HitEffectScale : Vector3.one);

            reportDamage?.Invoke(actor.transform.position, message);
        }
    }

    public void Tick(float dt)
    {
        if (CurrentWeapon() != weaponAnimation) RefreshController();
        double now = actor.Transport != null ? actor.Transport.EstimatedServerTime : Time.unscaledTimeAsDouble;

        if (action == 0 || now >= start + duration || actor.Mode == PlayerMode.Dead)
            ClearCastEffect();

        foreach (var entry in buffVisuals)
        {
            if (entry.Value.End > now) continue;
            RemoveBuffVisual(entry.Value.Visual);
            expiredBuffVisuals.Add(entry.Key);
        }
        foreach (int id in expiredBuffVisuals) buffVisuals.Remove(id);
        expiredBuffVisuals.Clear();

        Vector3 position = actor.transform.position;

        bool moving = (position - lastPosition).sqrMagnitude > .000001f;

        lastPosition = position;

        if (animator != null && animator.runtimeAnimatorController != null)
        {
            bool knocked = actor.Mode != PlayerMode.Dead && now < knockbackUntil;

            animator.SetFloat("Speed", moving ? 1 : 0);

            animator.SetBool("Combat", actor.Mode == PlayerMode.Combat);
            if (moving || action != 0 || actor.Mode != PlayerMode.NonCombat) successUntil = 0;
            animator.SetBool("Success", now < successUntil);
            animator.SetBool("Dead", actor.Mode == PlayerMode.Dead);
            if (profile != null && profile.DeadHeightOffset != 0)
            {
                var state = animator.GetCurrentAnimatorStateInfo(0);
                float blend = actor.Mode == PlayerMode.Dead && state.IsName("Dead") ? Mathf.SmoothStep(0, 1, Mathf.Clamp01(state.normalizedTime)) : 0;
                float parentScale = animator.transform.parent != null ? animator.transform.parent.lossyScale.y : 1;
                // 시각 모델만 내려 서버 좌표와 이동/충돌 판정에는 영향을 주지 않는다.
                animator.transform.localPosition = visualLocalPosition + Vector3.up * (profile.DeadHeightOffset * blend / Mathf.Max(.001f, parentScale));
            }
            animator.SetBool("Knockback", knocked);
            animator.SetBool("Hit", actor.Mode != PlayerMode.Dead && !knocked && now < hitUntil);

            var hitClip = profile != null ? profile.ResolveClip("Hit") : null;

            animator.SetFloat("HitSpeed", hitClip != null && hitDuration > 0 ? hitClip.length / hitDuration : 1);

            var knockbackClip = profile != null ? profile.ResolveClip("Knockback") : null;

            animator.SetFloat("KnockbackSpeed", knockbackClip != null && knockbackDuration > 0 ? knockbackClip.length / knockbackDuration : 1);
            animator.SetBool("ActionRunning", action != 0);

            var clip = ResolveClip(StateName());

            animator.SetFloat("ActionSpeed", clip != null && duration > 0 ? clip.length / duration : 1);
        }

        bool running = false;
        if (animator != null && animator.runtimeAnimatorController != null && profile != null)
        {
            var state = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
            running = moving && actor.Mode != PlayerMode.Dead && action == 0 && now >= hitUntil && now >= knockbackUntil &&
                (state.IsName("Run") || state.IsName("CombatRun"));
        }
        UpdateRunEffect(running);
        foreach (var weapon in weapons) weapon.Apply(actor.Mode == PlayerMode.Combat, running);

        if (action != 0 && kind == ActionKind.Attack && skillDefinition != null && !(skillDefinition is BuffSkill))
        {
            float scale = skillDefinition.AuthoredTiming ? duration / skillDefinition.AttackDuration : 1;
            if (!castPlayed && now - start >= skillDefinition.CastEffectTime * scale)
            {
                castPlayed = true;
                if (now < start + duration && actor.Mode != PlayerMode.Dead)
                    castVisual = SpawnEffect(skillDefinition.CastEffect, followCaster: true, offset: skillDefinition.CastEffectOffset, rotation: skillDefinition.CastEffectRotation, scale: skillDefinition.CastEffectScale);
            }
        }
        if (action != 0 && kind == ActionKind.Attack && !(skillDefinition is BuffSkill) && !swing && now - start >= SwingDelay())
        {
            swing = true;

            if (skillDefinition != null && skillDefinition.SwingEffect != null)
            {
                SpawnEffect(skillDefinition.SwingEffect, skillDefinition.SwingOrigin == SkillEffectOrigin.Target ? skillEffectCenter : (Vector3?)actor.transform.position, offset: skillDefinition.SwingEffectOffset, rotation: skillDefinition.SwingEffectRotation, scale: skillDefinition.SwingEffectScale);
            }
            else
            {
                SpawnEffect(profile != null ? profile.SwingEffect : null, offset: profile != null ? profile.SwingEffectOffset : Vector3.zero, rotation: profile != null ? profile.SwingEffectRotation : Vector3.zero, scale: profile != null ? profile.SwingEffectScale : Vector3.one);
            }
        }
    }

    private float SwingDelay()
    {
        if (skillDefinition != null)
            return skillDefinition.EffectDelay * (skillDefinition.AuthoredTiming ? duration / skillDefinition.AttackDuration : 1);
        if (profile == null) return .2f;
        // Profile cues use the source animation timeline, just like the entity preview.
        // The server can shorten/lengthen that animation's actual execution time.
        var clip = ResolveClip(StateName());
        return clip != null && clip.length > 0 && duration > 0 ? profile.SwingCue * duration / clip.length : profile.SwingCue;
    }

    private void UpdateRunEffect(bool running)
    {
        if (running && runVisual == null && profile.RunEffect != null)
        {
            runVisual = Object.Instantiate(profile.RunEffect, actor.transform, false);
            runVisual.transform.localPosition = profile.RunEffectOffset;
            runVisual.transform.localScale = Vector3.Scale(profile.RunEffect.transform.localScale, profile.RunEffectScale);
            runParticles = runVisual.GetComponentsInChildren<ParticleSystem>(true);
            foreach (var ps in runParticles)
            {
                var main = ps.main;
                main.loop = true;
                main.stopAction = ParticleSystemStopAction.None;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }
        if (runVisual == null || running == runEmitting) return;
        runEmitting = running;
        foreach (var ps in runParticles)
            if (running) ps.Play(false); else ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
    }

    private int Slot()
    {
        return kind == ActionKind.Attack ? Mathf.Clamp(skillDefinition != null ? skillDefinition.AnimationSlot : skill, 1, 5) : kind == ActionKind.Craft ? 7
                                                                                               : 6;
    }

    private string StateName()
    {
        int slot = Slot();
        return slot <= 5 ? SkillDefinition.AnimationState(slot) : slot == 7 ? "Craft" : "Gather";
    }

    private void ClearCastEffect()
    {
        if (castVisual == null) return;
        castVisual.SetActive(false);
        Object.Destroy(castVisual);
        castVisual = null;
    }

    private void ClearBuffEffects()
    {
        foreach (var entry in buffVisuals) RemoveBuffVisual(entry.Value.Visual);
        buffVisuals.Clear();
    }

    private static void RemoveBuffVisual(GameObject visual)
    {
        if (visual == null) return;
        visual.SetActive(false);
        Object.Destroy(visual);
    }

    private GameObject SpawnEffect(GameObject prefab, Vector3? at = null, bool followCaster = false, Vector3 offset = default, Vector3 rotation = default, Vector3? scale = null, bool loop = false)
    {
        if (prefab == null)
        {
            return null;
        }

        var instance = followCaster ? Object.Instantiate(prefab, actor.transform, false)
            : Object.Instantiate(prefab, (at ?? actor.transform.position + (profile != null ? profile.EffectOffset : Vector3.up)) + actor.transform.TransformDirection(offset), actor.transform.rotation * Quaternion.Euler(rotation));
        instance.transform.localScale = Vector3.Scale(prefab.transform.localScale, scale ?? Vector3.one);
        if (followCaster)
        {
            instance.transform.localPosition = (profile != null ? profile.EffectOffset : Vector3.up) + offset;
            instance.transform.localRotation = Quaternion.Euler(rotation);
            foreach (var ps in instance.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = ps.main;
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                if (!loop) continue;
                ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                main.loop = true;
                main.stopAction = ParticleSystemStopAction.None;
                if (ps.gameObject.activeInHierarchy) ps.Play(false);
            }
        }

        if (!followCaster) Object.Destroy(instance, 3);
        return instance;
    }
}
}
