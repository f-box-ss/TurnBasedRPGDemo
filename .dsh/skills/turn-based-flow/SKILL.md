---
name: turn-based-flow
description: >-
  Owns TurnBasedDemo's dual-mode loop: RealTime <-> TurnBased switching (Tab), action order by
  agility, AP economy (start/挪用/消耗/继承), round advancement, combat start/end detection,
  and the enemy-turn coroutine that drives EnemyAI. Use when a unit gets an extra or missing
  turn, AP is wrong, the end-turn button does nothing, combat does not start or never ends,
  or a new action needs to spend AP. Not for the state machine itself (unit-state-machine)
  and not for AI scoring (enemy-ai-decision).
---

# 回合制流程与行动点（TurnBasedDemo）

两个管理器共同拥有"什么时候轮到谁、能花多少 AP"：
`GameModeManager`（模式门禁）与 `TurnManager`（行动序）。

## 1. 模式与门禁（GameModeManager）

文件：`Assets/Scripts/TurnSystem/GameModeManager.cs`；枚举 `GameMode { RealTime, TurnBased }`。

| 成员 | 语义 |
|---|---|
| `Instance` | 单例；重复实例 `DestroyImmediate` 并告警 |
| `CurrentMode` | 私有 setter，变化时触发 `OnModeChanged(old,new)` |
| `SwitchToTurnBasedMode()` | `CancelAllUnitActions()` → `TurnManager.StartTurnBasedMode()` → 再写 `CurrentMode`（顺序不能反：`OnModeChanged` 订阅者要读到已构建的 turnOrder） |
| `SwitchToRealTimeMode(bool force=false)` | 非 force 时被 `IsAnyFriendlyInCombat()` 拒绝；先写 `CurrentMode` 再 `StopTurnBasedMode()`（避免清理过程中触发回合制逻辑递归） |
| `ToggleMode()` | Tab 键（`Update` 里 `Input.GetKeyDown(KeyCode.Tab)`）与按钮入口 |
| `OnCombatEnd_Handle()` | 订阅 `TurnManager.OnCombatEnd` → `UnitManager.ClearAllCombatState()` → 强制切回即时制 |

即时制下的两件"代偿"由 `GameModeManager.Update` 驱动（回合制下由回合事件驱动）：
- `UnitStats.UpdateAilmentsRealTime(dt)` → Buff 每满 6s 结算一次
- `Skill.UpdateCooldownRealTime(dt)` → 6s = 1 回合冷却

`Start` 里订阅 `OnCombatEnd` 若 `TurnManager.Instance` 尚未就绪，会 1 秒后重试；
两处都失败会 `LogError`（"战斗结束后无法自动切回即时制"）。

## 2. 行动序（TurnManager）

文件：`Assets/Scripts/TurnSystem/TurnManager.cs`。事件：`OnCombatStart` / `OnTurnStarted(Unit)` /
`OnTurnEnded(Unit)` / `OnRoundCompleted` / `OnCombatEnd`。

### 2.1 启动

`StartTurnBasedMode()`：
1. 战斗列表为空（手动 Tab）→ `EnemyAIDetection.TryTriggerCombatFromProximity()` 先探一遍。
2. `BuildTurnOrder()`：**战斗列表非空 → 只取战斗单位；否则只取友方**，按 `agility.GetValue()` 降序。
3. `isInCombat` = 序列中是否有敌人；是则触发 `OnCombatStart`、`FaceEnemiesTowardFriendlies()`、
   显示 `combatBeginUI` 2 秒。
4. 对所有单位 `ap.ResetForNewRound()`（清掉上一场战斗的残留 AP）。
5. `currentTurnIndex = -1` → `AdvanceTurn()`。

### 2.2 推进

`AdvanceTurn()`：
1. `OnTurnEnded(previous)`，清空 `CurrentTurnUnit`。
2. 若 `isInCombat && CheckCombatEnd()` → `OnCombatEnd` 并 **return**（不再推进）。
3. `FindNextAvailableUnit()`：从 `currentTurnIndex` 环形扫描，跳过 null / 死亡 / `CurrentActionPoints <= 0`。
4. 找不到 → `TurnNumber++` → `ResetAllUnitsForNewRound()`（全员 `ResetForNewRound`）→
   `BuildTurnOrder()` → `OnRoundCompleted` → 再找一次；仍没有则告警返回。
5. `StartCurrentUnitTurn()` → `OnTurnStarted(unit)`。

`StartCurrentUnitTurn()` 固定顺序：
1. `stats.SettleAlimentsEffect()`（Buff：先 Tick 再 -6s）；若因此死亡则跳过或继续推进。
2. 遍历 `GetComponents<Skill>()` → `DecrementCooldown()`（回合制冷却按回合减）。
3. `ap.InitializeForTurn()`（**加继承 AP**）。
4. 相机跟随该单位。
5. 非敌人 → `IsPlayerTurn = true` + 自动选中；敌人 → `IsPlayerTurn = false` + `EnemyTurnCoroutine`。

### 2.3 结束

- `EndCurrentTurn()`（按钮/外部）→ `EndCurrentTurnInternal(manualClick: true)`：
  仅当 `isActive && isProcessingTurn`；玩家回合才生效；`isEndingTurn` 防重入 + 0.5s 防连点；
  对当前单位 `ap.DepleteAll()`（**把剩余 AP 存进 carryOverAP**）→ `AdvanceTurn()`。
- 敌人回合协程结束时走 `manualClick: false`，跳过按钮保护。
- AP 自然耗尽也会结束回合：`UnitIdleState.Enter` 与 `UnitMoveState` 走完路径时调用
  `CheckAutoEndTurn()`；**`unit.isMovementInterrupted` 为真时跳过**（借机攻击打断移动，回合不该结束）。

### 2.4 中途触发战斗

`HandleCombatTriggeredDuringTurn()`（由 `EnemyAIDetection.TriggerCombat` 在回合制下调用）：
清空当前单位 `pendingSkill/currentPath` 并强切 Idle → 停敌人协程 → 重建行动序（含新参战单位）→
**不重置 `TurnNumber`、不重置 AP**（避免已行动单位回满）→ 从最高敏捷重新开始。

## 3. AP 经济（UnitActionPoints）

文件：`Assets/Scripts/TurnSystem/UnitActionPoints.cs`。挂在 Unit 上，`[RequireComponent(typeof(Unit))]`。

| 字段/属性 | 默认 | 说明 |
|---|---|---|
| `maxActionPoints` | 6 | 上限，`AddAP` 也受它约束 |
| `startActionPoints` | 4 | 每回合开始恢复到的基础 AP |
| `MoveDistance` | 计算值 | `baseMoveDistance(4) + agility/3 - Buff惩罚`，下限 1；即时制下 = 999 |
| `CurrentMoveRemaining` | — | 声明了但当前逻辑**未使用**（每次移动只扣 1 AP） |

- **一次移动行动固定扣 1 AP**，不管走几格：`ConsumeMove(distance)` 内部就是 `ConsumeAP(1)`；
  能走多远由 `CanMoveDistance(distance)` 用 `MoveDistance` 判定。
- 技能按 `Skill.ActionPointCost` 扣：`ConsumeAP(amount)`（在 `Skill.UseSkill` 里调用）。
- 即时制下 `ConsumeAP` / `ConsumeMove` / `AddAP` 全部**直接 return**（AP 不消耗）。
- `DepleteAll()`：`carryOverAP = CurrentActionPoints` → 清零 → 触发 `OnAPExhausted`。
- `InitializeForTurn()`：`CurrentActionPoints = min(max, start + carryOver)`，用完清零；
  `ResetForNewRound()`：`= start`，**不加继承**（保证 `FindNextAvailableUnit` 能扫到有人）。
- 事件：`OnAPChanged(current,max)`、`OnAPExhausted`。

## 4. 不变量与坑

- **任何消耗行动的动作都必须扣 AP**，否则 `FindNextAvailableUnit` 永远扫得到该单位 → 回合永不结束。
- 回合结束由"没人有 AP"驱动，不是由按钮驱动；按钮只是把当前单位 `DepleteAll` 后提前推进。
- `EndCurrentTurn` 在敌人回合点击无效（`!IsPlayerTurn` 直接 return）。
- 敌人协程会等"回到 IdleState 且 `!EnemyAI.IsOAStunned`"，超时 10s 后放弃该回合 ——
  新增的敌人行为若长时间不回 Idle（例如循环动画状态），会卡住整场战斗。
- `turnOrder` 只包含"战斗单位"或"友方"，两种情形互斥；新单位通过 `Unit.OnUnitSpawn` **追加到末尾**，
  下一轮 `BuildTurnOrder` 才按敏捷重排。
- 战斗结束判定只看 `UnitManager.GetCombatUnitList()`；`UnitManager.OnUnitDied` 会立即
  `CheckAndHandleCombatEnd()`，所以不必等下一回合。
- 模式切换会 `CancelAllUnitActions()`：所有单位 `pendingSkill=null`、`currentPath=null`、强切 Idle。
  切模式前做的"临时状态"不会保留。

## 5. 扩展手册

### 新增"回合开始时生效"的效果
加到 `TurnManager.StartCurrentUnitTurn()` 的固定序列里（注意顺序：异常结算 → 冷却 → AP → 相机 → 分支），
不要另起一个 `Update` 轮询 —— 回合事件是唯一可靠时机。

### 新增"回合结束条件"
改 `CheckCombatEnd()`（只在一方全灭时返回 true 是当前约定）；
若要做"护送/生存 N 回合"，优先在 `AdvanceTurn` 的新回合分支里判定，并复用 `OnCombatEnd` 事件。

### 新增消耗 AP 的技能/动作
1. `Skill.ActionPointCost` 填值，`Skill.UseSkill` 的 `base.UseSkill` 已负责扣 AP 与进冷却。
2. 非 Skill 的自定义动作：入口处 `ap.CanAfford(cost)` → 执行 → `ap.ConsumeAP(cost)`，缺一不可。
3. 即时制下要"免费"，交给 `ConsumeAP` 内部的模式判断即可，不要自己再判一次。

### 调整节奏
`TurnManager.EnemyTurnCoroutine` 里 `SkillCooldownIdleTime`（默认 1s，来自 EnemyAI）控制技能间隔，
末尾 `0.5s` 停顿是给玩家看清敌人状态用的。

## 6. 验证清单（unityMCP）

- 当前模式/当前单位：`execute_code` 读 `GameModeManager.Instance.CurrentMode`、
  `TurnManager.Instance.CurrentTurnUnit?.name`、`TurnManager.Instance.TurnNumber`。
- 行动序：`TurnManager.Instance.GetTurnOrder()` 打印名字 + `agility.GetValue()`，确认降序。
- AP：读某单位 `UnitActionPoints.CurrentActionPoints / MoveDistance / IsExhausted()`。
- 战斗列表：`UnitManager.Instance.GetCombatUnitList()` 是否与 `turnOrder` 一致。
- 运行时日志：Play 模式下 `read_console` 过滤 `TurnManager` / `GameModeManager`。