using System;
using System.Collections.Generic;
using UnityEngine;

public class Unit : MonoBehaviour
{
    /// <summary>单位生成事件（静态），在 Start 中触发。外部系统可订阅以感知新单位加入。</summary>
    public static event Action<Unit> OnUnitSpawn;

    public UnitStateMachine stateMachine { get; private set; }
    public Animator anim { get; private set; }

    public UnitIdleState idleState;
    public UnitMoveState moveState;
    public UnitChantState chantState;
    public UnitReadyToAttackState readyToAttackState;
    public UnitCastMagicMissileState castMagicMissileState;
    public UnitCastFireBallState castFireBallState;
    public UnitCastFakeHealthState castFakeHealthState;
    public UnitCastGroupHealingState castGroupHealingState;
    public UnitCastStoneShieldState castStoneShieldState;
    public UnitCastPoisonBallState castPoisonBallState;
    public UnitCastFrostRainState castFrostRainState;
    public UnitCastAdrenalineState castAdrenalineState;
    public UnitSpinSlashState spinSlashState;
    public UnitSwordSlashState swordSlashState;
    public UnitJumpStunState jumpStunState;
    public UnitHurtState hurtState;
    public UnitDeadState deadState;

    /// <summary>是否被当前玩家选中。只有选中的单位才能接收移动指令。</summary>
    public bool isSelected;
    [SerializeField] private bool isEnemy;

    /// <summary>
    /// 单位的稳定唯一标识，用于存档系统按单位关联背包/装备数据。
    /// 在编辑器中通过 OnValidate 自动生成一次并写入场景，之后保持不变，
    /// 确保跨会话（关闭/重开游戏）读档时能把存档数据匹配回同一个单位。
    /// </summary>
    [SerializeField] private string unitId;

    /// <summary>单位的稳定唯一标识（存档系统用）。为空时返回场景对象名兜底。</summary>
    public string UnitId
    {
        get { return string.IsNullOrEmpty(unitId) ? name : unitId; }
    }

#if UNITY_EDITOR
    /// <summary>
    /// 编辑器下自动为单位生成一次稳定 GUID，避免手动填写。
    ///
    /// 关键点：单位是同一个 Unit.prefab 的多个实例。若直接把 GUID 存到 prefab 资产上，
    /// 所有实例会继承同一个 id，导致存档 key 冲突（多个角色的背包互相覆盖）。
    /// 因此这里：
    /// 1. prefab 资产本身不持有 id（清空），防止被实例继承；
    /// 2. 每个场景实例若 id 为空、或与所属 prefab 的 id 相同（即继承而来），则重新生成唯一 id。
    /// </summary>
    private void OnValidate()
    {
        // prefab 资产（含 Prefab 编辑模式）本身不应持有实例 id
        if (UnityEditor.PrefabUtility.IsPartOfPrefabAsset(this))
        {
            if (!string.IsNullOrEmpty(unitId))
            {
                unitId = "";
                UnityEditor.EditorUtility.SetDirty(this);
            }
            return;
        }

        bool needNew = string.IsNullOrEmpty(unitId);

        // 场景实例：若 id 与所属 prefab 资产的 id 相同，说明是继承而来（非本实例独有），需重新生成
        if (!needNew)
        {
            Unit prefabSource = UnityEditor.PrefabUtility.GetCorrespondingObjectFromSource(this);
            if (prefabSource != null && prefabSource.unitId == unitId)
            {
                needNew = true;
            }
        }

        if (needNew)
        {
            unitId = System.Guid.NewGuid().ToString();
            UnityEditor.EditorUtility.SetDirty(this);
        }
    }
#endif

    [Header("移动")]
    public float moveSpeed = 5f;

    /// <summary>A* 寻路引擎（每个单位独立持有，避免并发冲突）</summary>
    [HideInInspector]
    public HexPathfinding pathfinding;

    /// <summary>当前所在的六边形网格坐标</summary>
    [HideInInspector]
    public HexCoordinates currentGridPos;

    /// <summary>寻路结果路径（坐标列表，从起点到终点）</summary>
    [HideInInspector]
    public List<HexCoordinates> currentPath;

    /// <summary>当前路径点索引（正在移向 path[pathIndex]）</summary>
    [HideInInspector]
    public int pathIndex;

    /// <summary>当前移动目标世界位置（路径中当前节点的世界中心）</summary>
    [HideInInspector]
    public Vector3 targetPosition;

    /// <summary>待施放的技能（点击技能图标时设置，供 ChantState / CastState 使用）</summary>
    [HideInInspector]
    public Skill pendingSkill;

    /// <summary>施法目标位置（ChantState 确定目标后存储，CastState 在动画帧中使用）</summary>
    [HideInInspector]
    public Vector3 pendingCastPosition;

    /// <summary>近战技能的目标单位（IdleState 索敌后存储，SwordSlashState 中使用）</summary>
    [HideInInspector]
    public Unit pendingSkillTarget;

    /// <summary>移动完成后要切换到的状态（非 null 时 MoveState 优先切换到此状态而非默认的 IdleState）</summary>
    [HideInInspector]
    public UnitState postMoveState;

    /// <summary>行动点组件引用（回合制下管理 AP 和移动距离）</summary>
    public UnitActionPoints actionPoints { get; private set; }

    /// <summary>移动完成回调（路径走完后触发，由 MoveState 调用，一次性）</summary>
    [HideInInspector]
    public System.Action onMoveComplete;

    /// <summary>
    /// 六边形步进移动事件。单位到达一个路径点、即将移向下一个时触发。
    /// 参数：移动单位、离开的格坐标、即将进入的格坐标。
    /// 被动技能（如借机攻击）订阅此事件以检测敌人离开近战范围。
    /// </summary>
    public event System.Action<Unit, HexCoordinates, HexCoordinates> OnHexStepMoved;

    /// <summary>借机攻击标志：为 true 时 SwordSlashState 跳过 UseSkill（不耗 AP/冷却）</summary>
    [HideInInspector]
    public bool isOpportunityAttack;

    /// <summary>移动被中断（借机攻击等）：IdleState 跳过 CheckAutoEndTurn</summary>
    [HideInInspector]
    public bool isMovementInterrupted;

    /// <summary>移动中断前的路径快照（用于 OA 结束后恢复）</summary>
    [HideInInspector]
    public List<HexCoordinates> savedPath;

    /// <summary>移动中断前的路径索引快照</summary>
    [HideInInspector]
    public int savedPathIndex;

    /// <summary>
    /// 触发 OnHexStepMoved 事件（仅 Unit 内部或友元类调用）。
    /// 事件为类内 event，外部只能 +=/-=；此方法提供类外触发入口。
    /// </summary>
    public void InvokeOnHexStepMoved(HexCoordinates _from, HexCoordinates _to)
    {
        OnHexStepMoved?.Invoke(this, _from, _to);
    }

    /// <summary>
    /// 保存当前移动状态（路径 + 索引），用于 OA 中断后恢复。
    /// </summary>
    public void SaveMovementState()
    {
        if (currentPath != null)
        {
            savedPath = new List<HexCoordinates>(currentPath);
            savedPathIndex = pathIndex;
        }
    }

    /// <summary>
    /// 从中断处恢复移动。将保存的路径写回并重新计算目标位置，然后切换到 MoveState。
    /// 若单位已死亡则丢弃路径，不恢复移动。
    /// </summary>
    public void ResumeMovement()
    {
        // 死亡单位不恢复移动
        UnitStats stats = GetComponent<UnitStats>();
        if (stats != null && stats.GetWhetherUnitDead())
        {
            isMovementInterrupted = false;
            savedPath = null;
            return;
        }

        if (savedPath == null || savedPathIndex >= savedPath.Count)
        {
            return;
        }

        isMovementInterrupted = false;
        currentPath = savedPath;
        pathIndex = savedPathIndex;

        HexCell waypoint = HexGridManager.Instance != null
            ? HexGridManager.Instance.GetCell(savedPath[savedPathIndex])
            : null;
        if (waypoint != null)
        {
            targetPosition = waypoint.worldCenter;
        }

        savedPath = null;
        stateMachine.ChangeState(moveState);
    }

    /// <summary>是否处于战斗状态（被敌人探测到时置为 true）</summary>
    public bool isInCombat { get; set; }

    [Header("选中视觉")]
    [SerializeField] private GameObject unitSelectedUI;

    /// <summary>选中状态视觉 UI（公开只读，供 UnitSelectedSystem 切换）</summary>
    public GameObject UnitSelectedUI
    {
        get { return unitSelectedUI; }
    }

    [Header("UI 头像")]
    [SerializeField] private Sprite avatar;

    /// <summary>角色头像（公开只读，供背包/选中 UI 使用）</summary>
    public Sprite Avatar
    {
        get { return avatar; }
    }

    /// <summary>角色手中的武器</summary>
    public GameObject weaponPrefab;

    /// <summary>边缘发光控制器（需挂载 UnitRimGlow 组件，可为 null）</summary>
    [HideInInspector]
    public UnitRimGlow unitRimGlow;

    private void Awake()
    {
        if (weaponPrefab != null)
        {
            weaponPrefab.SetActive(false);
        }
        anim = GetComponentInChildren<Animator>();
        stateMachine = new UnitStateMachine();
        pathfinding = new HexPathfinding();
        actionPoints = GetComponent<UnitActionPoints>();
        unitRimGlow = GetComponent<UnitRimGlow>();

        idleState = new UnitIdleState(this, stateMachine, "Idle");
        moveState = new UnitMoveState(this, stateMachine, "Move");
        chantState = new UnitChantState(this, stateMachine, "Chant");
        readyToAttackState = new UnitReadyToAttackState(this, stateMachine, "ReadyToAttack");

        castMagicMissileState = new UnitCastMagicMissileState(this, stateMachine, "CastMagicMissile");
        castFireBallState = new UnitCastFireBallState(this, stateMachine, "CastFireBall");
        castFakeHealthState = new UnitCastFakeHealthState(this, stateMachine, "CastFakeHealth");
        castGroupHealingState = new UnitCastGroupHealingState(this, stateMachine, "CastGroupHealing");
        castStoneShieldState = new UnitCastStoneShieldState(this, stateMachine, "CastStoneShield");
        castPoisonBallState = new UnitCastPoisonBallState(this, stateMachine, "CastPoisonBall");
        castAdrenalineState = new UnitCastAdrenalineState(this, stateMachine, "CastAdrenaline");
        castFrostRainState = new UnitCastFrostRainState(this, stateMachine, "CastFrostRain");
        spinSlashState = new UnitSpinSlashState(this, stateMachine, "SpinSlash");
        swordSlashState = new UnitSwordSlashState(this, stateMachine, "SlashSword");
        jumpStunState = new UnitJumpStunState(this, stateMachine, "JumpStun");
        hurtState = new UnitHurtState(this, stateMachine, "Hurt");
        deadState = new UnitDeadState(this, stateMachine, "Dead");


    }

    private void OnDestroy()
    {
        if (UnitManager.Instance != null)
        {
            UnitManager.Instance.Unregister(this);
        }
    }

    private void Start()
    {
        // 向 UnitManager 注册（放在 Start 中确保 UnitManager.Awake 已执行）
        if (UnitManager.Instance != null)
        {
            UnitManager.Instance.Register(this);
        }

        if (HexGridManager.Instance != null)
        {
            currentGridPos = HexGridManager.Instance.GetGridPosition(transform.position);
            pathfinding.Setup(HexGridManager.Instance);
        }

        stateMachine.Initialize(idleState);

        // 通知外部系统：新单位已就绪
        OnUnitSpawn?.Invoke(this);
    }

    private void Update()
    {
        stateMachine.currentState.Update();
    }

    public bool GetIsEnemy()
    {
        return isEnemy;
    }

    
}
