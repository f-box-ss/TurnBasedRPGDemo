using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// 近战/方向技能索敌状态：点击技能图标后进入本状态。
/// 显示技能施法范围，根据技能类型提供两种交互模式：
/// - 近战技能（SwordSlash）：左键点击敌方单位/可破坏物进行索敌，自动寻路到相邻格
/// - 方向技能（JumpStun）：鼠标悬停显示矩形预览，左键点击任意网格执行技能
/// 右键取消索敌，回到 IdleState。
/// </summary>
public class UnitReadyToAttackState : UnitState
{
    /// <summary>方向技能预览高亮格子列表，用于鼠标移动时还原</summary>
    private List<HexCell> directionalPreviewCells = new List<HexCell>();

    /// <summary>上一帧方向技能预览的悬停格，避免同格重复刷新</summary>
    private HexCell lastDirectionalHoverCell;

    public UnitReadyToAttackState(Unit unit, UnitStateMachine stateMachine, string animBoolName)
        : base(unit, stateMachine, animBoolName) { }

    public override void Enter()
    {
        base.Enter();

        // 显示武器（敌人也显示，方便观察攻击动作）
        if (unit.weaponPrefab != null)
        {
            unit.weaponPrefab.SetActive(true);
        }

        // 方向技能（JumpStun）：不显示圆形施法范围，改为每帧跟随鼠标的矩形预览
        if (unit.pendingSkill is Skill_JumpStun)
        {
            return;
        }

        // 敌人 AI 不需要显示施法范围视觉效果（玩家不需要看到敌人的施法预览）
        if (unit.GetIsEnemy())
        {
            return;
        }

        // 近战技能：显示圆形施法范围高亮
        if (unit.pendingSkill != null)
        {
            unit.pendingSkill.ShowCastRange(unit);
        }
    }

    public override void Update()
    {
        base.Update();

        // 敌人 AI：目标已在 EnemyAI 中预设，自动执行无需等待玩家输入
        if (unit.GetIsEnemy())
        {
            ExecuteAIAction();
            return;
        }

        // 角色始终朝向鼠标位置
        FaceMousePosition();

        // 右键取消技能
        if (Input.GetMouseButtonDown(1))
        {
            CancelMeleeSkill();
            return;
        }

        // 方向技能（JumpStun）：鼠标跟随预览 + 网格点击执行
        if (unit.pendingSkill is Skill_JumpStun)
        {
            UpdateDirectionalPreview();
            if (Input.GetMouseButtonDown(0))
            {
                HandleJumpStunClick();
            }
            return;
        }

        // 自中心 AOE 技能（SpinSlash）：点击任意网格执行
        if (unit.pendingSkill is Skill_SpinSlash)
        {
            if (Input.GetMouseButtonDown(0))
            {
                HandleSpinSlashClick();
            }
            return;
        }

        // 近战技能（SwordSlash 等）：点击单位/可破坏物进行索敌
        if (!Input.GetMouseButtonDown(0))
        {
            return;
        }

        // 点击在 UI 上时跳过
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
        {
            return;
        }

        if (HexGridManager.Instance == null)
        {
            return;
        }

        Camera cam = Camera.main;
        if (cam == null)
        {
            return;
        }

        Ray ray = cam.ScreenPointToRay(Input.mousePosition);

        // 检测是否点击到了敌方单位
        if (UnitSelectedSystem.Instance != null &&
            Physics.Raycast(ray, out RaycastHit unitHit, float.MaxValue,
                UnitSelectedSystem.Instance.UnitLayerMask))
        {
            Unit clickedUnit = unitHit.collider.GetComponentInParent<Unit>();
            if (clickedUnit != null)
            {
                HandleMeleeClickOnUnit(clickedUnit);
                return;
            }
        }

        // 未命中单位 → 检测是否点击到了可破坏物
        if (Physics.Raycast(ray, out RaycastHit destructibleHit, float.MaxValue,
                DestructibleDamage.DestructibleMask))
        {
            IndieKit.IDamageable damageable =
                destructibleHit.collider.GetComponentInParent<IndieKit.IDamageable>();
            if (damageable != null)
            {
                HandleMeleeClickOnDestructible(destructibleHit.point);
            }
        }
    }

    public override void Exit()
    {
        base.Exit();

        // 清除方向技能预览
        ClearDirectionalPreview();

        // 清除圆形技能范围高亮
        if (unit.pendingSkill != null)
        {
            unit.pendingSkill.ClearCastRange();
        }

        // 注意：武器不在这里隐藏 —— 如果切到 MoveState 再切 SwordSlashState，
        // 武器需要保持激活状态走过整个移动+斩击流程。
        // 武器在 CancelMeleeSkill（取消）和动画结束回调（施法完成）时隐藏。
    }

    #region 方向技能（JumpStun）

    /// <summary>
    /// 每帧更新方向技能矩形预览：鼠标悬停格改变时，
    /// 清除旧预览并标红新的矩形打击区域。
    /// </summary>
    private void UpdateDirectionalPreview()
    {
        if (unit.pendingSkill == null || HexGridManager.Instance == null)
        {
            ClearDirectionalPreview();
            return;
        }

        Skill_JumpStun jumpStun = unit.pendingSkill as Skill_JumpStun;
        if (jumpStun == null)
        {
            return;
        }

        HexCell hoveredCell = GetCellUnderMouse();

        // 悬停无效 → 清除预览
        if (hoveredCell == null)
        {
            ClearDirectionalPreview();
            return;
        }

        // 计算"有效目标坐标"：
        // 悬停在范围内 → 直接用悬停格
        // 悬停超出范围 → clamp 到施法者→鼠标方向上距离 = SkillCastDistance 的格子
        HexCoordinates effectiveTarget;
        int hoverDist = hoveredCell.Coordinates.DistanceTo(unit.currentGridPos);

        if (hoverDist <= jumpStun.SkillCastDistance)
        {
            effectiveTarget = hoveredCell.Coordinates;
        }
        else
        {
            // 沿施法者→鼠标方向的直线，取第 SkillCastDistance 步作为方向锚点
            List<HexCoordinates> line = HexGridUtility.GetLinePoints(
                unit.currentGridPos, hoveredCell.Coordinates);
            int clampIndex = Mathf.Min(jumpStun.SkillCastDistance, line.Count - 1);
            effectiveTarget = line[clampIndex];
        }

        // 有效目标未变化 → 无需重复刷新
        if (lastDirectionalHoverCell != null
            && lastDirectionalHoverCell.Coordinates == effectiveTarget)
        {
            return;
        }

        // 清除旧预览并刷新
        ClearDirectionalPreview();
        lastDirectionalHoverCell = HexGridManager.Instance.GetCell(effectiveTarget);

        // 计算矩形打击区域并标红（按行分组，展平遍历）
        List<List<HexCoordinates>> beamRows = jumpStun.GetRectangularBeam(unit, effectiveTarget);
        for (int r = 0; r < beamRows.Count; r++)
        {
            for (int c = 0; c < beamRows[r].Count; c++)
            {
                HexCell cell = HexGridManager.Instance.GetCell(beamRows[r][c]);
                if (cell != null)
                {
                    cell.SetOutlineMaterial(HexCell.GetRedOutlineMaterial());
                    // 启用 Outline（默认网格边框已被隐藏）
                    cell.SetOutlineVisible(true);
                    directionalPreviewCells.Add(cell);
                }
            }
        }
    }

    /// <summary>
    /// 清除方向技能矩形预览，还原所有预览格边框材质并隐藏 Outline。
    /// </summary>
    private void ClearDirectionalPreview()
    {
        for (int i = 0; i < directionalPreviewCells.Count; i++)
        {
            HexCell cell = directionalPreviewCells[i];
            if (cell != null)
            {
                cell.ResetOutlineMaterial();
                cell.SetOutlineVisible(false);
            }
        }

        directionalPreviewCells.Clear();
        lastDirectionalHoverCell = null;
    }

    /// <summary>
    /// 处理 JumpStun 左键点击：验证位置合法性后直接进入 JumpStunState 执行技能。
    /// JumpStun 是远程方向技能，不需要移动到目标旁。
    /// </summary>
    private void HandleJumpStunClick()
    {
        if (unit.pendingSkill == null)
        {
            return;
        }

        // 点击在 UI 上时跳过
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
        {
            return;
        }

        if (HexGridManager.Instance == null)
        {
            return;
        }

        Camera cam = Camera.main;
        if (cam == null)
        {
            return;
        }

        Ray ray = cam.ScreenPointToRay(Input.mousePosition);

        if (!Physics.Raycast(ray, out RaycastHit hit, float.MaxValue,
                HexGridManager.Instance.groundLayerMask))
        {
            return;
        }

        HexCell targetCell = HexGridManager.Instance.GetCellAtWorldPosition(
            hit.point);
        if (targetCell == null)
        {
            return;
        }

        // 超出施法距离时，clamp 到最大距离方向上的格子（与预览行为一致）
        Skill_JumpStun jumpStun = unit.pendingSkill as Skill_JumpStun;
        HexCoordinates effectiveCoords;
        int hoverDist = targetCell.Coordinates.DistanceTo(unit.currentGridPos);

        if (hoverDist <= jumpStun.SkillCastDistance)
        {
            effectiveCoords = targetCell.Coordinates;
        }
        else
        {
            List<HexCoordinates> line = HexGridUtility.GetLinePoints(
                unit.currentGridPos, targetCell.Coordinates);
            int clampIndex = Mathf.Min(jumpStun.SkillCastDistance, line.Count - 1);
            effectiveCoords = line[clampIndex];
        }

        HexCell effectiveCell = HexGridManager.Instance.GetCell(effectiveCoords);
        if (effectiveCell == null)
        {
            return;
        }

        // 存储施法目标位置，供 JumpStunState 使用
        unit.pendingCastPosition = effectiveCell.worldCenter;

        // 清除预览
        ClearDirectionalPreview();

        // 直接进入 JumpStunState（方向技能无需移动）
        stateMachine.ChangeState(unit.jumpStunState);
    }

    /// <summary>
    /// 处理 SpinSlash 左键点击：验证点击位置在地面上后直接进入 SpinSlashState。
    /// SpinSlash 是自中心 AOE 技能，点击任意网格即施放，无需特定目标。
    /// </summary>
    private void HandleSpinSlashClick()
    {
        if (unit.pendingSkill == null)
        {
            return;
        }

        // 点击在 UI 上时跳过
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
        {
            return;
        }

        if (HexGridManager.Instance == null)
        {
            return;
        }

        Camera cam = Camera.main;
        if (cam == null)
        {
            return;
        }

        Ray ray = cam.ScreenPointToRay(Input.mousePosition);

        if (!Physics.Raycast(ray, out RaycastHit hit, float.MaxValue,
                HexGridManager.Instance.groundLayerMask))
        {
            return;
        }

        HexCell targetCell = HexGridManager.Instance.GetCellAtWorldPosition(
            hit.point);
        if (targetCell == null)
        {
            return;
        }

        // 存储施法目标位置（供 SpinSlashState 使用，虽然伤害以自身为中心但 state 仍需要 pendingCastPosition）
        unit.pendingCastPosition = targetCell.worldCenter;

        // 清除范围高亮
        if (unit.pendingSkill != null)
        {
            unit.pendingSkill.ClearCastRange();
        }

        // 进入 SpinSlashState
        stateMachine.ChangeState(unit.spinSlashState);
    }

    /// <summary>
    /// 通过地面射线获取鼠标悬停的六边形格子。
    /// 指针在 UI 上或未命中地面时返回 null。
    /// </summary>
    private HexCell GetCellUnderMouse()
    {
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
        {
            return null;
        }

        Camera cam = Camera.main;
        if (cam == null)
        {
            return null;
        }

        if (HexGridManager.Instance == null)
        {
            return null;
        }

        Ray ray = cam.ScreenPointToRay(Input.mousePosition);
        if (!Physics.Raycast(ray, out RaycastHit hit, float.MaxValue,
                HexGridManager.Instance.groundLayerMask))
        {
            return null;
        }

        return HexGridManager.Instance.GetCellAtWorldPosition(
            hit.point);
    }

    #endregion

    #region 敌人 AI 自动执行

    /// <summary>
    /// 敌人 AI 自动执行技能（无需玩家输入）。
    /// 目标单位和施法位置已在 EnemyAI.TakeTurn() 中预设。
    ///
    /// 分支逻辑由 Skill 的虚属性驱动（无需类型检查）：
    /// - RequiresMoveToTarget = true（近战）：移动到目标相邻格后再施放
    /// - RequiresMoveToTarget = false（方向/远程）：直接进入 CastState 施放
    /// </summary>
    private void ExecuteAIAction()
    {
        if (unit.pendingSkill == null)
        {
            Debug.LogWarning($"[AI] {unit.name} ExecuteAIAction: pendingSkill 为 null，跳过");
            return;
        }

        Debug.Log($"[AI] {unit.name} ExecuteAIAction: skill={unit.pendingSkill.GetType().Name}, requiresMove={unit.pendingSkill.RequiresMoveToTarget}, target={unit.pendingSkillTarget?.name}");

        if (unit.pendingSkill.RequiresMoveToTarget)
        {
            // 近战技能：自动索敌 + 移动 + 斩击
            ExecuteAIMeleeSkill();
        }
        else
        {
            // 方向/远程/自中心技能：直接进入对应的 CastState。
            UnitState castState = unit.pendingSkill.GetCastState();
            if (castState != null)
            {
                Debug.Log($"[AI] {unit.name} 进入 CastState: {castState.GetType().Name}");
                stateMachine.ChangeState(castState);
            }
            else
            {
                Debug.LogWarning($"[AI] {unit.name} ExecuteAIAction: GetCastState() 返回 null");
            }
        }
    }

    /// <summary>
    /// 敌人 AI 近战技能自动执行：
    /// 已相邻 → 直接 SwordSlashState；否则寻路到最近相邻格 → MoveState。
    /// 若移动失败（距离不足/无路），自动取消技能回到 IdleState，
    /// 让 EnemyAI 下回合重新评估（不会永远卡在 ReadyToAttackState）。
    /// </summary>
    private void ExecuteAIMeleeSkill()
    {
        Unit targetUnit = unit.pendingSkillTarget;
        if (targetUnit == null)
        {
            Debug.LogWarning($"[AI] {unit.name} ExecuteAIMeleeSkill: pendingSkillTarget 为 null，取消技能");
            CancelAISkill();
            return;
        }

        // 检查目标是否存活
        UnitStats targetStats = targetUnit.GetComponent<UnitStats>();
        if (targetStats != null && targetStats.GetWhetherUnitDead())
        {
            Debug.LogWarning($"[AI] {unit.name} ExecuteAIMeleeSkill: 目标 {targetUnit.name} 已死亡，取消技能");
            CancelAISkill();
            return;
        }

        // 检查是否已在目标相邻格
        bool alreadyAdjacent = unit.currentGridPos == targetUnit.currentGridPos;
        if (!alreadyAdjacent)
        {
            HexCell targetCell = HexGridManager.Instance.GetCell(targetUnit.currentGridPos);
            if (targetCell != null)
            {
                for (int i = 0; i < targetCell.neighbors.Count; i++)
                {
                    if (targetCell.neighbors[i] != null
                        && targetCell.neighbors[i].Coordinates == unit.currentGridPos)
                    {
                        alreadyAdjacent = true;
                        break;
                    }
                }
            }
        }

        if (alreadyAdjacent)
        {
            Debug.Log($"[AI] {unit.name} 已邻接目标 {targetUnit.name}，直接进入 SwordSlashState");
            unit.pendingSkill.ClearCastRange();
            stateMachine.ChangeState(unit.swordSlashState);
            return;
        }

        // 需要移动：找到最近可通行相邻格
        Skill_Common_SwordSlash slashSkill = unit.pendingSkill as Skill_Common_SwordSlash;
        if (slashSkill == null)
        {
            Debug.LogWarning($"[AI] {unit.name} ExecuteAIMeleeSkill: pendingSkill 不是 SwordSlash，取消技能");
            CancelAISkill();
            return;
        }

        HexCell destinationCell = slashSkill.FindNearestAdjacentCell(unit, targetUnit);
        if (destinationCell == null)
        {
            Debug.LogWarning($"[AI] {unit.name} ExecuteAIMeleeSkill: 目标 {targetUnit.name} 周围无可通行的相邻格，取消技能");
            CancelAISkill();
            return;
        }

        List<HexCoordinates> path = unit.pathfinding.FindPath(
            unit.currentGridPos, destinationCell.Coordinates);

        // 无有效路径 → 取消技能，避免卡死在 ReadyToAttack → SwordSlash → Idle 循环中。
        // 此处 alreadyAdjacent 必为 false（邻接情况已在上面 return），寻路失败意味着无法到达目标。
        if (!unit.pathfinding.HasPath() || path.Count <= 1)
        {
            Debug.LogWarning($"[AI] {unit.name} ExecuteAIMeleeSkill: 无法到达目标相邻格（寻路失败），取消技能。目标={targetUnit.name}, 目标格={destinationCell.Coordinates}");
            CancelAISkill();
            return;
        }

        int moveSteps = path.Count - 1;
        UnitActionPoints ap = unit.GetComponent<UnitActionPoints>();
        if (ap != null)
        {
            if (moveSteps > ap.MoveDistance)
            {
                Debug.LogWarning($"[AI] {unit.name} ExecuteAIMeleeSkill: 移动距离不足！需要 {moveSteps} 步，MoveDistance={ap.MoveDistance}，取消技能");
                CancelAISkill();
                return;
            }
            if (!ap.CanAfford(unit.pendingSkill.ActionPointCost))
            {
                Debug.LogWarning($"[AI] {unit.name} ExecuteAIMeleeSkill: AP 不足！需要 {unit.pendingSkill.ActionPointCost}，当前 {ap.CurrentActionPoints}，取消技能");
                CancelAISkill();
                return;
            }
        }

        Debug.Log($"[AI] {unit.name} 开始移动 → 目标相邻格 {destinationCell.Coordinates}，共 {moveSteps} 步，然后进入 SwordSlashState");

        unit.pendingSkill.ClearCastRange();

        unit.currentPath = path;
        unit.pathIndex = 1;

        HexCell firstWaypoint = HexGridManager.Instance.GetCell(path[1]);
        if (firstWaypoint != null)
        {
            unit.targetPosition = firstWaypoint.worldCenter;
        }

        unit.postMoveState = unit.swordSlashState;
        stateMachine.ChangeState(unit.moveState);
    }

    /// <summary>
    /// 取消 AI 技能索敌：清理 pendingSkill 和相关状态，回到 IdleState。
    /// 用于近战技能移动失败时的回退（如距离不足、无路可达）。
    /// </summary>
    private void CancelAISkill()
    {
        if (unit.pendingSkill != null)
        {
            unit.pendingSkill.ClearCastRange();
        }

        unit.pendingSkill = null;
        unit.pendingSkillTarget = null;
        unit.pendingCastPosition = default;

        if (unit.weaponPrefab != null)
        {
            unit.weaponPrefab.SetActive(false);
        }

        stateMachine.ChangeState(unit.idleState);
    }

    #endregion

    #region 近战技能索敌

    /// <summary>
    /// 近战点击敌方单位：校验合法性后，已相邻则直接劈砍，否则寻路到最近相邻格再劈砍。
    /// </summary>
    private void HandleMeleeClickOnUnit(Unit clickedUnit)
    {
        // 检查点击的是否为敌方单位
        if (clickedUnit.GetIsEnemy() == unit.GetIsEnemy())
        {
            // 点击了同阵营单位，忽略
            return;
        }

        // 检查目标是否存活
        UnitStats targetStats = clickedUnit.GetComponent<UnitStats>();
        if (targetStats != null && targetStats.GetWhetherUnitDead())
        {
            return;
        }

        // 检查技能是否可对目标施放
        HexCell clickTargetCell = HexGridManager.Instance.GetCell(clickedUnit.currentGridPos);
        Vector3 clickTargetPos = (clickTargetCell != null) ? clickTargetCell.worldCenter : Vector3.zero;
        if (!unit.pendingSkill.IsValidCastGridPosition(clickTargetPos))
        {
            return;
        }

        // 已在目标相邻格（或同格），无需移动，直接进入剑击状态
        // 遍历目标的邻居格来判断相邻，而非用 DistanceTo（odd-r offset 下距离公式对个别方向有偏差）
        bool alreadyAdjacent = unit.currentGridPos == clickedUnit.currentGridPos;
        if (!alreadyAdjacent)
        {
            HexCell targetCell = HexGridManager.Instance.GetCell(clickedUnit.currentGridPos);
            if (targetCell != null)
            {
                for (int i = 0; i < targetCell.neighbors.Count; i++)
                {
                    if (targetCell.neighbors[i] != null
                        && targetCell.neighbors[i].Coordinates == unit.currentGridPos)
                    {
                        alreadyAdjacent = true;
                        break;
                    }
                }
            }
        }

        if (alreadyAdjacent)
        {
            ExecuteMeleeSkillOnTarget(clickedUnit);
            return;
        }

        // 找到目标敌人最近的可通行相邻格
        Skill_Common_SwordSlash slashSkill = unit.pendingSkill as Skill_Common_SwordSlash;
        if (slashSkill == null)
        {
            return;
        }

        HexCell destinationCell = slashSkill.FindNearestAdjacentCell(unit, clickedUnit);
        if (destinationCell == null)
        {
            Debug.Log("Skill_Common_SwordSlash: 目标周围没有可通行的相邻格子。");
            return;
        }

        // 寻路到目标相邻格
        List<HexCoordinates> path = unit.pathfinding.FindPath(
            unit.currentGridPos, destinationCell.Coordinates);

        if (!unit.pathfinding.HasPath() || path.Count <= 1)
        {
            // 已在目标格相邻位置，直接释放技能
            ExecuteMeleeSkillOnTarget(clickedUnit);
            return;
        }

        // 验证移动距离和 AP：SwordSlash 的移动不额外消耗 AP，
        // 技能 AP 在 UseSkill 中统一扣除，保证无论是否移动都只消耗固定 AP。
        int moveSteps = path.Count - 1;
        UnitActionPoints ap = unit.GetComponent<UnitActionPoints>();
        if (ap != null)
        {
            if (moveSteps > ap.MoveDistance)
            {
                Debug.Log("Skill_Common_SwordSlash: 移动距离不足，无法到达目标旁。");
                return;
            }

            if (!ap.CanAfford(unit.pendingSkill.ActionPointCost))
            {
                Debug.Log("Skill_Common_SwordSlash: AP 不足。");
                return;
            }
        }

        // 存储目标单位
        unit.pendingSkillTarget = clickedUnit;

        // 清除施法范围高亮
        unit.pendingSkill.ClearCastRange();

        // 设置移动路径
        unit.currentPath = path;
        unit.pathIndex = 1;

        HexCell firstWaypoint = HexGridManager.Instance.GetCell(path[1]);
        if (firstWaypoint != null)
        {
            unit.targetPosition = firstWaypoint.worldCenter;
        }

        // 移动完成后自动进入剑击状态
        unit.postMoveState = unit.swordSlashState;

        stateMachine.ChangeState(unit.moveState);
    }

    /// <summary>
    /// 近战点击可破坏物：以其所在格为目标，已相邻则直接劈砍，否则寻路到最近相邻格再劈砍。
    /// 可破坏物不是 Unit，故 pendingSkillTarget 置空，靠 pendingCastPosition（格中心）
    /// 让 SwordSlashState 对落点范围内的可破坏物结算伤害。
    /// </summary>
    /// <param name="_hitPoint">射线命中的世界坐标</param>
    private void HandleMeleeClickOnDestructible(Vector3 _hitPoint)
    {
        HexCell targetCell = HexGridManager.Instance.GetCellAtWorldPosition(
            _hitPoint);
        if (targetCell == null)
        {
            return;
        }

        // 校验技能范围合法性（含可破坏物判定）
        if (!unit.pendingSkill.IsValidCastGridPosition(targetCell.worldCenter))
        {
            return;
        }

        // 可破坏物无单位目标，施法落点取其所在格中心
        unit.pendingSkillTarget = null;
        unit.pendingCastPosition = targetCell.worldCenter;

        // 判断是否已与目标格相邻（或同格）
        bool alreadyAdjacent = unit.currentGridPos == targetCell.Coordinates;
        if (!alreadyAdjacent)
        {
            for (int i = 0; i < targetCell.neighbors.Count; i++)
            {
                if (targetCell.neighbors[i] != null
                    && targetCell.neighbors[i].Coordinates == unit.currentGridPos)
                {
                    alreadyAdjacent = true;
                    break;
                }
            }
        }

        if (alreadyAdjacent)
        {
            unit.pendingSkill.ClearCastRange();
            stateMachine.ChangeState(unit.swordSlashState);
            return;
        }

        // 寻找目标格最近的可通行相邻格
        HexCell destinationCell = FindNearestAdjacentCellToCoords(targetCell);
        if (destinationCell == null)
        {
            Debug.Log("Skill_Common_SwordSlash: 可破坏物周围没有可通行的相邻格子。");
            return;
        }

        List<HexCoordinates> path = unit.pathfinding.FindPath(
            unit.currentGridPos, destinationCell.Coordinates);

        if (!unit.pathfinding.HasPath() || path.Count <= 1)
        {
            unit.pendingSkill.ClearCastRange();
            stateMachine.ChangeState(unit.swordSlashState);
            return;
        }

        // 验证移动距离和 AP：SwordSlash 的移动不额外消耗 AP，
        // 技能 AP 在 UseSkill 中统一扣除，保证无论是否移动都只消耗固定 AP。
        int moveSteps = path.Count - 1;
        UnitActionPoints ap = unit.GetComponent<UnitActionPoints>();
        if (ap != null)
        {
            if (moveSteps > ap.MoveDistance)
            {
                Debug.Log("Skill_Common_SwordSlash: 移动距离不足，无法到达可破坏物旁。");
                return;
            }

            if (!ap.CanAfford(unit.pendingSkill.ActionPointCost))
            {
                Debug.Log("Skill_Common_SwordSlash: AP 不足。");
                return;
            }
        }

        unit.pendingSkill.ClearCastRange();

        unit.currentPath = path;
        unit.pathIndex = 1;

        HexCell firstWaypoint = HexGridManager.Instance.GetCell(path[1]);
        if (firstWaypoint != null)
        {
            unit.targetPosition = firstWaypoint.worldCenter;
        }

        unit.postMoveState = unit.swordSlashState;
        stateMachine.ChangeState(unit.moveState);
    }

    /// <summary>
    /// 找到指定目标格周围最近的可通行、未被占据的相邻格（用于可破坏物索敌）。
    /// 与 Skill_Common_SwordSlash.FindNearestAdjacentCell 逻辑一致，但以格子为目标而非 Unit。
    /// </summary>
    private HexCell FindNearestAdjacentCellToCoords(HexCell _targetCell)
    {
        if (_targetCell == null)
        {
            return null;
        }

        HexCell bestCell = null;
        int bestDist = int.MaxValue;

        for (int i = 0; i < _targetCell.neighbors.Count; i++)
        {
            HexCell neighbor = _targetCell.neighbors[i];
            if (neighbor == null || !neighbor.walkable)
            {
                continue;
            }

            if (UnitManager.Instance != null
                && UnitManager.Instance.IsCellOccupied(neighbor.Coordinates))
            {
                continue;
            }

            int dist = unit.currentGridPos.DistanceTo(neighbor.Coordinates);
            if (dist < bestDist)
            {
                bestDist = dist;
                bestCell = neighbor;
            }
        }

        return bestCell;
    }

    /// <summary>
    /// 取消技能索敌：清除 pendingSkill、高亮、预览和目标，回到 IdleState。
    /// </summary>
    private void CancelMeleeSkill()
    {
        if (unit.pendingSkill != null)
        {
            unit.pendingSkill.ClearCastRange();
            unit.pendingSkill = null;
        }

        unit.pendingSkillTarget = null;

        // 清除方向技能预览
        ClearDirectionalPreview();

        // 取消索敌时收回武器
        if (unit.weaponPrefab != null)
        {
            unit.weaponPrefab.SetActive(false);
        }

        // 快速平滑切回 Idle 动画（跳过 ReadyToAttack 的 Exit Time 等待）
        // CrossFade 不走 Mecanim 过渡条件，duration 设小值可实现快速 blend
        if (unit.anim != null)
        {
            unit.anim.CrossFade("Idle", 0.15f, 0);
        }

        stateMachine.ChangeState(unit.idleState);
    }

    /// <summary>
    /// 已在目标相邻位置时，直接执行近战技能（无需移动）。
    /// </summary>
    private void ExecuteMeleeSkillOnTarget(Unit _target)
    {
        unit.pendingSkillTarget = _target;
        unit.pendingSkill.ClearCastRange();

        stateMachine.ChangeState(unit.swordSlashState);
    }

    #endregion

    #region 朝向鼠标

    /// <summary>
    /// 让角色在 XZ 平面上始终面朝鼠标世界位置。
    /// 每帧调用，仅 Y 轴旋转。
    /// </summary>
    private void FaceMousePosition()
    {
        Camera cam = Camera.main;
        if (cam == null) return;

        if (HexGridManager.Instance == null) return;

        Ray ray = cam.ScreenPointToRay(Input.mousePosition);
        if (!Physics.Raycast(ray, out RaycastHit hit, float.MaxValue,
                HexGridManager.Instance.groundLayerMask))
        {
            return;
        }

        Vector3 dir = hit.point - unit.transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude > 0.0001f)
        {
            unit.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        }
    }

    #endregion
}
