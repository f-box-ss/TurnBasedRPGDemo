---
name: combat-stats-and-buffs
description: >-
  TurnBasedDemo's combat math and status effects: Stat (base + modifiers), UnitStats damage pipeline
  (evasion -> damage scalar -> crit -> armor/MR pool absorption -> HP), ailment application rules,
  XP/level-up, and the BuffManager/BuffEffects/BuffConfigSO lifecycle in both game modes.
  Use when damage numbers look wrong, armor stops absorbing, a debuff never ticks or never expires,
  a buff does not restore its modifier, or you are adding a stat/buff/ailment. Not for skill wiring
  (skill-casting-pipeline) and not for AP (turn-based-flow).
---

# 属性、伤害与 Buff（TurnBasedDemo）

## 1. 属性模型（Stat）

文件：`Assets/Scripts/Stat/Stat.cs`。

- `baseValue`（`[SerializeField]`）+ `modifiers`（`List<int>`，临时修正，可多个来源叠加）。
- `GetValue()` = `baseValue + Σmodifiers`；`GetBaseValue()` 返回不含修正的基准（百分比 Buff 用它）。
- `AddModifier(int)` / `RemoveModifier(int)` 会触发 `onModifierChanged(delta)`；
  **`IncreaseBaseValue(int)`（升级加点）不触发回调**。
- `SetDefaultValue(int)` 只在初始化期使用（`critPower` 在 `Awake` 被强制设为 150）。

`UnitStats`（`Assets/Scripts/Stat/UnitStats.cs`）持有 15 个 `Stat` + 1 个内部 `levelStat`，
组成 `allStats`（供 UI/存档遍历）：

| 组 | Stat |
|---|---|
| 主属性 | `strength` / `agility` / `intelligence` / `vitality` |
| 攻击 | `physicalDamage` / `critPower` / `critChance` |
| 防御 | `maxHealth` / `armor` / `evasion` / `magicResistance` |
| 元素 | `fireDamage` / `iceDamage` / `poisonDamage` / `arcaneDamage` |

派生公式（**全部以代码为准**）：

| 量 | 公式 |
|---|---|
| 最大生命 | `maxHealth.GetValue() * (1 + vitality * 0.10)` |
| 物理伤害标量 | `physicalDamage * (1 + strength * 0.05)` |
| 魔法伤害标量 | 对应元素伤害 `* (1 + intelligence * 0.05)` |
| 暴击率 | `critChance + agility`（百分点） |
| 暴击倍率 | `(critPower + agility * 5) / 100`，默认 `critPower=150` → 1.5× |
| 移动距离基准 | `UnitActionPoints` 用 `agility / 3`（见 `turn-based-flow`） |

`Awake` 里的三处"属性→当前值"联动是隐式契约，改百分比起作用：
- `maxHealth.onModifierChanged` → `currentHealth += round(delta * (1 + vitality*0.10))`，且保底 1。
- `armor.onModifierChanged` → `currentArmorValue += delta`（下限 0）。
- `magicResistance.onModifierChanged` → `currentMagicResistanceValue += delta`（下限 0）。

## 2. 伤害管线（UnitStats.DoDamage）

```
DoDamage(target, category, magicType, applyAilment=true)
 ├─ 1. 闪避判定：Random(0,100) < (target.evasion + Buff 闪避加成)
 │       → 飘字"未命中"，直接 return（不扣护甲、不施加异常）
 ├─ 2. 伤害标量（见上表）
 ├─ 3. 暴击：CanCrit() → CalculateCriticalDamage()（倍率见上表；暴击飘字"暴击 N"）
 ├─ 4. 吸收：
 │     Physic → AbsorbPhysicalDamage：先扣护甲池（1 点伤害 = 1 点护甲）
 │              Chilled 时护甲仅 80% 有效，(1-effectiveness) 的"已挡伤害"穿透到 HP
 │     Magic  → AbsorbMagicDamage：先扣魔抗池
 │     溢出部分 → TakeDamage() → HP 减少 / 非致命进 HurtState / HP=0 → Die()
 └─ 5. 魔法异常（仅 Magic 且非 Arcane 且 elementalDamage > 目标当前 MR，或 MR ≤ 0）：
       Fire→Burning、Ice→Chilled、Poison→Corrosion，由目标 BuffManager.ApplyBuff 施加
```

要点：
- **护甲/魔抗是"护盾池"，不是减伤百分比**：1:1 抵扣，扣完就穿。当前值 `currentArmorValue` /
  `currentMagicResistanceValue` 与上限 `armor.GetValue()` / `magicResistance.GetValue()` 是两回事。
- 护甲/魔抗只在 `Awake` 初始化、以及消耗品 `RestoreArmor/RestoreMagicResistance` 时恢复。
  **`ResetArmorAndResistance()` 虽然存在，但全项目没有任何调用点** —— 不要假设"每回合护甲回满"。
- 命中（吸收了 ≥1 点）就 `TryEnterHurtState()`；暴击/闪避/护甲的飘字分别走
  `FloatingTextManager` 与 `UnitStats.OnAnyDamagePopup`。
- 对**可破坏物**不走这条管线：用 `DestructibleDamage.ApplyInRadius(pos, radius, casterStats, category, magicType)`
  或 `GetDamageValue(category, magicType)` 取标量后交给 `IDamageable.ApplyDamage`。

### 死亡

`Die()`：`isDead=true` → `BuffManager.ClearAllBuffs()` → 切 `deadState` → 护甲/魔抗清零并广播 →
`OnDead` → 敌人死亡给全体存活友方 `GainExp(experienceReward)`。
单位**永不 Destroy**，只切 Dead 状态（碰撞体在 `UnitDeadState` 里关闭）。

### 经验与升级

`GainExp(amount)` 循环扣经验直到不够升级：`GetXPForNextLevel() = baseXPRequirement * level^xpExponent`；
每级 `+1 availableAttributePoints`，并固定 `+20 maxHealth / +5 physicalDamage / +5 全系元素`（见 `LevelUp()`）。
`UseAttributePoint(StatType)` → `stat.IncreaseBaseValue(1)` 并广播 `OnAttributePointsChanged`。

## 3. Buff 系统

三件套：
- `BuffType`（枚举）：`Burning` / `Chilled` / `Shocked` / `Corrosion` / `FalseLife` / `StoneShield` / `None`（末尾，别插队）。
- `BuffInstance`（普通类）：`type`、`remainingDuration`、`initialDuration`（UI 圆环分母）、`sourceUnit`、
  `turnTimer`（即时制累加）、`customData`（onApply/onTick/onRemove 之间传状态）。
- `BuffManager`（挂在 Unit 上，`UnitStats.Awake` 会自动补挂）：持有 `activeBuffs`、
  事件 `OnBuffApplied(BuffType)` / `OnBuffRemoved(BuffType)`，全部效果委托给 `BuffEffects`。

时间模型：**1 回合 = 6 秒**。
- 回合制：`TurnManager.StartCurrentUnitTurn` → `stats.SettleAlimentsEffect()` →
  `BuffManager.SettleTurnEffects()`：**先对每个 Buff `ExecuteTick`，再 `-6s`，再移除到期**（所以第一个回合就会吃到 DOT）。
- 即时制：`GameModeManager.Update` → `UpdateAilmentsRealTime(dt)` → `BuffManager.UpdateRealTime(dt)`：
  每累满 6s 重复一次上述"Tick → 减时长 → 过期"，与技能冷却同一套节奏。
- `isPermanent` 的 Buff 跳过时长扣减（只在死亡/手动移除时消失）。

`ApplyBuff(type, duration=-1, source, initialCustomData)` 行为：
1. `duration < 0` → 取 `BuffEffects.GetDefaultDuration(type)`；用 `GetMaxDuration` 钳制。
2. 先移除 `GetConflicts(type)` 列出的互斥 Buff（静默，不触发事件）。
3. 已存在同类型 → **叠加时长并 clamp 到 maxDuration**，`initialDuration` 同步缩放；
   **不重复执行 `onApply`**（属性修正不会重复加）。
4. 新建时先写入 `initialCustomData`，再 `ExecuteApply`（属性修正），最后广播 `OnBuffApplied`。

其它 API：`RemoveBuff`（触发事件）、`RemoveAllDebuffs`（只清 `isDebuff`）、`ClearAllBuffs`（死亡时用）、
`HasBuff` / `GetBuff` / `ActiveBuffs`、`CheckStoneShieldDepletion()`。

### 效果注册表（BuffEffects）

`Assets/Scripts/Buff/BuffEffects.cs` 是**静态构造的注册表**：
`static BuffEffects()` 里逐个 `LoadBuffConfig(type)`（从 `Resources/BuffConfigs/` 读 `BuffConfigSO`）
→ `ConfigFromSO(so)` → 挂 `onTick/onApply/onRemove` → `Register(type, config)`。

`Config` 字段：`defaultDuration`、`maxDuration`、`conflictsWith`、`onTick/onApply/onRemove`、
`armorEffectiveness`（取所有 Buff 的**最小值**）、`evasionBonus`（**求和**）、`moveDistancePenalty`（取**最大值**）、
`isPermanent`、`isDebuff`、`description`，以及 SO 驱动的数值：
`healthBonus`、`armorBonus`、`magicResistanceBonus`、`armorBonusPercent`、`magicResistanceBonusPercent`、
`armorReductionPercent`、`magicResistanceReductionPercent`、`fireDamagePercent`。

现有六种效果速查：
- `Burning`：Tick 时对自身造成 `施法者.fireDamage * fireDamagePercent` 的直伤（**不走 DoDamage**，不吃护甲）。
- `Chilled`：`armorEffectiveness = 0.8`（护甲仅 80% 有效）。
- `Shocked`：`evasionBonus = +20`。
- `Corrosion`：Tick 时按百分比削减护甲/魔抗（削减值存 `customData`，`onRemove` 原样还原）。
- `FalseLife`：`onApply` 给 `maxHealth` 加修正（自动同步 `currentHealth`）；`onRemove` 时先移除修正再
  `ModifyHealthRaw(half)` 返还一半，净损失 50%。
- `StoneShield`：`onApply` 给护甲/魔抗加固定值（`+20`），受击后由 `CheckStoneShieldDepletion()` 判断
  是否被击穿（对比 `GetValue() - bonus` 与当前值），击穿即移除。

## 4. 不变量与坑

- **伤害是整数**，每步 `Mathf.RoundToInt`；改公式后数值会有 ±1 抖动，属正常。
- 闪避发生在一切之前：被闪避时**不扣护甲**、不施加异常。
- 元素异常只在 `elementalDamage > 目标当前 MR`（或 MR 已 ≤ 0）时施加 —— 这不是"命中就上 debuff"。
- `onApply` 只在首次施加时执行；刷新时长不会重复加属性。**`onRemove` 必须成对还原**
  （用 `customData` 记录实际加了多少，别用常数，因为百分比加成会随目标属性变化）。
- 死亡会 `ClearAllBuffs()`，所以"死亡时 Buff 图标还在"通常是把 `OnDead` 订阅顺序搞错了。
- `maxHealth` 的修正会同步改 `currentHealth`（含 vitality 缩放），所以 FalseLife 是"加血上限 + 等量回血"。
- 护甲/魔抗**不随回合恢复**（见 §2），做"长线耐力战"必须先决定这条规则。
- 属性/等级/经验**目前不进入存档**（`GameData` 只有网格与背包）；要持久化需扩存档，见 `save-load-persistence`。

## 5. 扩展手册

### 新增一个 Buff/Debuff
1. `BuffType` 加枚举值（**加在 `None` 之前**，`None` 保持在末尾以免影响已序列化值）。
2. 创建 `Resources/BuffConfigs/<Type>.asset`（`BuffConfigSO`）：默认/最大时长、互斥、数值、描述。
3. `BuffEffects` 静态构造里加一段注册：
   - 需要属性修正 → 在 `onApply` 里 `stats.xxx.AddModifier(v)`，`onRemove` 里 `RemoveModifier(v)`
     （百分比用 `GetBaseValue()` 算，实际值写进 `customData`）。
   - 需要持续伤害 → `onTick` 里 `stats.TakeDamage(n)`（直伤）或调用 `stats.DoDamage(...)`（走完整管线）。
   - 需要被动数值（护甲有效/闪避/移动惩罚）→ 直接填 `Config` 字段。
4. 施加方：`buffManager.ApplyBuff(type, duration, casterUnit)`；UI 由 `BuffIconDisplay` 自动订阅刷新。
5. 若需要 VFX：在 VFX prefab 上挂 `BuffVFX`，它监听移除事件自毁并有超时兜底。

### 新增一个属性
1. `UnitStats` 加 `public Stat xxx;`（并在 Inspector 赋值），加入 `Awake` 的 `allStats` 列表。
2. 用它的地方全部走 `xxx.GetValue()`；需要"当前值/上限"两套语义就照 `armor` 的模式加
   `currentXxxValue` + `onModifierChanged` 联动。
3. UI（`UnitBottomStatUI` / `UnitStatWorldUI` / `UnitStatTextUI`）与存档都是按名/按列表读的，
   漏改不会编译报错，只会"界面上没有"。

## 6. 验证清单（unityMCP）

- 数值快照：`execute_code` 打印某单位 `GetMaxHealth()`、`physicalDamage.GetValue()`、
  `GetEffectiveCritChance()`、`GetEffectiveCritPower()`、`GetCurrentArmor()/GetMaxArmor()`。
- 伤害推演：手动构造一次 `a.DoDamage(b, DamageCategory.Physic)`，对比 HP/护甲变化是否等于公式。
- Buff 状态：`unit.GetComponent<BuffManager>().ActiveBuffs` 打印 `type / remainingDuration / customData`。
- 运行时：Play 模式下切到即时制观察 6s 节奏；`read_console` 过滤 `Buff` / `UnitStats` 告警。