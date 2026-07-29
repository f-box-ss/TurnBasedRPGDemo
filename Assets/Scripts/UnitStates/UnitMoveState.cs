using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

public class UnitMoveState : UnitState
{
    private const float RotationSpeed = 12f;

    /// <summary>终点到达判定阈值（世界单位）。
    /// 水平距离小于此值时直接对齐目标，防止浮点精度或帧间隔导致的原地抖动。</summary>
    private const float ArrivalThreshold = 0.02f;

    public UnitMoveState(Unit unit, UnitStateMachine stateMachine, string animBoolName)
        : base(unit, stateMachine, animBoolName) { }

    public override void Enter()
    {
        base.Enter();

        // 在开始移动第一个路径段之前触发步进事件（角色仍在 currentGridPos）。
        // 被动技能（如借机攻击）可在此拦截：若角色即将离开敌人邻接格，
        // 敌人在事件中设置 isMovementInterrupted=true + ChangeState(Idle)，
        // 角色尚未物理移动，停留在原地。
        if (unit.currentPath != null && unit.pathIndex < unit.currentPath.Count)
        {
            unit.InvokeOnHexStepMoved(unit.currentGridPos, unit.currentPath[unit.pathIndex]);
        }
    }

    /// <summary>
    /// 回合制下：移动完成后检查是否 AP 耗尽，若是则自动结束当前回合。
    /// </summary>
    private void CheckAutoEndTurn()
    {
        if (GameModeManager.Instance == null)
        {
            return;
        }

        if (GameModeManager.Instance.CurrentMode != GameMode.TurnBased)
        {
            return;
        }

        if (TurnManager.Instance == null)
        {
            return;
        }

        if (TurnManager.Instance.CurrentTurnUnit != unit)
        {
            return;
        }

        UnitActionPoints ap = unit.GetComponent<UnitActionPoints>();
        if (ap != null && ap.IsExhausted())
        {
            TurnManager.Instance.EndCurrentTurn();
        }
    }

    /// <summary>
    /// 即时制下：移动中再次点击地面 → 打断当前移动，以当前位置为起点重新寻路。
    /// 回合制下不响应（移动不可中断）。
    /// </summary>
    private void TryInterruptAndRepath()
    {
        // 仅即时制下允许移动中重新寻路
        if (GameModeManager.Instance == null
            || GameModeManager.Instance.CurrentMode == GameMode.TurnBased)
        {
            return;
        }

        // 仅选中且非敌方单位响应
        if (!unit.isSelected || unit.GetIsEnemy())
        {
            return;
        }

        if (!Input.GetMouseButtonDown(0))
        {
            return;
        }

        // 点击在 UI 上时跳过，防止穿透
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
        if (targetCell == null || !targetCell.walkable)
        {
            return;
        }

        if (targetCell.Coordinates == unit.currentGridPos)
        {
            return;
        }

        List<HexCoordinates> newPath = unit.pathfinding.FindPath(
            unit.currentGridPos, targetCell.Coordinates);

        if (!unit.pathfinding.HasPath() || newPath.Count <= 1)
        {
            return;
        }

        // 清除旧移动的回调（如 ItemObject 拾取、postMoveState 等）
        unit.onMoveComplete = null;
        unit.postMoveState = null;

        // 替换路径并立即沿新路径移动
        unit.currentPath = newPath;
        unit.pathIndex = 1;
        HexCell firstWaypoint = HexGridManager.Instance.GetCell(newPath[1]);
        if (firstWaypoint != null)
        {
            unit.targetPosition = firstWaypoint.worldCenter;
        }
    }

    public override void Update()
    {
        base.Update();

        // 即时制下：移动中再次点击地面 → 打断当前移动，重新寻路到新目标
        TryInterruptAndRepath();

        Vector3 currentPos = unit.transform.position;
        Vector3 targetPos = unit.targetPosition;
        Vector3 delta = targetPos - currentPos;
        float horizontalDist = new Vector3(delta.x, 0f, delta.z).magnitude;

        // 终点检测：本帧可达 或 已非常接近目标 → 直接对齐，防止细微差距导致原地抖动
        float step = unit.moveSpeed * Time.deltaTime;
        if (horizontalDist <= step || horizontalDist <= ArrivalThreshold)
        {
            // 对齐到目标位置并更新网格坐标
            unit.transform.position = targetPos;

            if (HexGridManager.Instance != null)
            {
                unit.currentGridPos = HexGridManager.Instance.GetGridPosition(
                    targetPos);
            }

            // 前进到路径中的下一个节点
            unit.pathIndex++;

            if (unit.currentPath != null && unit.pathIndex < unit.currentPath.Count)
            {
                // 还有后续路径点：设置下一个目标位置
                HexCoordinates nextCoords = unit.currentPath[unit.pathIndex];
                HexCell nextWaypoint = HexGridManager.Instance.GetCell(nextCoords);
                if (nextWaypoint != null)
                {
                    unit.targetPosition = nextWaypoint.worldCenter;
                }

                // —— 在开始移动下一段之前触发步进事件（角色仍在当前格）——
                // 被动技能（如借机攻击）在此拦截：若角色即将离开敌人邻接格，
                // 事件中设置 isMovementInterrupted=true → 本帧 return，角色停在当前格。
                unit.InvokeOnHexStepMoved(unit.currentGridPos, nextCoords);

                if (unit.isMovementInterrupted)
                {
                    // 借机攻击已接管：不开始下一段移动，等待 OA 结束后 ResumeMovement 恢复
                    return;
                }
            }
            else
            {
                // 路径全部走完
                // 若指定了 postMoveState（如近战技能移动后进入剑击状态），优先使用
                if (unit.postMoveState != null)
                {
                    stateMachine.ChangeState(unit.postMoveState);
                    unit.postMoveState = null;
                }
                else
                {
                    stateMachine.ChangeState(unit.idleState);

                    // 回合制下：移动完成后检查是否 AP 耗尽，自动结束回合
                    // 仅在默认回到 IdleState 时检查；postMoveState 由后续状态负责回合结束
                    CheckAutoEndTurn();
                }

                // 触发移动完成回调（一次性，ItemObject 等外部系统可借此获知到达）
                unit.onMoveComplete?.Invoke();
                unit.onMoveComplete = null;
            }
            return;
        }

        // 转向目标方向（仅绕世界 Y 轴旋转，保证 Rotation.x 和 Rotation.z 始终为 0）
        RotateTowards(delta);

        // XZ 方向移动，Y 轴线性插值适配地形
        Vector3 moveDir = delta.normalized;
        Vector3 newPos = currentPos + moveDir * step;
        newPos.y = Mathf.Lerp(currentPos.y, targetPos.y, step / horizontalDist);
        unit.transform.position = newPos;
    }

    /// <summary>
    /// 仅绕世界 Y 轴旋转单位朝向移动方向。
    /// 通过 Atan2 计算目标 Y 角 + Quaternion.Euler 直接设置旋转，
    /// 确保 Rotation.x 和 Rotation.z 始终为 0，即使目标在斜面也不倾斜。
    /// </summary>
    private void RotateTowards(Vector3 _delta)
    {
        // 取水平面（XZ）的移动方向，忽略 Y 分量防止斜坡导致朝向歪斜
        float dx = _delta.x;
        float dz = _delta.z;
        if (Mathf.Abs(dx) < 0.0001f && Mathf.Abs(dz) < 0.0001f)
        {
            return;
        }

        float targetYAngle = Mathf.Atan2(dx, dz) * Mathf.Rad2Deg;
        Quaternion targetRotation = Quaternion.Euler(0f, targetYAngle, 0f);
        unit.transform.rotation = Quaternion.Slerp(
            unit.transform.rotation, targetRotation, RotationSpeed * Time.deltaTime);
    }
}
