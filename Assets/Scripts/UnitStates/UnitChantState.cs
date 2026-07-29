using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

public class UnitChantState : UnitState
{
    /// <summary>当前吟唱状态下被高亮的格子列表，用于退出时还原</summary>
    private List<HexCell> highlightedCells = new List<HexCell>();

    /// <summary>AOE 预览层：跟随鼠标落点的红色范围格子（叠加在基础高亮之上）</summary>
    private List<HexCell> aoePreviewCells = new List<HexCell>();

    /// <summary>上一帧 AOE 预览的中心格，用于避免同格重复刷新</summary>
    private HexCell lastAoePreviewCenter;

    /// <summary>进入状态的时间戳（敌人 AI 用于计时）</summary>
    private float enterTime;

    /// <summary>敌人吟唱持续时间（秒），给 Animator 足够时间过渡并播放动画</summary>
    private const float EnemyChantDuration = 2.0f;

    /// <summary>旋转朝向目标的 duration（秒）</summary>
    private const float FaceTargetDuration = 0.25f;

    /// <summary>是否正在执行施法（防止协程重入）</summary>
    private bool isPendingCast;

    public UnitChantState(Unit unit, UnitStateMachine stateMachine, string animBoolName)
        : base(unit, stateMachine, animBoolName) { }

    public override void Enter()
    {
        base.Enter();
        enterTime = Time.time;

        // 敌人 AI 不需要显示施法范围视觉效果
        if (!unit.GetIsEnemy())
        {
            HighlightCastRange();
        }
    }

    public override void Exit()
    {
        base.Exit();
        ClearAoePreview();
        ClearHighlight();
    }

    public override void Update()
    {
        base.Update();

        // 敌人 AI：技能和目标已在 EnemyAI 中预设，计时结束后自动转入 CastState。
        if (unit.GetIsEnemy())
        {
            if (unit.pendingSkill != null && Time.time - enterTime >= EnemyChantDuration)
            {
                ExecutePendingCast();
            }
            return;
        }

        // 角色始终朝向鼠标位置
        FaceMousePosition();

        // 右键取消吟唱，返回 IdleState
        if (Input.GetMouseButtonDown(1))
        {
            unit.pendingSkill = null;

            // 快速平滑切回 Idle 动画（跳过 Chant 的 Exit Time 等待）
            if (unit.anim != null)
            {
                unit.anim.CrossFade("Idle", 0.15f, 0);
            }

            stateMachine.ChangeState(unit.idleState);
            return;
        }

        // 每帧刷新 AOE 范围预览（跟随鼠标落点）
        UpdateAoePreview();

        // 左键尝试施放技能
        if (Input.GetMouseButtonDown(0))
        {
            TryCastSkill();
        }
    }

    /// <summary>
    /// 尝试对鼠标点击的网格位置施放当前吟唱中的技能。
    /// 优先检测 Unit 层命中（敌人），直接使用敌人所在格子的世界中心作为施法目标；
    /// 未命中 Unit 层时回退到地面射线。
    /// </summary>
    private void TryCastSkill()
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
        Vector3 castPosition = Vector3.zero;
        bool hasExplicitTarget = false;

        // 友方技能（Buff/治疗）：直接使用地面射线，不检测敌方/可破坏物
        bool targetsFriendlies = unit.pendingSkill.TargetsFriendlies;

        if (!targetsFriendlies)
        {
            // 优先检测是否点击到了敌方单位（Unit 层），直接使用敌人所在格子世界中心
            if (UnitSelectedSystem.Instance != null &&
                Physics.Raycast(ray, out RaycastHit unitHit, float.MaxValue,
                    UnitSelectedSystem.Instance.UnitLayerMask))
            {
                Unit clickedUnit = unitHit.collider.GetComponentInParent<Unit>();
                if (clickedUnit != null && clickedUnit.GetIsEnemy())
                {
                    HexCell enemyCell = HexGridManager.Instance.GetCell(clickedUnit.currentGridPos);
                    if (enemyCell != null)
                    {
                        castPosition = enemyCell.worldCenter;
                        hasExplicitTarget = true;
                    }
                }
            }

            // 未命中敌方单位 → 检测是否点击到了可破坏物，取其所在格世界中心
            if (!hasExplicitTarget &&
                Physics.Raycast(ray, out RaycastHit destructibleHit, float.MaxValue,
                    DestructibleDamage.DestructibleMask))
            {
                IndieKit.IDamageable damageable =
                    destructibleHit.collider.GetComponentInParent<IndieKit.IDamageable>();
                if (damageable != null)
                {
                    HexCell destructibleCell =
                        HexGridManager.Instance.GetCellAtWorldPosition(
                            destructibleHit.point);
                    if (destructibleCell != null)
                    {
                        castPosition = destructibleCell.worldCenter;
                        hasExplicitTarget = true;
                    }
                }
            }
        }

        // 仍未命中显式目标（或友方技能跳过显式目标检测）→ 回退到地面射线
        if (!hasExplicitTarget)
        {
            if (!Physics.Raycast(ray, out RaycastHit groundHit, float.MaxValue,
                    HexGridManager.Instance.groundLayerMask))
            {
                return;
            }

            castPosition = groundHit.point;
        }

        // 存储施法目标位置，供 CastState 在动画帧中使用
        unit.pendingCastPosition = castPosition;

        ExecutePendingCast();
    }

    /// <summary>
    /// 使用 unit.pendingSkill 和 unit.pendingCastPosition 执行施法。
    /// 先平滑旋转朝向目标（0.25s lerp），然后转入技能对应的 CastState 或直接施放。
    /// 玩家通过鼠标点击目标后调用，敌人 AI 通过 Update 计时结束后自动调用。
    /// </summary>
    private void ExecutePendingCast()
    {
        if (unit.pendingSkill == null)
        {
            return;
        }

        Vector3 castPosition = unit.pendingCastPosition;

        // 验证目标位置是否有效（范围 + 目标合法性）
        if (!unit.pendingSkill.IsValidCastGridPosition(castPosition))
        {
            return;
        }

        // 防止协程重入
        if (isPendingCast)
        {
            return;
        }

        // 捕获当前技能引用（协程中 unit.pendingSkill 可能被清空）
        Skill skill = unit.pendingSkill;
        UnitState castState = skill.GetCastState();

        unit.StartCoroutine(FaceTargetThenCast(castPosition, skill, castState));
    }

    /// <summary>
    /// 协程：平滑旋转朝向目标（仅 Y 轴），完成后进入 CastState 或直接施放。
    /// 敌人释放自目标技能（方向为零向量）时，自动转向最近的友方单位。
    /// </summary>
    private IEnumerator FaceTargetThenCast(Vector3 _targetPosition, Skill _skill, UnitState _castState)
    {
        isPendingCast = true;

        // 平滑旋转朝向目标
        Vector3 direction = _targetPosition - unit.transform.position;
        direction.y = 0f;

        // 敌人释放自目标技能（Adrenaline / FakeHealth 等增益）时，
        // 施法方向为零向量，替换为朝向最近友方单位的方向，避免背对友方施法
        if (unit.GetIsEnemy() && direction.sqrMagnitude < 0.0001f)
        {
            Unit nearestFriendly = FindNearestFriendly(unit);
            if (nearestFriendly != null)
            {
                direction = nearestFriendly.transform.position - unit.transform.position;
                direction.y = 0f;
            }
        }

        Quaternion startRot = unit.transform.rotation;
        Quaternion targetRot = (direction != Vector3.zero)
            ? Quaternion.LookRotation(direction)
            : startRot;

        float elapsed = 0f;
        while (elapsed < FaceTargetDuration)
        {
            elapsed += Time.deltaTime;
            float t = elapsed / FaceTargetDuration;
            unit.transform.rotation = Quaternion.Slerp(startRot, targetRot, t);
            yield return null;
        }

        unit.transform.rotation = targetRot;

        // 进入 CastState 或直接施放
        if (_castState != null)
        {
            stateMachine.ChangeState(_castState);
        }
        else
        {
            // 没有关联的 CastState：直接施放并返回 IdleState
            if (_skill.CanUseSkill(_targetPosition))
            {
                _skill.UseSkill(_targetPosition);
            }

            stateMachine.ChangeState(unit.idleState);
        }

        isPendingCast = false;
    }

    #region 施法范围高亮

    /// <summary>
    /// 进入吟唱状态时，高亮技能施法范围内的所有格子。
    /// 紫色 = 范围内无线人的格子，红色 = 范围内有敌人的格子。
    /// </summary>
    private void HighlightCastRange()
    {
        if (unit.pendingSkill == null)
        {
            return;
        }

        if (HexGridManager.Instance == null)
        {
            return;
        }

        int castDistance = unit.pendingSkill.SkillCastDistance;
        List<HexCell> cellsInRange = HexGridManager.Instance.GetCellsInRange(
            unit.currentGridPos, castDistance);

        // 根据技能目标类型选择高亮色：友方技能用绿色，敌方技能用红色
        bool targetsFriendlies = unit.pendingSkill.TargetsFriendlies;

        foreach (HexCell cell in cellsInRange)
        {
            if (cell == null)
            {
                continue;
            }

            if (targetsFriendlies)
            {
                // Buff/治疗技能：友方单位所在格显示为绿色
                bool hasFriendly = HasFriendlyAtCell(cell.Coordinates);
                if (hasFriendly)
                {
                    cell.SetOutlineMaterial(HexCell.GetGreenOutlineMaterial());
                }
                else
                {
                    cell.SetOutlineMaterial(HexCell.GetPurpleOutlineMaterial());
                }
            }
            else
            {
                // 攻击技能：敌方单位所在格显示为红色
                bool hasEnemy = HasEnemyAtCell(cell.Coordinates);
                if (hasEnemy)
                {
                    cell.SetOutlineMaterial(HexCell.GetRedOutlineMaterial());
                }
                else
                {
                    cell.SetOutlineMaterial(HexCell.GetPurpleOutlineMaterial());
                }
            }

            // 启用 Outline（默认网格边框已被隐藏）
            cell.SetOutlineVisible(true);

            highlightedCells.Add(cell);
        }

        // 通知技能追加额外的范围高亮（如 PoisonBall 的黄色弹体范围预览）
        unit.pendingSkill.OnHighlightExtraCells(unit, highlightedCells);
    }

    /// <summary>
    /// 退出吟唱状态时，还原所有被高亮格子的边框材质并隐藏 Outline。
    /// </summary>
    private void ClearHighlight()
    {
        foreach (HexCell cell in highlightedCells)
        {
            if (cell != null)
            {
                cell.ResetOutlineMaterial();
                cell.SetOutlineVisible(false);
            }
        }
        highlightedCells.Clear();
    }

    /// <summary>
    /// 每帧刷新 AOE 范围预览：将鼠标悬停格周围 AOE 半径内的网格 Outline 标黄（弹体范围颜色）。
    /// 仅当技能为 AOE（GetAoePreviewRadius >= 0）且悬停格在施法距离内时显示。
    /// 移动鼠标时，先还原上一帧的预览格到其基础高亮色，再重新标黄新范围。
    /// </summary>
    private void UpdateAoePreview()
    {
        if (unit.pendingSkill == null || HexGridManager.Instance == null)
        {
            ClearAoePreview();
            return;
        }

        // 非 AOE 技能：无需预览
        int aoeRadius = unit.pendingSkill.GetAoePreviewRadius();
        if (aoeRadius < 0)
        {
            return;
        }

        // 获取鼠标悬停的格子
        HexCell hoveredCell = GetCellUnderMouse();

        // 悬停无效，或落点超出施法距离 → 清除预览
        if (hoveredCell == null
            || hoveredCell.Coordinates.DistanceTo(unit.currentGridPos)
                > unit.pendingSkill.SkillCastDistance)
        {
            ClearAoePreview();
            return;
        }

        // 悬停格未变化 → 无需重复刷新
        if (hoveredCell == lastAoePreviewCenter)
        {
            return;
        }

        // 先还原上一帧的预览
        ClearAoePreview();
        lastAoePreviewCenter = hoveredCell;

        // 标亮新落点周围 AOE 半径内的所有格子（友方技能绿，敌方技能黄=弹体范围）
        Material aoeMat = unit.pendingSkill.TargetsFriendlies
            ? HexCell.GetGreenOutlineMaterial()
            : HexCell.GetYellowOutlineMaterial();

        List<HexCell> cellsInRange = HexGridManager.Instance.GetCellsInRange(
            hoveredCell.Coordinates, aoeRadius);

        foreach (HexCell cell in cellsInRange)
        {
            if (cell == null)
            {
                continue;
            }

            cell.SetOutlineMaterial(aoeMat);
            // 启用 Outline（默认网格边框已被隐藏）
            cell.SetOutlineVisible(true);
            aoePreviewCells.Add(cell);
        }
    }

    /// <summary>
    /// 清除 AOE 预览层：将预览格还原到其基础高亮色。
    /// 若该格属于基础施法范围高亮（highlightedCells）→ 按有无敌人还原为红/紫（保持可见）；
    /// 否则还原为默认白色边框并隐藏 Outline。
    /// </summary>
    private void ClearAoePreview()
    {
        bool targetsFriendlies = (unit.pendingSkill != null) && unit.pendingSkill.TargetsFriendlies;

        foreach (HexCell cell in aoePreviewCells)
        {
            if (cell == null)
            {
                continue;
            }

            if (highlightedCells.Contains(cell))
            {
                // 属于基础施法范围 → 恢复其基础色，保持可见
                if (targetsFriendlies)
                {
                    // 友方技能：绿=有友方，紫=无
                    if (HasFriendlyAtCell(cell.Coordinates))
                    {
                        cell.SetOutlineMaterial(HexCell.GetGreenOutlineMaterial());
                    }
                    else
                    {
                        cell.SetOutlineMaterial(HexCell.GetPurpleOutlineMaterial());
                    }
                }
                else
                {
                    // 攻击技能：恢复基础色（红=有敌人，紫=无）
                    if (HasEnemyAtCell(cell.Coordinates))
                    {
                        cell.SetOutlineMaterial(HexCell.GetRedOutlineMaterial());
                    }
                    else
                    {
                        cell.SetOutlineMaterial(HexCell.GetPurpleOutlineMaterial());
                    }
                }
                // 仍然在基础范围内，保持 Outline 可见
            }
            else
            {
                // 施法范围外的格子 → 还原默认白色边框并隐藏
                cell.ResetOutlineMaterial();
                cell.SetOutlineVisible(false);
            }
        }

        aoePreviewCells.Clear();
        lastAoePreviewCenter = null;
    }

    /// <summary>
    /// 通过地面射线获取鼠标悬停的格子。未命中或指针在 UI 上时返回 null。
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

        Ray ray = cam.ScreenPointToRay(Input.mousePosition);
        if (!Physics.Raycast(ray, out RaycastHit hit, float.MaxValue,
                HexGridManager.Instance.groundLayerMask))
        {
            return null;
        }

        return HexGridManager.Instance.GetCellAtWorldPosition(
            hit.point);
    }

    /// <summary>
    /// 判断指定网格坐标上是否存在敌方单位。
    /// </summary>
    private bool HasEnemyAtCell(HexCoordinates _coords)
    {
        if (UnitManager.Instance == null)
        {
            return false;
        }

        foreach (Unit u in UnitManager.Instance.units)
        {
            if (u != null && u.GetIsEnemy() && u.currentGridPos == _coords)
            {
                // 跳过死亡的
                UnitStats stats = u.GetComponent<UnitStats>();
                if (stats != null && stats.GetWhetherUnitDead())
                {
                    continue;
                }

                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 判断指定网格坐标上是否存在友方单位（与当前 unit 同阵营）。
    /// </summary>
    private bool HasFriendlyAtCell(HexCoordinates _coords)
    {
        if (UnitManager.Instance == null)
        {
            return false;
        }

        bool unitIsEnemy = unit.GetIsEnemy();

        foreach (Unit u in UnitManager.Instance.units)
        {
            if (u != null && u.GetIsEnemy() == unitIsEnemy && u.currentGridPos == _coords)
            {
                // 跳过死亡的（但不跳过自己）
                UnitStats stats = u.GetComponent<UnitStats>();
                if (stats != null && stats.GetWhetherUnitDead())
                {
                    continue;
                }

                return true;
            }
        }
        return false;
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

    /// <summary>
    /// 查找离指定单位最近的友方存活单位（敌方视角的"友方"即玩家阵营）。
    /// 用于敌人释放自目标技能时确定朝向。
    /// </summary>
    /// <param name="_unit">查找单位（通常为敌方）</param>
    /// <returns>最近的友方存活单位；无友方时返回 null</returns>
    private Unit FindNearestFriendly(Unit _unit)
    {
        if (UnitManager.Instance == null || _unit == null)
        {
            return null;
        }

        List<Unit> friendlies = UnitManager.Instance.GetFriendlyUnitList();
        if (friendlies == null || friendlies.Count == 0)
        {
            return null;
        }

        Unit nearest = null;
        float nearestDistSq = float.MaxValue;

        for (int i = 0; i < friendlies.Count; i++)
        {
            Unit f = friendlies[i];
            if (f == null) continue;

            UnitStats stats = f.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead()) continue;

            float dSq = (f.transform.position - _unit.transform.position).sqrMagnitude;
            if (dSq < nearestDistSq)
            {
                nearestDistSq = dSq;
                nearest = f;
            }
        }

        return nearest;
    }

    #endregion
}
