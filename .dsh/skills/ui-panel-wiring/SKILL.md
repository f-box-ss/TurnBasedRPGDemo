---
name: ui-panel-wiring
description: >-
  TurnBasedDemo's uGUI/TMP interface layer: which panel owns which data, the subscribe/refresh/unsubscribe
  contract, world-click vs UI-click gating, layer-mask contracts, and the singletons panels depend on.
  Use when adding or rewiring a HUD/panel/prefab, a bar or icon does not update, a click goes through UI,
  a panel throws on missing references, or two panels disagree about the selected unit. Not for
  inventory drag&drop internals (inventory-and-loot) and not for state/animation logic (unit-state-machine).
---

# UI 面板接线（TurnBasedDemo）

UI 层是**纯 uGUI + TextMeshPro**，没有 UI Toolkit 资产。所有脚本都是普通 MonoBehaviour，
放在 `Assets/Scripts/UI/**`，通过**事件订阅 + 主动 Refresh** 反映游戏状态；
只有三处例外是"轮询"（原因都写在注释里，见第 5 节）。

## 1. 面板清单与职责

| 面板/组件 | 文件 | 数据来源 |
|---|---|---|
| `MainMenuUI` | `UI/Common/MainMenuUI.cs` | `SaveManager.HasSaveData()`；按钮 onClick → `NewGame/ContinueGame/ExitGame` |
| `UnitPortraitUI` | `UI/Unit/UnitPortraitUI.cs` | `Setup(unit, avatar)`；`SetHighlighted` / `SetAlpha` / `ResetToDefault`（`CanvasGroup`） |
| `UnitBottomStatUI` | `UI/Unit/UnitBottomStatUI.cs` | 订阅 `UnitSelectedSystem.OnSelectedUnitChanged` + `UnitStats` 事件，只画 HP/护甲/魔抗条 |
| `UnitStatWorldUI` | `UI/Unit/UnitStatWorldUI.cs` | 鼠标悬浮世界单位 → 名字/三条属性条/Buff 图标；每帧射线 |
| `BuffIconDisplay` | `UI/Buff/BuffIconDisplay.cs` | `SetTarget(BuffManager, Unit)`；订阅 `OnBuffApplied/Removed` + `TurnManager.OnTurnStarted` |
| `BuffIconUI` | `UI/Buff/BuffIconUI.cs` | `SetData(icon, turnsText, fillAmount, buffType)`；悬停显示 `HoverTooltip` |
| `ActionPointUI` | `UI/Turn/ActionPointUI.cs` | 选中单位 `UnitActionPoints.OnAPChanged` + 轮询 `pendingSkill`；绿/红/黑三色 |
| `TurnOrderUI` | `UI/Turn/TurnOrderUI.cs` | `TurnManager` 五个事件；头像条动画队列（轮次切换） |
| `SkillSlotUI` / `SkillSlotUIContainer` | `Skill/SkillSlotUI.cs`、`Skill/SkillSlotUIContainer.cs` | 当前选中单位身上所有 `Skill` 组件；`RefreshAllSlots()` |
| `HoverTooltip` | `UI/Common/HoverTooltip.cs` | 单例，`Show(text, slotRect, TooltipType)` / `Hide()`，延迟显示 |
| `FloatingTextManager` / `FloatingText` | `UI/FloatingText/*` | 订阅 `UnitStats.OnAnyDamagePopup` / `OnLevelUp`，对象池 |
| `PartyInventoryUI` / `BagUI` / `ItemSlotUI` | `InventoryAndItem/*` | 见 `inventory-and-loot` |
| `EnemyBagUI` / `EnemyLootSlotUI` | `InventoryAndItem/*` | 见 `inventory-and-loot` |
| `ItemTransferMenu` | `UI/Inventory/ItemTransferMenu.cs` | 右键物品弹出的动作菜单（使用/装备/学技能/转移/丢弃） |
| `DragItemController` | `UI/Inventory/DragItemController.cs` | 单例，长按拖拽 + GraphicRaycaster 落点 |
| `ClockModeUI` | `UI/Common/ClockModeUI.cs` | `GameModeManager.OnModeChanged`，指针平滑转向 |
| `UnitRimGlow` | `UI/Unit/UnitRimGlow.cs` | MaterialPropertyBlock 写 Rim 三参数 |
| `UnitLevelUpButton` | `UI/Unit/UnitLevelUpButton.cs` | `AllocatePoint()` / `RefreshVisibility(stats)`，由 `OnAttributePointsChanged` 驱动 |

## 2. 接线契约（照这个写，不会漏）

1. **订阅在 `Start`/`Awake`，退订在 `OnDestroy`** —— 每个 UI 脚本都成对出现；
   漏退订会在场景重载后留下回调（报 `MissingReferenceException`）。
2. **单例一律空判**：`if (Instance != null)` 再订阅。项目里所有 UI 都是这样防御执行顺序的
   （`SaveManager`/`TurnManager` 可能晚于 UI 初始化）。
3. **只读数据用属性/方法，不直接改业务对象**：UI 通过 `UnitActionPoints`、`UnitStats`、
   `Unit.pendingSkill` 读状态；写操作走管理器方法（`ConsumeAP`、`SwapOrTransferItems`）。
4. **刷新入口唯一**：面板对外只暴露 `Refresh*` / `Show*` / `Setup`。
   例如 `PartyInventoryUI.RefreshAllBags()`、`SkillSlotUIContainer.RefreshAllSlots()`、
   `BuffIconDisplay.SetTarget(...)`。
5. **失败要显式 LogError 而不是静默**：未赋值的 Inspector 引用在 `Start` 里检查并报错
   （`ActionPointUI` 的 `dotPrefab`/`dotsContainer` 就是范例）。

## 3. 世界点击 vs UI 点击（最常见的"点穿了"问题）

任何**世界射线**之前必须挡掉 UI：

```csharp
if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
{
    return;
}
```

现有实现位置：`UnitIdleState.Update`、`UnitChantState.TryCastSkill`、`UnitReadyToAttackState.Update`、
`DeadEnemyLootInteraction.Update`、`UnitMoveState.TryInterruptAndRepath`。
**新增世界点击必须先抄这一段**，否则点技能槽会同时触发移动/拾取。

射线层顺序约定（世界点击的优先级）：
1. `UnitSelectedSystem.UnitLayerMask`（单位）→ 施法目标 / 近战目标
2. `DestructibleDamage.DestructibleMask`（可破坏物，走 `IndieKit.IDamageable`）
3. `InputManager.ItemLayerMask`（`ItemObject`）→ 拾取，**阻止地面移动**
4. `InputManager.DeadUnitLayerMask`（尸体）→ 搜刮，**阻止地面移动**
5. `HexGridManager.groundLayerMask`（地面）→ 移动

`InputManager` 就是这些层掩码的集中配置点；改层名/层号先查它。

## 4. 事件驱动图（谁刷新谁）

```
UnitSelectedSystem.OnSelectedUnitChanged
 ├─ UnitBottomStatUI  → 重新 Bind + RefreshAll
 ├─ ActionPointUI     → RebuildDots（maxAP 可能不同）+ RefreshDots
 ├─ SkillSlotUIContainer.RefreshAllSlots（由 UnitSelectedSystem 主动调用）
 ├─ SquadFollowManager.OnLeaderChanged
 └─ PartyInventory*（按需）

TurnManager.OnTurnStarted / OnTurnEnded / OnRoundCompleted / OnCombatStart / OnCombatEnd
 ├─ TurnOrderUI（头像条重排 + 动画队列）
 ├─ BuffIconDisplay（回合制刷新倒计时）
 ├─ UnitSelectedSystem.OnTurnStarted_HideSelectionVisual（敌方回合隐藏选中框）
 └─ UnitBottomStatUI / ActionPointUI（间接，经选中与 AP 事件）

UnitActionPoints.OnAPChanged ──> ActionPointUI.RefreshDots
BuffManager.OnBuffApplied/Removed ──> BuffIconDisplay.Refresh
UnitStats.OnDamaged/Armor/MR ──> UnitBottomStatUI & UnitStatWorldUI 刷条
GameModeManager.OnModeChanged ──> ActionPointUI 显隐、ClockModeUI 转向、UnitActionPoints.MoveDistance
```

## 5. 三处"轮询"及其理由（别顺手改成事件）

- `ActionPointUI.Update` 只在 `unit.pendingSkill` **引用变化**时 `RefreshDots()`
  （红色预览需要"正在索敌且尚未扣 AP"这一瞬态，没有对应事件）。
  它还有一个**顺序补偿**：`SwitchToTurnBasedMode` 里 `InitializeForTurn` 触发 `OnAPChanged` 时
  `CurrentMode` 仍是 `RealTime`（模式在之后才写），所以 `OnModeChanged` 回调里又刷一次，
  否则回合制开局圆珠会全绿。**改这段顺序会重现该 bug。**
- `BuffIconDisplay.Update` 在即时制下每 0.1s 采样一次（`RealTimeRefreshInterval`），
  因为 Buff 时长是连续变化的，没有逐帧事件。
- `UnitStatWorldUI.Update` 每帧做一次射线决定"显示谁"，这是悬浮提示的固有成本；
  仅当鼠标下单位变化时才 Bind/Unbind。

## 6. 不变量与坑

- **选中 ≠ 可操作**：`isSelected` 只控制是否接收点击，回合制下还要求
  `TurnManager.CurrentTurnUnit == unit` 且 AP 未耗尽（`UnitIdleState.CanActInCurrentMode`）。
- **Canvas 是 Screen Space - Overlay**，所以拖拽图标可以直接用
  `transform.position = Input.mousePosition`；改成 Camera 空间后这段会错位。
- 拖拽图标必须 `raycastTarget = false`，否则会挡住自己的落点检测。
- `CanvasGroup` 才是"禁用按钮"的正确做法：只改 `alpha` 仍可点击；
  主菜单 Continue 同时设了 `alpha/interactable/blocksRaycasts`。
- `TurnOrderUI` 的所有重排都走**动画队列**（`pendingAnimationQueue`），
  直接改子节点顺序会和协程打架；新增头像操作请复用 `StartOrEnqueueAnimation`。
- TMP 富文本：技能/物品/Buff 描述都允许 `<b>`/`<color>`；拼字符串时别二次转义。
- 头像/条的尺寸与布局由 `HorizontalLayoutGroup`/`LayoutRebuilder` 驱动，
  运行时代码创建子物体后要 `LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)container)`。
- 高亮用 `HighlightEffect`（在子节点，所以 `GetComponentInChildren`），
  改色后要 `UpdateMaterialProperties()` 才生效；`UnitSelectedSystem` 销毁时会恢复原色防"残留蓝框"。

## 7. 扩展手册

### 新增一个 HUD 面板
1. 在 `MainScene` 的 Canvas 下建 Panel（uGUI + TMP），挂新脚本到 `Assets/Scripts/UI/<分组>/`。
2. 脚本里：`Start` 订阅所需事件（空判单例）→ 写 `Refresh*()` → `OnDestroy` 退订。
3. Inspector 引用全部在 `Start` 校验并 `Debug.LogError`。
4. 若面板含世界点击，遵守第 3 节的 UI 拦截与射线顺序。
5. 若依赖"当前选中单位"，用 `UnitSelectedSystem.Instance.selectedUnit` 而不是自己找。

### 给单位加一条新属性条
照 `UnitBottomStatUI.RefreshHealthBar/RefreshArmorBar/RefreshMagicResistanceBar` 三件套：
`FillAmount = current/max` + 订阅对应 `OnXxxChanged`；世界面板（`UnitStatWorldUI`）同样要加一份，
否则"底部有、悬浮没有"。

### 新增一个 tooltip
`HoverTooltip.Instance.Show(text, rectTransform, TooltipType)`；类型决定延迟与位置策略。
物品/技能/Buff 都复用同一个实例，不要新建第二个。

## 8. 验证清单（unityMCP）

- 结构：`manage_scene get_hierarchy`（Canvas 下逐层）或 `execute_code` 遍历 Canvas 子物体并打印组件。
- 引用完整性：`execute_code` 反射读面板的 `[SerializeField]` 字段是否全非 null（本项目大量 `Start` 期检查）。
- 视觉：`manage_camera screenshot`（Game 视图）比对改动前后。
- 运行时：`read_console` 过滤 `未在 Inspector 中赋值` / `MissingReferenceException`。
- 点穿问题：Play 模式点 UI 后，若单位同时移动，就是漏了 `IsPointerOverGameObject` 判断。