---
name: inventory-and-loot
description: >-
  TurnBasedDemo's item pipeline: ItemData ScriptableObjects (equipment/consumable/skill book), per-unit
  InventoryData slot model, PartyInventoryManager transfer/stack logic and its itemDatabase/unitId save
  mapping, equipment modifiers, world pickup (ItemObject) and corpse looting (EnemyLoot/EnemyBagUI).
  Use when items vanish or duplicate, equip stats do not apply, drag/drop moves the wrong slot, a corpse
  has no loot panel, or you are adding an item type, equipment slot or loot source. Not for panel
  subscribe/refresh mechanics (ui-panel-wiring) and not for the save file layout (save-load-persistence).
---

# 背包、装备与战利品（TurnBasedDemo）

物品是 **ScriptableObject 数据**（`ItemData`）+ **每个单位一份的运行时容器**（`InventoryData`）+
**单例管理器**（`PartyInventoryManager`）。存档只记 `itemId` 与 `unitId`，读档靠 `itemDatabase` 还原。

## 1. 数据层

| 类型 | 文件 | 要点 |
|---|---|---|
| `ItemData`（SO） | `InventoryAndItem/ItemData.cs` | `itemType`、`itemName`、`icon`、`itemModel`、`itemId`、`itemDescription`、`GetItemDescription()` 虚方法 |
| `ItemType` | 同上 | `Material` / `Equipment` / `Consumable` / `SkillBook` |
| `ItemData_Equipment` | `ItemData_Equipment.cs` | 15 个属性 int + `equipmentType`；`AddModifiers(InventoryData)` / `RemoveModifiers(InventoryData)` 直接改 owner 的 `UnitStats`；`GetMaxSlotsForType`（戒指 2，其余 1） |
| `ItemData_Consumable` | `ItemData_Consumable.cs` | `healthRecovery` / `armorRecovery` / `magicResistanceRecovery` / `applyBuff` + `buffToApply`；`Use(Unit)` |
| `ItemData_SkillBook` | `ItemData_SkillBook.cs` | `skillClassName` → `System.Type.GetType(...)` → 找到目标单位身上的 `Skill` 组件并 `enabled = true`；`Use(Unit)` |
| `InventoryItem` | `InventoryItem.cs` | `data` + `stackSize`，`AddStack()` / `RemoveStack()` |
| `InventoryData` | `InventoryData.cs` | 槽位模型（见下） |

`EquipmentType`：`Weapon / Helmet / Shoes / Armor / Glove / Amulet / Ring / Flask`。

**`itemId` 的来源**：`ItemData.OnValidate` 里用 `AssetDatabase.AssetPathToGUID(path)` 写入 ——
即资源 GUID。移动/重命名 `.asset`（保持 meta）不会变；**删了重建会变**，旧存档就找不到它。

## 2. 槽位模型（InventoryData）

核心不变量：**`inventoryItemList` 的下标 == UI 槽位下标**，空槽是 `null`，列表按需 `EnsureSlotCount` 惰性扩展。
同时维护 `inventoryDictionary`（`ItemData → InventoryItem`）做 O(1) 查找；
装备另有 `equipmentList` + `equipmentDictionary`。

| 方法 | 语义 |
|---|---|
| `AddItem` / `AddToInventory` | 已有同种 → 堆叠；否则放进第一个空槽 |
| `AddItemWithStack(item, count)` | 指定数量 |
| `RemoveItem` / `RemoveItemCompletely` | 减数量 / 整条删掉 |
| `GetItemAt(index)` / `RemoveItemAt(index)` / `InsertItemAt(index, item, count)` | 按槽操作（拖拽用） |
| `SwapItems(a, b)` | 槽位交换 |
| `EquipItem(item)` / `UnEquipItem(ItemData_Equipment)` / `UnEquipItem(InventoryItem)` | 装备与卸下 |
| `EnsureSlotCount(n)` / `ClearAll()` | 扩容 / 清空 |

**同名多件装备的坑（已踩过）**：字典以 `ItemData` 为 key，无法表达"两枚相同戒指"。
现在的处理是：装备数量统计遍历 `equipmentList`（不查字典）；同款第二件只进 `equipmentList` 不重复进字典；
卸下时用 `InventoryItem` 重载按**实例**精确移除，并修正字典 value 指向剩余的有效实例。
**改这一段务必保持"list 权威、dict 只是索引"这条约定**，否则会出现"卸下一枚戒指，另一枚的属性也被抽走"。

## 3. 管理器（PartyInventoryManager）

单例、`ISaveManager`。运行时结构：`Dictionary<Unit, InventoryData>`。

| API | 说明 |
|---|---|
| `GetInventory(unit)` | 惰性创建（并设 `owner`） |
| `SwapOrTransferItems(fromUnit, fromSlot, toUnit, toSlot)` | 拖拽落点：同种堆叠、异种交换/转移 |
| `TransferItem(from, to, itemData)` | 按物品转移（右键菜单"转移给谁"用） |
| `itemDatabase` / `itemLookup` | 存档还原用；`ResolveItemKey` = `itemId` 为空时退回 `itemName`（写档与查找必须同一规则） |
| `pendingRestore` | 读档时按 `unitId` 暂存，单位在 `OnUnitSpawn` 时才消费（处理生成/读档时序） |
| `LoadData` / `SaveData` | 见 `save-load-persistence` |

**`itemDatabase` 必须包含所有会被存进背包的 ItemData**，否则读档时该条被跳过并告警
`找不到 itemId=... 对应的物品`。Inspector 右键组件有 "Rebuild Item Database" 自动扫描收集。

## 4. UI 与交互

| 组件 | 职责 |
|---|---|
| `PartyInventoryUI`（单例） | 左侧单位面板 + 多个 `BagUI`；`DisplayedUnit`（**只决定面板显示谁，不等于 `UnitSelectedSystem.selectedUnit`**）；`ShowUnitPanel(unit)` 刷新但不切换选中；`RefreshAllBags()` / `RefreshUnitBag(unit)`；一堆 `SetCategoryXxx()` 分类筛选 |
| `BagUI` | 单个单位的格子容器：`Setup(unit, items)` / `RefreshItems` / `UpdateSlots` / `GetBelongedUnit()`（拖拽落点靠它反查单位） |
| `ItemSlotUI` | 单格：`SetSlotIndex/GetSlotIndex`、`UpdateSlot(item)`、`CleanUpSlot()`、`OnPointerDown/Up/Enter/Exit` |
| `EquipmentSlotUI` | 继承 `ItemSlotUI`，`slotType` 指定装备槽；重写左键行为为**卸下** |
| `DragItemController`（单例） | 长按 0.2s 起拖 → 半透明图标跟随 → `GraphicRaycaster` 找落点 `ItemSlotUI` → `SwapOrTransferItems` → `RefreshAllBags()` |
| `ItemTransferMenu` | 右键菜单：使用 / 装备 / 学技能 / 转移给某单位 / 丢弃；`Show` 与 `ShowLootMenu` 两套入口 |
| `EnemyBagUI`（单例） | 死亡敌人战利品面板：`Open(EnemyLoot, deadEnemy)` / `Close()` / `IsOpen` / `OnLootItemPickedUp(slot)` |
| `EnemyLootSlotUI` | 战利品格子：持有 `LootItemData` / `LootIndex` / `DeadEnemyUnit`，点击交给 `EnemyBagUI` |
| `UnitToggleItemInWorld` / `UnitToggleItemInInventory` | 左/右两侧头像：世界侧会切选中 + 移相机，仓库侧只切面板显示 |

`ItemSlotUI` 输入语义：
- **右键** → 立即 `ShowTransferMenu()`（不受长按影响）
- **左键按下** → 启动长按检测（`CanDrag` 时）；长按到阈值 → `DragItemController.StartDrag`
- **左键抬起** → `RequireDoubleClick` 为真则开双击窗口，否则直接 `HandleLeftClick()`（装备/使用）
- **`OnPointerUp` 里不能 `EndDrag`**：指针移出元素时 Unity 会提前发 PointerUp，
  松手检测统一由 `DragItemController.Update` 的 `Input.GetMouseButton(0)` 完成。

## 5. 世界拾取（ItemObject）

- 挂在带 `Collider` 的拾取物上，Inspector 里指定 `ItemData`；动态生成（丢弃）时必须
  `Instantiate` 后立刻 `Initialize(data, stack)`（重建模型、重取 Collider/高亮、清拾取状态）。
- 每帧做两条检测：鼠标悬浮射线（`itemLayerMask`）与 **Alt 距离高亮**（`AltHighlightRange` 内）；
  只要任一成立就开 `HighlightEffect`。
- 点击拾取流程：要求"有选中单位 + 当前处于 `UnitIdleState`" → 射线命中自己 →
  寻路到物品所在格 → `onMoveComplete` 回调里入包 → 销毁/隐藏。
- **`UnitIdleState` 会先探测 `InputManager.ItemLayerMask` 与 `DeadUnitLayerMask`**：
  命中就放弃地面移动，把点击让给拾取/搜刮。所以"点物品却走开了"说明层配错。

## 6. 尸体战利品

1. 敌人身上挂 `EnemyLoot`（`ItemData[] lootItems`，Inspector 配置）。
2. 死亡时 `UnitDeadState` 调 `DeadEnemyLootInteraction.EnableLootInteraction()`：
   仅当 `GetIsEnemy()` 且有战利品；重新启用 `lootCollider` 并切到 **`DeadUnit` 层**。
3. 玩家点击尸体（且鼠标不在 UI 上）→ 寻路到最近可行走邻格 → 到达后 `EnemyBagUI.Open(loot, unit)`。
4. 拾取某项 → `EnemyLoot.MarkItemAsLooted(index)`（置 null），关闭再开不会重复显示。
5. `DeadUnit` 层必须在 Project Settings 里存在，否则 Awake 直接 `LogError`。

## 7. 不变量与坑

- **槽位下标是 UI 与数据的唯一契约**：任何"插入/删除导致下标平移"的操作都要同时刷新 UI，
  否则会出现"点 A 格拿走了 B 的物品"。
- `PartyInventoryUI.DisplayedUnit` ≠ 当前选中单位；切换选中不会自动切面板（由 `ShowUnitPanel` 决定）。
- 装备属性走 `UnitStats.Stat.AddModifier`，卸下必须 `RemoveModifier` 同样的数值；
  百分比/固定值不要混用（`ItemData_Equipment` 全是固定值）。
- 药瓶（`Flask`）也算 `EquipmentType`，但它走消耗品逻辑时要小心"装备型消耗品"的槽规则。
- 技能书靠**类名反射**：`skillClassName` 写错/改类名 → 无法学习，且只在 `Use` 时才失败。
- 丢弃/掉落生成的 `ItemObject` 若忘记 `Initialize`，会显示 prefab 上的默认空数据（且不可拾取）。
- 背包**只存 itemId + 数量**，不存实例状态（耐久/附魔之类要另加字段并迁移存档）。

## 8. 扩展手册

### 新增一种物品
1. 新建 `ItemData` 子类（如 `ItemData_Quest`），实现 `GetItemDescription()` 与需要的 `Use/Equip`。
2. 若要在 UI 分类里出现，`PartyInventoryUI` 增加对应 `SetCategoryXxx` 并在筛选逻辑里放行。
3. 若要能存读档：把 `.asset` 加进 `itemDatabase`（或右键 Rebuild）。
4. 若要能在世界拾取：给 `ItemObject.prefab` 填 `itemModel` 与 `icon`。

### 新增一种装备槽
`EquipmentType` 加枚举值 → `GetMaxSlotsForType` 决定同类型上限 →
`PartyInventoryUI` 里加一个 `EquipmentSlotUI` 并设 `slotType` →
检查 `InventoryData.EquipItem` 的"同类型超限自动卸下"分支。

### 新增战利品来源（宝箱/采集）
复用 `EnemyLoot` 的数据形状即可：一个持有 `ItemData[]` 的组件 + 一个打开 `EnemyBagUI` 的交互组件。
不需要改 `PartyInventoryManager`。

## 9. 验证清单（unityMCP）

- 运行时背包：`execute_code` 取 `PartyInventoryManager.Instance.GetInventory(unit)`，
  打印 `inventoryItemList`（含 null 槽）与 `equipmentList`。
- 装备修正：对比装备前后 `UnitStats.armor.GetValue()` / `physicalDamage.GetValue()`。
- 拾取链路：Play 模式下点物品，`read_console` 看是否命中 `UnitIdleState` 的"命中 ItemObject"分支。
- 存档还原：先 `SaveGame()`，改物品后重启 Play，确认 `itemDatabase` 命中（无 `itemId` 告警）。