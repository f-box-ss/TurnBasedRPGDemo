using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

public class UnitIdleState : UnitState
{
    public UnitIdleState(Unit unit, UnitStateMachine stateMachine, string animBoolName)
        : base(unit, stateMachine, animBoolName) { }

    /// <summary>
    /// 调试开关：设为 true 后，每次左键点击被拦截时会在 Console 输出原因。
    /// 在 Unity Inspector 中选中任意 Unit，右键 → "Debug Ground Click" 或通过代码设置。
    /// 使用方式：在任意 MonoBehaviour 的 Start() 中写 UnitIdleState.DebugGroundClick = true;
    /// </summary>
    public static bool DebugGroundClick = false;

    public override void Enter()
    {
        base.Enter();

        // 清理上一次施法残留的 pendingSkill（否则 HexPathPreview 会一直跳过高亮）
        unit.pendingSkill = null;

        // 回合制下：从任意状态回到 Idle 时，检查 AP 是否耗尽，自动结束回合
        // 借机攻击中断移动时不检查——移动尚未完成，不应结束回合
        if (!unit.isMovementInterrupted)
        {
            CheckAutoEndTurn();
        }
    }

    public override void Update()
    {
        base.Update();

        // 只有当前选中单位才能接收移动指令
        if (!unit.isSelected)
        {
            return;
        }

        // 敌人不响应玩家点击
        if (unit.GetIsEnemy())
        {
            return;
        }

        // 回合制门控：只有当前回合单位才能行动
        if (!CanActInCurrentMode())
        {
            if (DebugGroundClick && Input.GetMouseButtonDown(0))
            {
                Debug.Log($"[UnitIdleState] {unit.name} 点击被拦截：CanActInCurrentMode=false (Mode={GameModeManager.Instance?.CurrentMode}, TurnUnit={TurnManager.Instance?.CurrentTurnUnit?.name}, APExhausted={unit.GetComponent<UnitActionPoints>()?.IsExhausted()})");
            }

            return;
        }

        if (!Input.GetMouseButtonDown(0))
        {
            return;
        }

        // 点击在 UI 上时跳过，防止技能槽等 UI 点击穿透触发移动
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
        {
            if (DebugGroundClick)
            {
                Debug.Log($"[UnitIdleState] {unit.name} 点击被拦截：IsPointerOverGameObject");
            }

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

        // 使用 HexGridManager 的 groundLayerMask 做射线，打在真实地形上
        if (!Physics.Raycast(ray, out RaycastHit hit, float.MaxValue,
                HexGridManager.Instance.groundLayerMask))
        {
            if (DebugGroundClick)
            {
                Debug.Log($"[UnitIdleState] {unit.name} 点击被拦截：地面射线未命中 (groundLayerMask)");
            }

            return;
        }

        // 世界位置 → 网格坐标 → 目标格子
        HexCell targetCell = HexGridManager.Instance.GetCellAtWorldPosition(
            hit.point);
        if (targetCell == null || !targetCell.walkable)
        {
            if (DebugGroundClick)
            {
                Debug.Log($"[UnitIdleState] {unit.name} 点击被拦截：目标格子 {(targetCell == null ? "null" : $"不可行走 pos={targetCell.Coordinates}")}");
            }

            return;
        }

        // 点击命中了 ItemObject → 跳过地面移动，交给 ItemObject 处理拾取
        if (InputManager.Instance != null && InputManager.Instance.ItemLayerMask != 0)
        {
            if (Physics.Raycast(ray, out RaycastHit itemHit, float.MaxValue,
                    InputManager.Instance.ItemLayerMask))
            {
                if (DebugGroundClick)
                {
                    Debug.Log($"[UnitIdleState] {unit.name} 点击被拦截：命中 ItemObject ({itemHit.transform.name})");
                }

                return;
            }
        }

        // 点击命中了 DeadUnit 层（死亡敌人尸体）→ 跳过地面移动，交给 DeadEnemyLootInteraction 处理
        if (InputManager.Instance != null && InputManager.Instance.DeadUnitLayerMask != 0)
        {
            if (Physics.Raycast(ray, out RaycastHit deadHit, float.MaxValue,
                    InputManager.Instance.DeadUnitLayerMask))
            {
                if (DebugGroundClick)
                {
                    Debug.Log($"[UnitIdleState] {unit.name} 点击被拦截：命中 DeadUnit 层 ({deadHit.transform.name})，疑似死亡敌人碰撞体遮挡了地面点击");
                }

                return;
            }
        }

        if (targetCell.Coordinates == unit.currentGridPos)
        {
            return;
        }

        // 使用 A* 寻路算法查找从当前位置到目标格子的最短路径
        List<HexCoordinates> path = unit.pathfinding.FindPath(
            unit.currentGridPos, targetCell.Coordinates);

        if (!unit.pathfinding.HasPath())
        {
            if (DebugGroundClick)
            {
                Debug.Log($"[UnitIdleState] {unit.name} 点击被拦截：无可达路径 (from={unit.currentGridPos} to={targetCell.Coordinates})");
            }

            return;
        }

        // 检查移动距离是否在限制内（即时制下 MoveDistance=999，等效无限制）
        int moveSteps = path.Count - 1; // path[0] 是起点
        UnitActionPoints ap = unit.GetComponent<UnitActionPoints>();

        // 仅回合制下检查移动距离和 AP；即时制下不限制移动
        bool isTurnBased = GameModeManager.Instance != null
            && GameModeManager.Instance.CurrentMode == GameMode.TurnBased;

        if (isTurnBased)
        {
            if (ap == null || !ap.CanMoveDistance(moveSteps))
            {
                if (DebugGroundClick)
                {
                    Debug.Log($"[UnitIdleState] {unit.name} 点击被拦截：超出移动范围 (moveSteps={moveSteps}, CanMoveDistance={ap?.CanMoveDistance(moveSteps)}, MoveDistance={ap?.MoveDistance}, AP={ap?.CurrentActionPoints})");
                }

                return;
            }
        }

        // 回合制下：消耗移动距离和 AP；即时制下不消耗
        if (isTurnBased && ap != null)
        {
            ap.ConsumeMove(moveSteps);
        }

        // 存储路径：path[0] 是起点（当前所在格），从 path[1] 开始沿路点移动
        unit.currentPath = path;
        unit.pathIndex = 1;

        // 设置第一个目标为路径中下一个格子的世界中心
        HexCell firstWaypoint = HexGridManager.Instance.GetCell(path[1]);
        if (firstWaypoint != null)
        {
            unit.targetPosition = firstWaypoint.worldCenter;
        }

        stateMachine.ChangeState(unit.moveState);
    }


    /// <summary>
    /// 检查当前单位是否可以在当前游戏模式下行动。
    /// 即时制：只要被选中且非敌人即可。
    /// 回合制：必须是当前回合单位。
    /// </summary>
    private bool CanActInCurrentMode()
    {
        if (GameModeManager.Instance == null)
        {
            return true;
        }

        if (GameModeManager.Instance.CurrentMode == GameMode.TurnBased)
        {
            if (TurnManager.Instance == null)
            {
                return true;
            }

            if (TurnManager.Instance.CurrentTurnUnit != unit)
            {
                return false;
            }

            // 检查是否还有 AP
            UnitActionPoints ap = unit.GetComponent<UnitActionPoints>();
            if (ap != null && ap.IsExhausted())
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 回合制下：AP 耗尽时自动结束当前回合。
    /// 在 Enter() 中调用，确保移动/技能/任意状态回到 Idle 时都能触发。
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

}
