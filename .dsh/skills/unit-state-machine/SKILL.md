---
name: unit-state-machine
description: >-
  TurnBasedDemo's lightweight unit state machine: UnitState/UnitStateMachine, the 17 states
  constructed in Unit.Awake, Animator bool/trigger contracts, Enter/Exit cleanup duties, and how
  states chain (Idle -> Chant/ReadyToAttack/Cast/Move -> Idle, Hurt, Dead). Use when adding a new
  state or animation, a unit is stuck / animates the wrong clip / never returns to Idle, or a
  state leaks highlights, listeners or pending fields. Not for what each skill does
  (skill-casting-pipeline) and not for turn order (turn-based-flow).
---

# 单位状态机（TurnBasedDemo）

`Unit` 上是**手写状态机**，不是 Animator 驱动的逻辑：Animator 只负责表现，
`UnitState` 的 C# 对象负责逻辑。两者靠"同名 Bool 参数"对齐。

## 1. 骨架

| 类 | 文件 | 说明 |
|---|---|---|
| `UnitState` | `Assets/Scripts/UnitStates/UnitState.cs` | 抽象基类（普通 C# 类）：持 `unit` / `stateMachine` / `animBoolName` |
| `UnitStateMachine` | `Assets/Scripts/UnitStates/UnitStateMachine.cs` | `Initialize(state)` / `ChangeState(state)`，`currentState` 只读 |
| `Unit` | `Assets/Scripts/Unit/Unit.cs` | `Awake` 里 new 出全部状态对象，`Update` 里只调 `currentState.Update()` |
| `AnimationTrigger` | `Assets/Scripts/UnitStates/AnimationTrigger.cs` | 挂 Animator 同物体，暴露两个 `UnityEvent`，由 Animation Event 调用 |

基类行为：
- `Enter()`：若 `unit.anim` 非 null，先 `anim.enabled = true`（防被意外禁用），再 `SetBool(animBoolName, true)`。
- `Exit()`：`SetBool(animBoolName, false)`。
- `Update()`：空，子类重写。

`ChangeState` 有 null 保护：`currentState == null`（忘了 `Initialize`）或新状态为 null 都会 `LogError` 并 return。
切换顺序固定为 `current.Exit()` → 赋值 → `new.Enter()`；**在 `Enter` 里再次 `ChangeState` 会重入**，
需要"进入即切换"时必须用协程（参考 `UnitChantState.FaceTargetThenCast`）。

## 2. 状态清单（`Unit.Awake` 中的构造顺序 + Animator Bool 名）

| 字段 | 类 | Anim Bool |
|---|---|---|
| `idleState` | `UnitIdleState` | `Idle` |
| `moveState` | `UnitMoveState` | `Move` |
| `chantState` | `UnitChantState` | `Chant` |
| `readyToAttackState` | `UnitReadyToAttackState` | `ReadyToAttack` |
| `castMagicMissileState` | `UnitCastMagicMissileState` | `CastMagicMissile` |
| `castFireBallState` | `UnitCastFireBallState` | `CastFireBall` |
| `castFakeHealthState` | `UnitCastFakeHealthState` | `CastFakeHealth` |
| `castGroupHealingState` | `UnitCastGroupHealingState` | `CastGroupHealing` |
| `castStoneShieldState` | `UnitCastStoneShieldState` | `CastStoneShield` |
| `castPoisonBallState` | `UnitCastPoisonBallState` | `CastPoisonBall` |
| `castFrostRainState` | `UnitCastFrostRainState` | `CastFrostRain` |
| `castAdrenalineState` | `UnitCastAdrenalineState` | `CastAdrenaline` |
| `spinSlashState` | `UnitSpinSlashState` | `SpinSlash` |
| `swordSlashState` | `UnitSwordSlashState` | `SlashSword`（注意不是 `SwordSlash`） |
| `jumpStunState` | `UnitJumpStunState` | `JumpStun` |
| `hurtState` | `UnitHurtState` | `Hurt`（用 Trigger，不继承 base.Enter） |
| `deadState` | `UnitDeadState` | `Dead`（用 Trigger，不继承 base.Enter） |

`Unit.Start` 里 `stateMachine.Initialize(idleState)`，随后触发 `Unit.OnUnitSpawn`。

## 3. 主流程

```
Idle ──点地面/寻路──> Move ──走完──> postMoveState ?? Idle
Idle ──点技能槽──> Chant（需吟唱）/ ReadyToAttack（非吟唱、方向、自中心AOE）
Chant ──左键确认──> CastXxx（或直接 UseSkill）──动画事件/计时──> Idle
Chant ──右键──> Idle（清 pendingSkill + CrossFade("Idle")）
ReadyToAttack ──左键/ 敌人自动──> SwordSlash / JumpStun / SpinSlash ──> Idle
任意 ──非致命伤害──> Hurt（0.5s 计时）──> Idle
任意 ──HP=0──> Dead（永久，不 Destroy）
Move ──OnHexStepMoved 被 OA 拦截──> Idle（等 ResumeMovement）
```

## 4. 各状态的职责边界

- **`UnitIdleState`**：玩家点击入口。门禁顺序：`isSelected` → `!isEnemy` → `CanActInCurrentMode()`
  （回合制必须是 `CurrentTurnUnit` 且 AP 未耗尽）→ 非 UI 点击 → 地面射线 → 目标格 `walkable` →
  若命中 `ItemObject` 层或 `DeadUnit` 层则**让行**（拾取/搜刮优先）→ A* 寻路 →
  回合制下 `CanMoveDistance` / `ConsumeMove` → 设 `currentPath/pathIndex=1/targetPosition` → `MoveState`。
  `Enter` 里会 `pendingSkill = null` 并 `CheckAutoEndTurn()`（`isMovementInterrupted` 时跳过）。
- **`UnitMoveState`**：见 `hexgrid-navigation` 第 4.2 节；只管位移与到达，不管技能。
- **`UnitChantState`**：吟唱/选目标；玩家每帧朝向鼠标、刷新 AOE 预览、右键取消；
  敌人则在 2s（`EnemyChantDuration`）后自动施放。确认目标后走 0.25s 转向协程再进 CastState。
- **`UnitReadyToAttackState`**：非吟唱技能的"就绪/索敌"态。**内部用 `is` 硬编码了三种技能**：
  `Skill_JumpStun`（方向矩形预览）、`Skill_SpinSlash`（自中心 AOE）、其余按近战点击索敌处理。
  近战会在索敌后把路径与 `postMoveState = swordSlashState` 交给 MoveState。
- **`UnitCastXxxState`**：动画驱动的一次性施法。统一模式：
  `Enter` 缓存 `AnimationTrigger` 并 `AddListener(OnProjectileSpawn / OnAnimationComplete)`，
  `Update` 用计时器兜底（动画事件没配也能跑），`Exit` 移除监听。
  典型：`UnitCastMagicMissileState` 里 1.0s 生成弹体、2.0s 收尾，`hasCastSkill` 防重复施放。
- **`UnitHurtState` / `UnitDeadState`**：**不调用 `base.Enter()`**，改用 `SetTrigger`。
  原因写在注释里：`SetBool` 配合 Animator 的 `AnyState → Dead` 过渡会导致抽搐/死循环。
  `DeadState` 还会清选中、关碰撞体、清 `pendingSkill/pendingSkillTarget/postMoveState`、
  启用 `DeadEnemyLootInteraction`。

## 5. 不变量与坑

- **状态对象是普通 C# 类**：没有 `Update` 自动调用、没有 `Destroy`、没有序列化；
  生命周期完全由 `Unit.Update` → `currentState.Update()` 驱动。别在状态里用 `StartCoroutine` 之外
  的 MonoBehaviour 特性（协程需 `unit.StartCoroutine`）。
- **Animator Bool 名必须逐字一致**，否则只是静默无动画（`SetBool` 对不存在的参数不报错）。
  新状态同时要在 Animator Controller 里加 Bool 与过渡，否则"逻辑走了、画面不动"。
- `Hurt` / `Dead` 用 Trigger：**不要**再在 `Exit` 里 `SetBool(false)`，也不要给它们配
  `AnyState` 无条件过渡。
- `ReadyToAttackState` 的**类型硬编码**是扩展陷阱：新增方向类/自中心类技能时，必须同步改这里
  （以及 `EnemyAI` 的分支），否则只能落到"近战索敌"分支。
- 状态切换后残留字段（`pendingSkill`、`highlightedCells`、事件监听）会造成"下一回合莫名施法"
  或"高亮不消失"。约定：`Enter` 清理入口状态，`Exit` 清理视觉与订阅。
- 单位**永不 Destroy**：死亡只切 `DeadState`。任何"死亡后是否还在列表里"的判断都要用
  `UnitStats.GetWhetherUnitDead()`，不能靠 `null`。
- 移动与旋转的最终修正要放 `LateUpdate`：`Animator.WriteTransforms` 在 `Update` 之后覆盖
  `transform.rotation`（`EnemyAI.LateUpdate` 就是为此存在）。

## 6. 扩展手册：新增一个状态

1. 新建 `Assets/Scripts/UnitStates/UnitXxxState.cs`，继承 `UnitState`，实现 `Enter/Update/Exit`。
2. `Unit` 加字段 `public UnitXxxState xxxState;`，并在 `Awake` 中 **在 `hurtState/deadState` 之前**
   `xxxState = new UnitXxxState(this, stateMachine, "XxxAnimBool");`。
3. Animator Controller 加同名 Bool 与进出过渡（Trigger 类型则用 Trigger）。
4. 在触发处 `stateMachine.ChangeState(unit.xxxState)`；若要"动作结束自动回 Idle"，
   在 `Update` 里计时或监听 `AnimationTrigger.OnAnimationComplete`。
5. 若该状态会消耗 AP/结束回合，参考 `UnitMoveState.CheckAutoEndTurn` 的调用位置，
   在"动作真正结束"的分支里调用，不要放在 `Enter`。
6. 若该状态会被 OA/战斗中断：在 `TurnManager.HandleCombatTriggeredDuringTurn` 与
   `GameModeManager.CancelAllUnitActions` 的清理里确认能安全退出。

## 7. 验证清单（unityMCP）

- 当前状态：`execute_code` 读 `unit.stateMachine.currentState.GetType().Name`。
- Animator 参数是否齐全：读 `unit.anim.parameters`（Bool/Trigger 名），与上表比对。
- 卡住排查：Play 模式下 `read_console` 过滤 `UnitStateMachine` / `ChangeState`；
  打开 `UnitIdleState.DebugGroundClick = true` 可以看到每次点击被哪一条门禁拦下。
- 残留监听：`AnimationTrigger` 上的 `OnProjectileSpawn` 持久监听数应为 0（运行时由 CastState 动态加/减）。