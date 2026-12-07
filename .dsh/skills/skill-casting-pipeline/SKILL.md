---
name: skill-casting-pipeline
description: >-
  TurnBasedDemo's skill pipeline end to end: the Skill base class contract, chant vs ready-to-attack
  vs cast states, AnimationTrigger events with timer fallback, projectile/AOE/passive variants, and
  the exact checklist for adding a new skill (or a new AI-scored/AI-targeted skill). Use when
  implementing or debugging a skill — wrong target, no damage, double cast, AP/cooldown not applied,
  animation event never fires, passive never triggers. Not for damage formulas and buffs
  (combat-stats-and-buffs) and not for the state machine plumbing (unit-state-machine).
---

# 技能施法链路（TurnBasedDemo）

一个技能 = **一个 `Skill` 子类组件（挂在 Unit 上）+ 一个 `UnitState` 子类（可选）+ 动画事件**。
"点击图标 → 扣 AP/进冷却 → 播动画 → 关键帧结算伤害" 这条链路跨 4 个文件，
改任何一环都要同时看另外三处。

## 1. 类图

| 角色 | 文件 |
|---|---|
| 基类 | `Assets/Scripts/Skill/Skill.cs`（`[RequireComponent(typeof(Unit))]`） |
| 具体技能 | `Skill_MagicMissile` / `Skill_FireBall` / `Skill_Common_SwordSlash` / `Skill_JumpStun` / `Skill_SpinSlash` / `Skill_PoisonBall` / `Skill_FrostRain` / `Skill_FakeHealth` / `Skill_GroupHealing` / `Skill_StoneShield` / `Skill_Adrenaline` / `Skill_Passive_OpportunityAttack` |
| 弹体 | `Projectile`（直线单体）、`Projectile_AOE`（落地范围）、`Projectile_Parabola`（抛物线+腐蚀）、`JumpStunSpike`（地刺）、`FrostRainArea`（持续区域） |
| 状态 | `UnitChantState`、`UnitReadyToAttackState`、`UnitCastXxxState`、`UnitSwordSlashState`、`UnitJumpStunState`、`UnitSpinSlashState` |
| UI | `SkillManager`（单例）→ `SkillSlotUIContainer.RefreshAllSlots()`；`SkillSlotUI`（图标/冷却遮罩/AP 标签）；`HoverTooltip` 读 `GetSkillDescription()` |

## 2. Skill 基类契约

序列化字段（Inspector）：`cooldownRound`、`skillCastDistance`、`skillUI`、`actionPointCost`、
`skillCastDuration`（默认 4s，供 AI 控制节奏）、`damageCategory`(Physic/Magic)、
`magicDamageType`(Fire/Ice/Poison/Arcane)、`slotOrder`、`skillDescription`、`aiSkillValue`(默认 100)。

只读属性：`CurrentCooldown`、`SkillUI`、`SkillCastDistance`、`ActionPointCost`、`SkillCastDuration`、
`SkillDamageCategory`、`SkillMagicDamageType`。

可重写钩子（默认值很重要）：

| 成员 | 默认 | 语义 |
|---|---|---|
| `CanUseSkill(pos)` | 冷却 > 0 → false；AP 不足 → false；`!IsValidCastGridPosition(pos)` → false | 施放前置 |
| `UseSkill(pos)` | 先 `CanUseSkill`，再 `ConsumeAP(actionPointCost)`，再 `currentCooldown = cooldownRound` | **子类必须先调 `base.UseSkill`** |
| `RequiresChanting` | `true` | false → 走 `ReadyToAttackState`（近战/方向/自中心） |
| `RequiresMoveToTarget` | `false` | true → AI 先移动到目标相邻格（近战） |
| `TargetsFriendlies` | `false` | true → 高亮绿色、点击不检测敌人/可破坏物 |
| `IsPassive` | `false` | true → 不进技能槽 UI，事件驱动 |
| `GetCastState()` | `null` | 返回 CastState；null 则直接 `UseSkill` 后回 Idle |
| `GetEffectRadius()` / `GetAoePreviewRadius()` | 0 / -1 | AI 计分与 AOE 预览半径 |
| `IsValidCastGridPosition(pos)` | `DistanceTo(caster) <= skillCastDistance` | 范围判定 |
| `ShowCastRange` / `ClearCastRange` | 红=有敌 / 紫=无敌（友方技能在 ChantState 里改绿） | 复用 `HexCell` 描边 |
| `OnHighlightExtraCells(caster, list)` | 空 | 子类追加预览层（如 AOE 黄色落点） |
| `EvaluateBestAITarget(caster)` | 圆环遍历，敌人数优先、距离次之 | AI 选目标 |
| `GetSkillValue()` | `aiSkillValue` | AI 基础分（可动态重写） |
| `GetSkillDescription()` | 描述 + `GetStatLine()`（AP/冷却/距离） | 悬浮提示 |

冷却双模式：回合制靠 `DecrementCooldown()`（`TurnManager` 在每单位回合开始调用）；
即时制靠 `UpdateCooldownRealTime(dt)`（`GameModeManager.Update` 驱动，**6s = 1 回合**）。
`GetCooldownProgress()` 在即时制下做 6s 窗口内平滑插值，供 UI 遮罩。

## 3. 施法流程（玩家）

1. `SkillSlotUI` 点击 → 设置 `unit.pendingSkill`（`IdleState` 里已清空过旧值）。
2. 按 `RequiresChanting` 进 `UnitChantState` 或 `UnitReadyToAttackState`。
3. **ChantState**：
   - 玩家：每帧 `FaceMousePosition()`、`UpdateAoePreview()`；右键取消（清 `pendingSkill` + `CrossFade("Idle")`）。
   - 左键 `TryCastSkill()`：射线优先级 **敌方 Unit 层 → 可破坏物层 → 地面**（`TargetsFriendlies` 时跳过前两步），
     写入 `unit.pendingCastPosition`。
   - `ExecutePendingCast()`：`IsValidCastGridPosition` 再校验 → 0.25s 转身协程（`FaceTargetThenCast`）→
     有 CastState 就切过去，没有就 `UseSkill` 后回 Idle。
   - 敌人：不显示高亮，`EnemyChantDuration` 2s 后自动 `ExecutePendingCast()`；
     自身目标技能（方向为零向量）会转向最近友方。
4. **ReadyToAttackState**（非吟唱）：`Skill_JumpStun` 走方向矩形预览、`Skill_SpinSlash` 点任意格、
   其余按近战点击索敌；近战会 `postMoveState = swordSlashState` 先移动再斩。
5. **CastState**：`Enter` 订阅 `AnimationTrigger.OnProjectileSpawn / OnAnimationComplete`，
   `Update` 用计时器兜底；`OnProjectileSpawn` 里 `pendingSkill.UseSkill(pendingCastPosition)`
   并用 `hasCastSkill` 防重；`OnAnimationComplete` 回 Idle。
6. `UseSkill` 里生成弹体并绑定回调；伤害在弹体 `OnArrival` 时通过
   `casterStats.DoDamage(targetStats, damageCategory, magicDamageType)` 结算，
   可破坏物另走 `DestructibleDamage.ApplyInRadius(...)`。

## 4. 变体要点

- **近战（SwordSlash）**：`RequiresChanting=false`、`RequiresMoveToTarget=true`、`GetEffectRadius()=0`；
  伤害由 `ExecuteSlashDamage(target, castPos)` 统一结算；`UnitSwordSlashState` 里有
  `if (!unit.isOpportunityAttack) pendingSkill.UseSkill(...)` —— **OA 不扣 AP、不进冷却**。
- **方向（JumpStun）**：世界空间 3 格宽 × `SkillCastDistance` 长的矩形，逐行生成地刺；
  `EvaluateBestAITarget` 被重写为波束搜索。
- **自中心 AOE（SpinSlash）**：点任意网格即执行，`GetEffectRadius` 决定伤害半径。
- **多弹体（PoisonBall）**：对施法者周围 `skillCastDistance` 内每个敌人各发一枚抛物线弹体。
- **持续区域（FrostRain）**：`FrostRainArea` 协程按 tick 伤害，MR 归零时施加 Chilled。
- **友方（FakeHealth / GroupHealing / StoneShield / Adrenaline）**：`TargetsFriendlies=true`，
  被 `UnitChantState` 的高亮与点击逻辑区别对待。
- **被动（OpportunityAttack）**：`IsPassive=true`，`Start` 里订阅 `Unit.OnHexStepMoved`（含"兜底遍历已有敌人"），
  `TurnManager.OnRoundCompleted` 清空 `attackedThisRound`；触发时设 `isOpportunityAttack=true` 并调用
  `swordSlashSkill`，结束后由 `EnemyAI.StartOAStunRecovery()` 恢复移动。

## 5. 不变量与坑

- **`base.UseSkill` 只能被调用一次**：它负责扣 AP 与进冷却。子类重写时若不调 base，技能会白嫖。
  动画事件 + 计时器双通道触发时，用 `hasCastSkill` 这类幂等标志兜住。
- **AP 在 `UseSkill` 里扣，不在状态里扣**；`IdleState`/`MoveState` 的自动结束回合依赖 AP 归零，
  所以"没扣 AP" = "回合不结束"。
- `pendingSkill` 是**全链路共享的临时字段**：`IdleState.Enter` 会清空它；
  `HandleCombatTriggeredDuringTurn`、`CancelAllUnitActions`、`DeadState` 也会清。
  在协程里使用前先捕获局部引用（`UnitChantState` 的 `FaceTargetThenCast` 就是这么做的）。
- **动画事件不是必须的**：CastState 都有计时器兜底（如 MagicMissile：1.0s 生成 / 2.0s 收尾）。
  改动画长度时要同步这两个常量，否则"动画还没到关键帧弹体就飞了"。
- `AnimationTrigger` 的 `UnityEvent` 是**运行时动态 AddListener** 的，Inspector 里应保持 0 个持久监听。
- 可破坏物有两套伤害系统：单位走 `UnitStats.DoDamage`，可破坏物走 `DestructibleDamage`
  （`IDamageable`）。只写一半 = "打人掉血、打箱子无反应"。
- AI 只考虑 `skill.enabled == true` 的技能；用 Inspector 勾掉技能组件即可"禁用"，
  不要靠冷却/AP 之外的手段屏蔽。
- `SkillSlotUI` 的图标来自 `skillUI`，排序来自 `slotOrder`（技能书习得的自动排末尾）。

## 6. 扩展手册：新增一个技能（照此顺序做，不会漏）

1. **数据**：新建 `Assets/Scripts/Skill/Skill_Xxx.cs`，继承 `Skill`；
   在 Inspector 填 `skillUI`、`actionPointCost`、`cooldownRound`、`skillCastDistance`、
   `damageCategory` / `magicDamageType`、`skillDescription`、`slotOrder`、`aiSkillValue`。
2. **行为**：重写 `UseSkill(Vector3 pos)`，**第一行 `base.UseSkill(pos)`**，
   然后生成弹体/直接结算；单位伤害用 `casterStats.DoDamage(...)`，
   可破坏物用 `DestructibleDamage.ApplyInRadius(...)`。
3. **施法形态**：按需重写 `RequiresChanting`、`RequiresMoveToTarget`、`TargetsFriendlies`、
   `GetEffectRadius`、`OnHighlightExtraCells`、`GetSkillDescription`。
4. **状态（可选）**：需要专属动画时新建 `UnitCastXxxState`（照 `UnitCastMagicMissileState` 抄），
   并在 `Skill.GetCastState()` 返回它、在 `Unit.Awake` 注册字段与 Animator Bool。
5. **动画**：Animator 加同名 Bool/过渡；需要关键帧时在动画上挂 `AnimationTrigger` 的
   `TriggerProjectileSpawn` / `TriggerAnimationComplete` 事件。
6. **AI**：若技能需要特殊寻敌，重写 `EvaluateBestAITarget`（返回 `EnemyAISkillTarget`）；
   方向/自中心类技能还要在 `UnitReadyToAttackState` 与 `EnemyAI` 的分支里放行。
7. **技能书（可选）**：`ItemData_SkillBook` 通过反射按类名查找并 `enabled = true`，
   所以类名就是"技能名"，重命名会断掉技能书。
8. **注册**：把 `Skill_Xxx` 组件加到 `Unit.prefab` / `UnitEnemy.prefab`（或运行时 AddComponent），
   `SkillManager.RefreshSkillUI()` 会自动读到。

## 7. 验证清单（unityMCP）

- 组件在位：`execute_code` 读 `unit.GetComponents<Skill>()` 打印类名 / `enabled` / `CurrentCooldown` / `ActionPointCost`。
- 动画参数：读 `unit.anim.parameters`，确认 CastState 用的 Bool 与动画事件方法名存在。
- 目标判定：直接调 `skill.IsValidCastGridPosition(worldPos)` 与 `CanUseSkill(worldPos)` 看返回值。
- 运行时：Play 模式下 `read_console` 过滤技能类名；AI 会打印
  `[AI] ... TakeTurn: 选中技能=..., score=...`，可据此判断评分是否合理。