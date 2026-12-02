using System;

using System.Collections.Generic;

using UnityEngine;

namespace EverWind.Gameplay
{
public sealed class PlayerActionController : MonoBehaviour
{
    public PlayerServerTransmitter Actor;

    public MovementMotor Motor;
    public GameObject TargetIndicatorPrefab;
    GameObject targetIndicator;

    public ServerTransmitter SelectedTarget { get; private set; }
    public string LastResult { get; private set; } = "Idle";

    public bool AutoApproach = true;

    public bool RouteSkillInputToUI;

    public float TargetRadius = 10;

    readonly List<ServerTransmitter> targetCandidates = new List<ServerTransmitter>();
    readonly List<int> hpTargets = new List<int>(PlayEvents.EnemyHpCapacity);
    bool observedCombat;

    void OnEnable()
    {
        PlayEvents.UINearbyEnemiesRequested += ScanEnemies;
        Canvas.willRenderCanvases += PublishEnemyPositions;
    }
    void ScanEnemies()
    {
        if (Actor != null && Actor.IsLocal && Actor.Transport != null && Actor.Transport.Ready && Actor.Hp > 0 && Actor.State.Current.Mode == PlayerMode.Combat) RefreshTargets();
    }
    void ClearEnemyTargets()
    {
        targetCandidates.Clear();
        SelectTarget(null);
        if (targetIndicator != null) targetIndicator.SetActive(false);
        hpTargets.Clear();
        PlayEvents.EvUIEnemyTargets(Array.Empty<UIEnemyData>());
    }
    public UIEnemyData[] EnemyValues()
    {
        var enemies = new List<UIEnemyData>(); var camera = Camera.main;
        foreach (int id in hpTargets)
            if (Actor.Registry.TryGet(id, out var entity) && entity is MonsterServerTransmitter monster && monster.Hp > 0 && monster.gameObject.activeInHierarchy)
                enemies.Add(new UIEnemyData { Id = id, Hp = monster.Hp, MaxHp = monster.MaxHp, Position = monster.transform.position, ScreenPosition = camera != null ? camera.WorldToScreenPoint(monster.transform.position + Vector3.up * 2.3f) : new Vector3(0, 0, -1) });
        return enemies.ToArray();
    }
    void PublishEnemyPositions()
    {
        if (Actor == null || Actor.Transport == null || !Actor.Transport.Ready)
        {
            if (hpTargets.Count > 0) ClearEnemyTargets();
            return;
        }
        var camera = Camera.main;
        for (int i = hpTargets.Count - 1; i >= 0; --i)
        {
            int id = hpTargets[i];
            bool alive = Actor.Registry.TryGet(id, out var entity) && entity is MonsterServerTransmitter monster && monster.Hp > 0 && monster.gameObject.activeInHierarchy;
            PlayEvents.EvUIEnemyPosition(new UIEnemyPosition { Id = id, Removed = !alive, ScreenPosition = alive && camera != null ? camera.WorldToScreenPoint(entity.transform.position + Vector3.up * 2.3f) : new Vector3(0, 0, -1) });
            if (!alive) hpTargets.RemoveAt(i);
        }
    }
    public void SelectTarget(ServerTransmitter target)
    {
        SelectedTarget = target;
    }

    void LateUpdate()
    {
        var monster = SelectedTarget as MonsterServerTransmitter;
        bool visible = Actor != null && Actor.Transport != null && Actor.Transport.Ready &&
                       Actor.Hp > 0 && monster != null && monster.Hp > 0 && monster.gameObject.activeInHierarchy;
        if (!visible)
        {
            if (targetIndicator != null) targetIndicator.SetActive(false);
            return;
        }
        if (targetIndicator == null)
        {
            if (TargetIndicatorPrefab == null) return;
            targetIndicator = Instantiate(TargetIndicatorPrefab);
        }
        // 발밑에 붙여 보간 이동도 함께 따라가며, 지면 겹침만 조금 띄운다.
        targetIndicator.transform.SetParent(monster.transform, false);
        targetIndicator.transform.localPosition = Vector3.up * .05f;
        targetIndicator.transform.rotation = Quaternion.identity;
        float diameter = Mathf.Max(1.2f, monster.Radius * 2 + .4f);
        targetIndicator.transform.localScale = Vector3.one * diameter;
        targetIndicator.SetActive(true);
    }

    PlayerAction current;

    AttackAction pendingAttack;

    MoveAction manual;

    ulong generation;

    int intentTarget, intentSkill;

    RequestKind intentKind;

    bool hasIntent, waiting, cancelPending;

    ulong pendingActionRequest;

    readonly HashSet<ulong> abandonedRequests = new HashSet<ulong>();

    Action afterCancel;

    float requestAge;

    Vector3 lastInput;

    void Awake()
    {
        manual = new MoveAction(GetComponent<MovementMotor>());
    }

    void Update()
    {
        if (Actor == null || !Actor.IsLocal || !Actor.Transport.Ready || Actor.Registry.Progression.CharacterClass == 0)
        {
            return;
        }

        requestAge += Time.unscaledDeltaTime;

        bool combat = Actor.State.Current.Mode == PlayerMode.Combat;
        if (combat != observedCombat)
        {
            observedCombat = combat;
            if (combat) RefreshTargets();
            else ClearEnemyTargets();
        }

        if (requestAge > 6 && waiting)
        {
            waiting = false;

            LastResult = "Request timed out";

            AbandonIntent();
        }

        if (Actor.State.Current.Mode == PlayerMode.Dead)
        {
            ClearIntent();

            StopCurrent();

            return;
        }
        // 같은 프레임의 도착 처리보다 직접 입력을 우선한다.
        bool acceptInput = !InputManager.IsTyping;

        Vector3 direction = acceptInput ? InputManager.Current.ReadMovement() : Vector3.zero;

        // 완료 연출은 실제 이동이나 서버 행동 승인까지 입력을 기다리게 하지 않는다.
        if (acceptInput && (direction.sqrMagnitude > .01f || InputManager.Current.AnyKeyDownExcludeMouse() ||
            (!InputManager.IsPointerOverUI && InputManager.Current.GetEnterCombatDown())))
        {
            Actor.Presentation?.InterruptSuccess();
        }

        if (direction.sqrMagnitude > .01f)
        {
            if (!(current is KnockbackAction))
            {
                if (hasIntent)
                {
                    AbandonIntent();
                }

                if (Actor.ActionId != 0)
                {
                    if (!cancelPending)
                    {
                        CancelServer(null);
                    }
                }
                else if (Actor.State.Current.Allows(ActionKind.None))
                {
                    if (current != manual)
                    {
                        StopCurrent();

                        current = manual;

                        manual.Begin(++generation);
                    }

                    manual.Direction = direction;
                }
            }
        }
        else if (current == manual)
        {
            StopCurrent();
        }

        lastInput = direction;

        if (acceptInput && Input.GetKeyDown(KeyCode.Escape) && InputManager.Current.UIEscapeConsumedFrame != Time.frameCount)
        {
            Interrupt();
        }
        // 좌클릭은 기존처럼 전투를 시작하며 오브젝트를 직접 선택하지 않는다.
        if (acceptInput && !InputManager.IsPointerOverUI && InputManager.Current.GetEnterCombatDown() && Actor.State.Current.Mode == PlayerMode.NonCombat)
            RequestMode(PlayerMode.Combat);
        if (acceptInput && InputManager.Current.GetChangeTargetDown() && Actor.State.Current.Mode == PlayerMode.Combat)
            ChangeTarget();
        int attackKey = InputManager.Current.GetAttackKeyDown();

        if (acceptInput && !RouteSkillInputToUI)
        {
            for (int i = 1; i <= 5; i++)
                if (attackKey == i)
                {
                    if (Actor.Registry.Catalog.HasSkill(i))
                    {
                        RequestAttack(Actor.Registry.Progression.SkillId(i));
                    }
                }
        }

        if (acceptInput && InputManager.Current.GetInteractDown())
            RequestGather();
        if (acceptInput && Input.GetKeyDown(KeyCode.R))
            RequestMode(Actor.State.Current.Mode == PlayerMode.Combat ? PlayerMode.NonCombat : PlayerMode.Combat);
        var executing = current;

        if (executing == null)
        {
            return;
        }

        ulong id = executing.ExecutionId;

        executing.Tick(Time.unscaledDeltaTime);

        if (current != executing || id != executing.ExecutionId || executing.Result == ActionResult.Running)
        {
            return;
        }

        current = null;

        Motor.Forced = false;

        LastResult = executing.Result.ToString();

        if (executing.Result == ActionResult.ReachedTarget && hasIntent)
        {
            TryIntent();
        }
        else if (executing is ApproachTargetAction)
            ClearIntent();
    }

    public void SelectNearest()
    {
        RefreshTargets();

        SelectTarget(targetCandidates.Count > 0 ? targetCandidates[0] : null);

        FaceSelectedTarget();
    }

    public IReadOnlyList<ServerTransmitter> RefreshTargets()
    {
        targetCandidates.Clear();

        foreach (var target in Actor.Registry.Entities)
        {
            if (IsAvailableMonster(target))
            {
                targetCandidates.Add(target);
            }
        }

        targetCandidates.Sort((a, b) =>
        {
            int order = (a.transform.position - transform.position) .sqrMagnitude.CompareTo( (b.transform.position - transform.position).sqrMagnitude);

            return order != 0 ? order : a.EntityId.CompareTo(b.EntityId);

        });

        hpTargets.Clear();
        if (Actor.State.Current.Mode == PlayerMode.Combat)
            for (int i = 0; i < targetCandidates.Count && i < PlayEvents.EnemyHpCapacity; ++i) hpTargets.Add(targetCandidates[i].EntityId);
        PlayEvents.EvUIEnemyTargets(EnemyValues());
        return targetCandidates;
    }

    bool IsAvailableMonster(ServerTransmitter target) =>
        target is MonsterServerTransmitter monster && monster.Hp > 0 && monster.gameObject.activeInHierarchy &&
        (target.transform.position - transform.position).sqrMagnitude <= TargetRadius *TargetRadius;
    public void ChangeTarget()
    {
        RefreshTargets();

        int index = targetCandidates.IndexOf(SelectedTarget);

        SelectTarget(targetCandidates.Count > 0 ? targetCandidates[(index + 1) % targetCandidates.Count] : null);

        FaceSelectedTarget();

        if (hasIntent && intentKind == RequestKind.Attack && current is ApproachTargetAction)
        {
            if (SelectedTarget != null)
            {
                BeginIntent(RequestKind.Attack, SelectedTarget.EntityId, intentSkill);
            }
            else
                Interrupt();
        }
    }

    void FaceSelectedTarget()
    {
        if (SelectedTarget == null || Actor.ActionId != 0)
        {
            return;
        }

        var direction = SelectedTarget.transform.position - transform.position;

        direction.y = 0;

        if (direction.sqrMagnitude > .0001f)
        {
            transform.rotation = Quaternion.LookRotation(direction);
        }
    }

    public void RequestAttack(int skill)
    {
        Actor.Presentation?.InterruptSuccess();
        if (!Actor.Registry.Progression.CanUseSkill(skill))
        {
            LastResult = ResultCode.UnlearnedSkill.ToString();
            return;
        }

        var definition = Actor.Registry.Catalog.Skill(skill);
        if (definition == null || !definition.CanExecute)
        {
            LastResult = "Skill is not implemented";
            return;
        }

        if (definition is BuffSkill)
        {
            BeginIntent(RequestKind.Attack, 0, skill);
            return;
        }

        // RO 생성 위치와 무관하게 모든 공격은 사거리 확인용 대상을 가진다.
        if (!IsAvailableMonster(SelectedTarget))
        {
            SelectNearest();
        }

        if (SelectedTarget == null)
        {
            return;
        }

        BeginIntent(RequestKind.Attack, SelectedTarget.EntityId, skill);
    }

    public void RequestGather()
    {
        Actor.Presentation?.InterruptSuccess();
        if (SelectedTarget == null || SelectedTarget.Kind != EntityKind.Resource)
        {
            ServerTransmitter nearest = null;

            float best = TargetRadius * TargetRadius;

            foreach (var target in Actor.Registry.Entities)
            {
                if (!(target is ResourceServerTransmitter resource) || resource.Stock <= 0)
                {
                    continue;
                }

                float distance = (target.transform.position - transform.position).sqrMagnitude;

                if (distance < best)
                {
                    nearest = target;

                    best = distance;
                }
            }

            if (nearest != null)
            {
                BeginIntent(RequestKind.Gather, nearest.EntityId, 0);
            }
            else
                LastResult = "No nearby resource";
            return;
        }

        BeginIntent(RequestKind.Gather, SelectedTarget.EntityId, 0);
    }

    public void RequestCraft(int recipe)
    {
        Actor.Presentation?.InterruptSuccess();
        BeginIntent(RequestKind.Craft, 0, recipe);
    }

    void BeginIntent(RequestKind kind, int target, int definition)
    {
        if (current is KnockbackAction || Actor.State.Current.Mode == PlayerMode.Dead)
        {
            return;
        }

        if (waiting || abandonedRequests.Count != 0)
        {
            LastResult = "Waiting for authoritative action";

            return;
        }

        if (Actor.ActionId != 0)
        {
            CancelServer(() => BeginIntent(kind, target, definition));

            return;
        }

        StopCurrent();

        ClearIntent();

        intentKind = kind;

        intentTarget = target;

        intentSkill = definition;

        hasIntent = true;

        if (kind == RequestKind.Attack && Actor.State.Current.Mode == PlayerMode.NonCombat)
        {
            ulong token = generation;

            waiting = true;

            requestAge = 0;

            Actor.Send(new Request { Kind = RequestKind.Mode, Definition = (int)PlayerMode.Combat }, m =>
            {
                if (this == null || token != generation)
                {
                    return;

                }
                waiting = false;

                if (m.Error == ResultCode.None)
                {
                    TryIntent();

                }
                else Fail(m);

            });
        }
        else
            TryIntent();
    }

    void TryIntent()
    {
        if (!hasIntent)
        {
            return;
        }

        ActionKind type = intentKind == RequestKind.Attack   ? ActionKind.Attack
                          : intentKind == RequestKind.Gather ? ActionKind.Gather
                                                             : ActionKind.Craft;
        if (!Actor.State.Current.Allows(type))
        {
            LastResult = "Blocked by " + Actor.State.Current.Mode;

            ClearIntent();

            return;
        }

        ServerTransmitter target = null;

        if (intentTarget != 0 && !Actor.Registry.TryGet(intentTarget, out target))
        {
            ClearIntent();

            return;
        }

        float reach = intentKind == RequestKind.Attack ? Actor.Registry.SkillReach(intentSkill) : 1.2f;
        if (intentKind == RequestKind.Attack && !(Actor.Registry.Catalog.Skill(intentSkill) is BuffSkill) && !IsAvailableMonster(target))
        {
            LastResult = ActionResult.TargetLost.ToString();
            ClearIntent();
            return;
        }

        if (target != null)
        {
            float range = Motor.Radius + target.Radius + reach;

            var d = target.transform.position - transform.position;

            d.y = 0;

            if (d.sqrMagnitude > range * range)
            {
                if (!AutoApproach)
                {
                    LastResult = "OutOfRange";

                    ClearIntent();

                    return;
                }

                StopCurrent();

                current = new ApproachTargetAction(Motor, target, Mathf.Max(0, reach - .08f));

                current.Begin(++generation);

                return;
            }
        }

        Motor.FlushPending();

        ulong token = generation;

        waiting = true;

        requestAge = 0;

        Action<ServerMessage> cb = m =>
        {
            if (m.Error != ResultCode.None && m.Error != ResultCode.Expired)
            {
                abandonedRequests.Remove(m.RequestId);
            }

            if (this == null || token != generation)
            {
                return;
            }

            waiting = false;

            if (m.Error != ResultCode.None)
            {
                Fail(m);
            }
            else
            {
                LastResult = "Approved; awaiting action event";

                hasIntent = false;
            }
        };

        if (intentKind == RequestKind.Attack)
        {
            var attack = new AttackAction(Actor, target, intentSkill, reach);
            pendingAttack = attack;
            var result = attack.TryRequest(cb);

            pendingActionRequest = attack.RequestId;

            if (result != ActionResult.Waiting)
            {
                waiting = false;

                LastResult = result.ToString();

                ClearIntent();
            }
        }
        else if (intentKind == RequestKind.Gather)
            pendingActionRequest = new ObtainAction(Actor, intentTarget).Request(cb);
        else
            pendingActionRequest = new CraftAction(Actor, intentSkill).Request(cb);
    }

    void Fail(ServerMessage m)
    {
        LastResult = m.Error.ToString();

        if (m.Error == ResultCode.Expired)
        {
            AbandonIntent();

            Actor.Transport
                .CloseConnection(); // 시간 초과된 행동의 시작 여부를 추측하지 않고 재접속한다.
        }
        else
            ClearIntent();
    }

    void ClearIntent()
    {
        pendingAttack?.Release();
        pendingAttack = null;
        hasIntent = false;

        waiting = false;

        pendingActionRequest = 0;

        ++generation;
    }

    void AbandonIntent()
    {
        if (pendingActionRequest != 0)
        {
            abandonedRequests.Add(pendingActionRequest);
        }

        ClearIntent();
    }

    public void Interrupt()
    {
        AbandonIntent();

        if (!(current is KnockbackAction))
        {
            StopCurrent();
        }

        if (Actor != null && Actor.ActionId != 0)
        {
            CancelServer(null);
        }
    }

    void StopCurrent()
    {
        current?.Finish(ActionResult.Cancelled);

        current = null;

        if (Motor != null)
        {
            Motor.Forced = false;
        }
    }

    void RequestMode(PlayerMode mode)
    {
        if (Actor.ActionId != 0 || waiting)
        {
            return;
        }

        Actor.Send(new Request { Kind = RequestKind.Mode, Definition = (int)mode }, m =>
        {
            if (m.Error != ResultCode.None)
            {
                LastResult = m.Error.ToString();

            }
        });
    }

    void CancelServer(Action next)
    {
        if (cancelPending)
        {
            return;
        }

        ClearIntent();

        StopCurrent();

        cancelPending = true;

        afterCancel = next;

        ulong token = generation;

        Actor.Send(new Request { Kind = RequestKind.Cancel, ActionId = Actor.ActionId }, m =>
        {
            if (this == null)
            {
                return;

            }
            cancelPending = false;

            if (token != generation)
            {
                afterCancel = null;

                return;

            }
            var continuation = afterCancel;

            afterCancel = null;

            if (m.Error == ResultCode.None)
            {
                continuation?.Invoke();

            }
            else LastResult = m.Error.ToString();

        });
    }

    public void Handle(ServerMessage m)
    {
        if (m.Kind == EventKind.ActionStarted)
        {
            var requested = pendingAttack != null && pendingAttack.RequestId == m.RequestId ? pendingAttack : null;
            if (requested != null) pendingAttack = null;
            StopCurrent();

            ClearIntent();

            LastResult = "Action " + m.ActionId + ": " + (ActionKind)m.Code;

            if ((ActionKind)m.Code == ActionKind.Attack)
            {
                Actor.Registry.TryGet(m.Target, out var target);
                current = requested ?? new AttackAction(Actor, target, m.Definition, Actor.Registry.SkillReach(m.Definition));
            }
            else if ((ActionKind)m.Code == ActionKind.Gather)
                current = new ObtainAction(Actor, m.Target);
            else if ((ActionKind)m.Code == ActionKind.Craft)
                current = new CraftAction(Actor, m.Definition);
            if (current != null)
            {
                current.Begin(generation);

                current.AttachServerAction(m.ActionId);
                if (current is AttackAction attack) attack.StartServerAction(m);
            }

            if (abandonedRequests.Remove(m.RequestId))
            {
                CancelServer(null);
            }
        }

        if (m.Kind == EventKind.State && current is KnockbackAction && ((m.Flags & (ushort)HitReaction.Knockback) == 0 || m.Mode == PlayerMode.Dead))
        {
            current.Finish(ActionResult.Completed);

            current = null;

            Motor.Forced = false;
        }

        if (m.Kind == EventKind.Hit && (m.Flags & (ushort)HitReaction.Knockback) != 0)
        {
            ClearIntent();

            StopCurrent();

            waiting = false;

            current = new KnockbackAction(Motor, m.Velocity, Mathf.Max(0, (float)(m.ServerTime + m.Duration - Actor.Transport.EstimatedServerTime)));

            current.Begin(++generation);

            Motor.Forced = true;
        }

        if (m.Mode == PlayerMode.Dead && (m.Kind == EventKind.State || m.Kind == EventKind.Hit))
        {
            ClearIntent();

            StopCurrent();

            waiting = false;
        }

        if (m.Kind == EventKind.ActionEnded || m.Kind == EventKind.ActionCancelled)
        {
            if (current != null && current.ServerActionId == m.ActionId)
            {
                current.Finish(m.Kind == EventKind.ActionEnded ? ActionResult.Completed : ActionResult.Cancelled);

                current = null;
            }

            LastResult = m.Kind.ToString();
        }
    }

    void OnDisable()
    {
        PlayEvents.UINearbyEnemiesRequested -= ScanEnemies;
        Canvas.willRenderCanvases -= PublishEnemyPositions;
        ClearEnemyTargets();
        observedCombat = false;
        if (targetIndicator != null) Destroy(targetIndicator);
        targetIndicator = null;
        ClearIntent();

        StopCurrent();

        afterCancel = null;
    }
}
}
