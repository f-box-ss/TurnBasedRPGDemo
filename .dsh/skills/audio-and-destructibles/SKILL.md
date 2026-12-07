---
name: audio-and-destructibles
description: >-
  TurnBasedDemo's two supporting systems: AudioManager (scene/combat/victory music, dual AudioSource
  crossfade, DontDestroyOnLoad) and destructible props (IDamageable, DestructibleObject, DestructibleDamage
  radius queries, the "DestructibleObject" layer contract, and how pathfinding/skills consume them).
  Use when music does not switch or restarts, victory jingle hangs, a crate takes no damage or is not
  blocking movement, or you are adding a destructible/sound cue. Not for unit damage math
  (combat-stats-and-buffs) and not for skill wiring (skill-casting-pipeline).
---

# 音频与可破坏物（TurnBasedDemo）

两个"外围但会咬人"的系统：音乐只有**背景乐**（没有 SFX 层），可破坏物是**第二套伤害系统**
（不走 `UnitStats` 管线）。两者都靠**约定**（场景名 / 层名）工作，约定错就静默失效。

## 1. 音频（AudioManager）

文件：`Assets/Scripts/Audio/AudioManager.cs`，单例 + `DontDestroyOnLoad`。

- 两个 `AudioSource` 在 `Awake` 里 `AddComponent` 创建（`sourceA/sourceB`），所以**场景资产里它们是 null**，
  Inspector 显示未赋值属正常。
- Inspector：`menuMusic` / `normalMusic` / `battleMusic` / `victoryMusic`、`crossfadeDuration`(1s)、`musicVolume`(0.7)。
- `Start`：订阅 `SceneManager.sceneLoaded` → `TrySubscribeTurnManager()`（**先解绑再绑定**，幂等）→
  按当前场景放乐。
- 场景映射（硬编码字符串）：
  - `"MainMenu"` → `menuMusic`（立即切，不交叉）
  - 其它任何场景 → `normalMusic`
- 战斗联动：`TurnManager.OnCombatStart` → `battleMusic`（交叉淡入、循环）；
  `OnCombatEnd` → `VictoryMusicSequence()`：立即切 `victoryMusic`（**不循环**）→ 等 `clip.length`
  （未赋值则兜底等 3s）→ `currentMusic = null` 重置（否则会被"同曲跳过"逻辑吞掉）→ 交叉淡回 `normalMusic`。
- 交叉淡入：新曲进闲置 source、旧曲在活跃 source 上淡出，`Time.unscaledDeltaTime` 计时
  （暂停 `timeScale=0` 时也能正常过渡），结束后交换 `isUsingSourceA`。
- 防重：`PlayMusic` 里 `_clip == currentMusic` 直接 return，避免同一首被重头播。
- 切场景时 `OnSceneLoaded` 会停掉进行中的胜利协程，防止跨场景串音。

### 坑
- **没有 SFX 系统**：打击/技能音效需要自己挂 `AudioSource` 或用别的方式，`AudioManager` 不管。
- 新增场景默认播放**探索音乐**；要特殊化就得改 `PlayMusicForScene` 的分支。
- `MainMenu` 场景里没有 `TurnManager` → 订阅跳过（`TrySubscribeTurnManager` 静默 return），
  这也是为什么"主菜单听不到战斗音乐"是正常的。
- 音乐片段为 null 时静默跳过（不报错），排查"没声音"先看 Inspector。
- 胜利序列依赖 `victoryMusic.length`；换成无长度信息的流式音频会立刻切回探索乐。

## 2. 可破坏物（第二套伤害系统）

### 两类目标，两条管线

```
单位 Unit        → UnitStats.DoDamage(...)   ：闪避 → 暴击 → 护甲/魔抗池 → 异常
可破坏物 IDamageable → DestructibleDamage.* / IDamageable.ApplyDamage(float)
                                              ：无闪避、无暴击、无护甲、无异常
```

| 类型 | 文件 | 说明 |
|---|---|---|
| `IDamageable` | `DestructibleObject/IDamageable.cs` | 只有 `void ApplyDamage(float damage)` |
| `DestructibleObject` | `DestructibleObject/DestructibleObject.cs` | **`namespace IndieKit`**；`health`（默认 1）+ `DebrisPrefab`；`health <= 0` 时生成碎片并 `Destroy(gameObject)` |
| `DestructibleDamage` | `DestructibleObject/DestructibleDamage.cs` | 静态工具：按世界位置/半径找 `IDamageable` 并结算 |

`DestructibleObject` 实际只有 **health + 碎片**：没有护甲、没有销毁阈值，
`CLAUDE.md` 里写的"HP + 护甲 + 销毁阈值"与代码不符，以代码为准。

### 层约定（最容易静默失效的点）

`DestructibleDamage.DestructibleMask` 用 `LayerMask.GetMask("DestructibleObject")` **懒解析并缓存**。
- 层不存在 → 掩码 0 → `HasDestructibleAt` 恒 false、`ApplyInRadius` 什么都不打、
  **寻路也不再被可破坏物阻挡**。全链路静默降级，只有"箱子打不烂 / 挡不住路"这一个症状。
- 所以新建可破坏物时**必须把 Collider 所在物体放到 `DestructibleObject` 层**；
  改了层名（Project Settings）也要同步改 `DestructibleLayerName` 常量。
- 查询用 `Physics.OverlapSphereNonAlloc` + 64 容量静态缓冲、`QueryTriggerInteraction.Collide`；
  单次重叠超过 64 个碰撞体会被截断（密集箱子阵要注意）。

### API

```csharp
DestructibleDamage.HasDestructibleLayer           // 场景里是否有该层
DestructibleDamage.HasDestructibleAt(center, r)   // 该处是否有可破坏物（技能目标合法性 / 寻路阻挡）
DestructibleDamage.ApplyInRadius(center, r, dmg)  // 单中心范围伤害
DestructibleDamage.ApplyInRadius(center, r, casterStats, category, magicType) // 按施法者属性算伤害
DestructibleDamage.ApplyAtCenters(centers[], perCenterRadius, ...)            // 多中心（AOE 各格），跨中心去重
```

去重规则：`GetComponentInParent<IDamageable>()` 归一化到上层对象（一个箱子可能有多个碰撞体），
多中心之间共享同一个 `HashSet<IDamageable>`，**边界处的可破坏物只吃一次伤害**。

### 谁在用

| 消费者 | 用法 |
|---|---|
| `HexPathfinding.IsBlockedByDestructible` | 用 `hexSize * 0.5` 半径判断格子被占 → 该格不可通行（每次 `FindPath` 现算，销毁后自动解除） |
| `Skill_MagicMissile` / `Skill_Common_SwordSlash` | `HasDestructibleAt` 决定"这算不算合法目标" |
| `UnitChantState` / `UnitReadyToAttackState` | 点击射线里优先识别可破坏物，取其所在格中心作为施法点 |
| `Projectile_AOE` / `Projectile_Parabola` | 落地时 `ApplyAtCenters` 对覆盖格结算 |
| `JumpStunSpike` / `FrostRainArea` | 逐格/每 tick `ApplyInRadius` |
| `Skill_FireBall` / `Skill_MagicMissile` / `Skill_SpinSlash` / `Skill_Common_SwordSlash` | 技能自身结算时一并调 |

**新增技能必须同时调 `DestructibleDamage`**，否则就是"打人掉血、打箱子没反应"。
伤害值用 `casterStats.GetDamageValue(damageCategory, magicType)`（**不含暴击**）；
想要暴击可暴击箱子，需要自己算完再传 float。

### 坑
- 箱子被销毁是**立刻 `Destroy`**（无消散动画），碎片是独立实例、不随父级缩放以外做任何继承；
  想做成"可破坏→变障碍残骸"要自己加状态。
- 单位走到一半时箱子被打掉：路径是下一次 `FindPath` 才重算，当前 `currentPath` 不会自动变短/变长。
- `HexPathPreview` 的预览同理，要等下一次悬浮刷新。
- `DestructibleObject` 销毁后格子不再被阻挡，但 `UnitManager.IsCellOccupied` **从不包含箱子**
  （它只查单位），所以箱子的阻挡只存在于寻路这一层 —— 不要指望"箱子挡子弹/挡选中"。
- `ApplyInRadius` 的两个 `UnitStats` 重载里有一个已标 `[Obsolete]`（用 `GetTotalDamageValue`），
  新代码请用带 `DamageCategory/MagicDamageType` 的版本。

## 3. 扩展手册

### 新增一种可破坏物
1. 复制一个箱子 prefab：Collider + 放 **`DestructibleObject` 层** + 挂 `DestructibleObject`
   （设 `health`、`DebrisPrefab`）。
2. 若需要特殊逻辑（掉落、连锁爆炸），实现 `IDamageable` 的新类或继承现有类，
   但**保持层与 `GetComponentInParent<IDamageable>` 约定**。
3. 确认路径会挡住它（`HexPathfinding` 自动生效）与技能能选中它（`HasDestructibleAt`）。

### 新增一段音乐/音效
- 背景乐：加 `AudioClip` 字段 + 在 `PlayMusicForScene` / `OnCombatStart` / 胜利序列里 `PlayMusic(...)`。
  注意先想清楚"会不会和 `normalMusic` 互相打断"，胜利序列的 `currentMusic = null` 是必需的。
- 一次性音效：直接用 prefab 上的 `AudioSource.PlayOneShot`，不要塞进 `AudioManager`（它不是混音器）。

## 4. 验证清单（unityMCP）

- 音乐状态：`execute_code` 读 `AudioManager.Instance` 的私有字段
  （`currentMusic` / `isUsingSourceA` / 两个 source 的 `volume`、`isPlaying`）。
- 场景映射：切换 `MainMenu` ↔ `MainScene` 后看 `currentMusic.name` 是否随之变化。
- 可破坏物层：读 `DestructibleDamage.DestructibleMask`（应为非 0）；为 0 就是层名/层号问题。
- 命中检测：`execute_code` 在箱子附近调 `HasDestructibleAt(pos, 1f)` 与 `ApplyInRadius(pos, 1f, 1f)`，
  观察箱子是否 `Destroy`。
- 寻路联动：打掉箱子后重新 `unit.pathfinding.FindPath(from, to)`，确认路径不再绕行。
- 运行时：`read_console` 过滤 `DestructibleObject` / `AudioManager` 告警。