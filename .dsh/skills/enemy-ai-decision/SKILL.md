---
name: enemy-ai-decision
description: >-
  TurnBasedDemo's enemy AI: proximity detection that starts combat, per-skill target evaluation,
  the global score formula, movement scoring/execution, the enemy-turn coroutine contract, OA stun
  recovery, and the LateUpdate facing lock. Use when enemies stand still, choose the wrong skill,
  run into walls, never end their turn, face the wrong way mid-cast, or you are adding an
  AI-usable skill or tuning AI aggressiveness. Not for turn order (turn-based-flow) and not for
  damage/buff math (combat-stats-and-buffs).
---

# 敌人 AI 决策（TurnBasedDemo）

`EnemyAI` 只是入口与评分；**技能寻敌在 `Skill.EvaluateBestAITarget`，移动评分在
`EnemyAIMoveEvaluator`，探测在 `EnemyAIDetection`**。三处都可能需要同步改。

## 1. 文件与职责

| 文件 | 角色 |
|---|---|
| `Assets/Scripts/EnemyAI/EnemyAI.cs` | 组件：即时制探测、回合制 `TakeTurn`、技能全局评分、LateUpdate 朝向锁、OA 僵直 |
| `Assets/Scripts/EnemyAI/EnemyAIDetection.cs` | 静态：探测友方、标记战斗单位、触发战斗 / 中途参战 |
| `Assets/Scripts/EnemyAI/EnemyAIMoveEvaluator.cs` | 静态：移动候选评分、执行移动、回退推进 |
| `Assets/Scripts/EnemyAI/EnemyAITypes.cs` | `EnemyAISkillTarget`（寻敌结果）、`ScoredAction`（候选行动） |
| `Assets/Scripts/Skill/Skill.cs` | `EvaluateBestAITarget` / `GetSkillValue` 的默认实现 |

Inspector 可调：`detectionRange`(5)、`targetEnemyBonus`(50)、`distancePenalty`(10)、
`moveBaseScore`(100)、`oaRecoveryTime`(1.5s)、`skillCooldownIdleTime`(1s)。

## 2. 探测与战斗触发（EnemyAIDetection）

- `EnemyAI.Update`：单位死亡 / 已在战斗中 → 跳过；否则
  `DetectFriendlyInRange(unit, detectionRange)` 用 `DistanceTo`（单元格数）判断，
  命中就 `TriggerCombat(unit, detectionRange)`。
- `MarkCombatUnits`：把**触发者周围 `detectionRange * 2`** 内的所有存活单位标记
  `isInCombat = true` 并 `UnitManager.AddToCombatList`。这个"2 倍范围"决定了谁进 `turnOrder`。
- `TriggerCombat`：
  - 即时制 → `GameModeManager.SwitchToTurnBasedMode()`（完整启动）。
  - 已在回合制（和平 Tab 后走进探测圈）→ `TurnManager.HandleCombatTriggeredDuringTurn()`
    （重建行动序、不重置 AP/回合数）。
- `TryTriggerCombatFromProximity()`：手动 Tab 进回合制且战斗列表为空时的补扫。

**注意**：探测与朝向都用 `Unit.currentGridPos`，不是 `transform.position`；
单位在移动途中 `currentGridPos` 只在到达路径点时更新（见 `hexgrid-navigation` 4.2），
所以"擦身而过没触发"通常是移动粒度问题，不是距离公式错。

## 3. 回合制决策（`TakeTurn`）

```
TakeTurn(unit)
 ├─ 0. IsOAStunned 或 AP 耗尽 → return（本回合什么都不做）
 ├─ 1. EvaluateBestSkill(ap)：
 │      for each Skill（跳过 !enabled / 冷却中 / AP 不够）：
 │          target = skill.EvaluateBestAITarget(unit)   // 技能自述寻敌
 │          if (!target.isValid) continue
 │          score = skill.GetSkillValue()
 │                  + target.enemyTargetCount * targetEnemyBonus
 │                  - target.pathDistance    * distancePenalty
 │      取最高分 → 写 unit.pendingSkill / pendingCastPosition（+ pendingSkillTarget）
 │      RequiresChanting ? → chantState : → readyToAttackState
 ├─ 2. 无技能 → EnemyAIMoveEvaluator.EvaluateBestMove(...) → ExecuteMove
 └─ 3. 移动也失败 → MoveTowardNearestEnemy（部分移动，最多 MoveDistance 步）
```

- **技能不在 `EnemyAI` 里判类型**：寻敌完全由 `Skill.EvaluateBestAITarget` 负责
  （默认圆形范围：范围内敌人数最多、平局取最近）。要加"矩形波束/多弹体/自身增益"的 AI 行为，
  重写该虚方法并返回 `EnemyAISkillTarget`（`isValid`、`castWorldPosition`、`targetUnit`、
  `enemyTargetCount`、`pathDistance`）。
- `GetSkillValue()` 默认返回 Inspector 的 `aiSkillValue`，可动态重写
  （例如 Adrenaline 在 AP 未满时返回极高值，实现"优先自我增益"）。
- 进入 `readyToAttackState` 时 `pendingSkillTarget` 可能为 null（方向/自中心 AOE 正常如此），
  `UnitReadyToAttackState` 里有对应的 AI 分支（`ExecuteAIAction` / `ExecuteAIMeleeSkill`）。

## 4. 移动评分（EnemyAIMoveEvaluator）

候选集：`GetCellsInRange(unitPos, ap.MoveDistance, walkableOnly: true)`，逐个跳过当前格、
被存活单位占据的格、`FindPath` 失败或路径超预算的格。评分：

- 已进入可用技能最短射程（`GetShortestUsableCastRange`）：
  `score = 1000 - pathDist` —— **够得着就少走**，避免贴脸。
- 尚未进入射程：`score = moveBaseScore + (推进格数 * 100) - (pathDist * distancePenalty)`。

`ExecuteMove`：重新 `FindPath` → `ap.ConsumeMove(steps)`（=1 AP）→ 设 `currentPath/pathIndex=1` →
`ChangeState(moveState)`。注意 `EvaluateBestMove` 收到的 `_targetEnemyBonus` **当前未使用**。

## 5. 回合协程与僵直（TurnManager 侧配合）

`TurnManager.EnemyTurnCoroutine`：
1. `yield return null` 让 UI 刷新。
2. `while (!ap.IsExhausted())`：记录 `stateBefore` → `TakeTurn` → 若前后都是 `IdleState`
   **直接 break**（说明没有可执行行动）。
3. 否则等回 `IdleState` 且 `!IsOAStunned`，**超时 10s 放弃**。
4. 等 `EnemyAI.SkillCooldownIdleTime`（1s）再下一轮；循环结束停 0.5s 后
   `EndCurrentTurnInternal(manualClick: false)`。

借机攻击（OA）相关：
- `Skill_Passive_OpportunityAttack` 命中后调 `EnemyAI.OnOpportunityAttacked()` →
  `IsOAStunned = true` + 强切 Idle（阻止协程继续 `TakeTurn`）。
- OA 动画结束调 `StartOAStunRecovery()` → 等 `oaRecoveryTime`(1.5s) → `IsOAStunned = false` →
  `unit.isMovementInterrupted = false` → `unit.ResumeMovement()`。
- 异常路径（如 `swordSlashSkill` 未赋值）调 `CancelOAStun()` 立即恢复，防止永久卡死。

## 6. 朝向锁（为什么在 LateUpdate）

`EnemyAI.LateUpdate`：`unit.pendingSkill != null`（吟唱/施法期间）时每帧
`FaceNearestFriendly()`（`Quaternion.LookRotation`，Y=0）。

原因：`Animator.WriteTransforms` 在 `Update` **之后**、`LateUpdate` **之前**写
`transform.rotation`。放在 `Update` 会被动画覆盖，表现为施法瞬间 180° 闪转。
同理，`UnitChantState` 自己也有 0.25s 的转身协程负责"起手朝向"，
两者分工：起手转向在状态里，稳态朝向锁在 AI 的 LateUpdate。

## 7. 不变量与坑

- AI **不消耗额外 AP**：技能 AP 在 `Skill.UseSkill` 扣、移动 AP 在 `ExecuteMove` 扣；
  新增 AI 行动若忘记扣，敌人会无限行动（`EnemyTurnCoroutine` 靠 AP 耗尽退出）。
- `TakeTurn` 连续两次返回 Idle 会让协程 break —— 想让 AI"待机但结束回合"是允许的，
  但会让该回合空白。
- `EvaluateBestSkill` 只遍历 `GetComponents<Skill>()`：技能组件被 `enabled=false` 即视为不可用。
- AI 的寻敌用 `currentGridPos`；单位尚未初始化网格坐标（`Start` 之前）时 `DistanceTo` 结果无意义。
- 改 `detectionRange` 会同时放大参战范围（×2），容易"打一个来一群"。
- OA 僵直期间 AI 完全不决策，`TurnManager` 协程在等；超时 10s 是最后保险。

## 8. 扩展手册

### 让新技能被 AI 正确使用
1. 重写 `Skill.GetSkillValue()`（静态分）或让 `EvaluateBestAITarget` 返回合理的
   `enemyTargetCount` / `pathDistance` / `castWorldPosition`。
2. 方向/自中心类技能要同时在 `UnitReadyToAttackState.ExecuteAIAction` 的分支里放行
   （那里用 `is Skill_JumpStun` / `is Skill_SpinSlash` 硬编码）；否则会走进近战索敌分支。
3. 需要在施法期间保持朝向的，无需额外处理：`pendingSkill != null` 即被 LateUpdate 接管。

### 调 AI 行为倾向
- 更爱用技能：调高 `Skill.aiSkillValue` 或 `targetEnemyBonus`。
- 更愿意走位/风筝：调高 `moveBaseScore`，或降低 `distancePenalty`。
- 更早参战：调大 `detectionRange`（注意 ×2 的参战半径）。
- 想让 AI 优先自增益：在对应 Skill 里重写 `GetSkillValue()` 返回条件分（参考 Adrenaline）。

### 新增 AI 行为（非技能/非移动）
`TakeTurn` 是唯一入口；新增分支请在 `EvaluateBestSkill` 之前插入，并明确"消耗什么 AP"，
否则协程无法收敛。若行为需要多帧，走状态机（`unit-stateMachine.ChangeState(...)`），
让 `EnemyTurnCoroutine` 的"等回 Idle"机制自然接管。

## 9. 验证清单（unityMCP）

- 敌人状态：`execute_code` 打印 `unit.GetComponent<EnemyAI>().IsOAStunned`、
  `unit.stateMachine.currentState.GetType().Name`、`UnitActionPoints.CurrentActionPoints`。
- 评分回放：Play 模式下 `read_console` 过滤 `[AI]`，日志会打印
  `选中技能 / targetUnit / castPos / score`。
- 战斗列表：`UnitManager.Instance.GetCombatUnitList()` 是否包含预期参战单位。
- 卡住排查：看 `TurnManager` 的 `EnemyTurnCoroutine: 等待 xxx 回到 IdleState 超时 (10s)` 告警。