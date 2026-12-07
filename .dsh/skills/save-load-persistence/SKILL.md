---
name: save-load-persistence
description: >-
  TurnBasedDemo's JSON save system: SaveManager lifecycle, GameData layout, HexGridManager's grid
  rebuild from save, PartyInventory's unitId/itemId mapping, what is NOT persisted today, and the
  step-by-step for adding a new persistent subsystem. Use when adding a save field, a save fails or
  loads stale data, Continue is wrongly enabled/disabled, inventory or grid does not match the save,
  or you changed grid/inventory data shapes. Not for runtime combat state (turn-based-flow) and not
  for buff/stat formulas (combat-stats-and-buffs).
---

# 存档与持久化（TurnBasedDemo）

存档是**单个 JSON 文件**（`JsonUtility`），只有两棵子系统数据：六边形网格 + 队伍背包。
其余运行态（HP、AP、回合、Buff、冷却、单位坐标）**全部不存**。

## 1. 文件与生命周期

| 成员 | 说明 |
|---|---|
| `SaveManager.Instance` | 单例；`Awake` 里重复实例 `DestroyImmediate` |
| `fileName` | Inspector 填的是 `data.fzxdev`；空串会被兜底成 `savegame.json` 并告警 |
| 路径 | `Application.persistentDataPath`（Windows：`C:\Users\<user>\AppData\LocalLow\DefaultCompany\TurnBasedDemo\`） |
| `Start()` | `EnsureDataHandler()` → `saveManagers = FindAllSaveManagers()` → `LoadGame()` |
| `ISaveManager` 发现 | `FindObjectsByType<MonoBehaviour>().OfType<ISaveManager>()` —— **接口即注册**，不需要手动登记 |
| `OnApplicationQuit()` | 自动 `SaveGame()`（这是当前**唯一**的常规存盘点） |
| `HasSaveData()` | `dataHandler.Load() != null`，主菜单 Continue 按钮用它决定是否可用 |
| `DeleteSaveData()` | 菜单/新游戏用；`FileDataHandler.Delete()` |

`LoadGame()`：读档为 null → `NewGame()`（空 `GameData`）→ 逐个 `saveManager.LoadData(gameData)`。
`SaveGame()` 有三道保护：
1. `saveManagers == null || dataHandler == null`（组件被禁用时 `Start` 没跑但 Quit 仍会派发）→ return。
2. `saveManagers.Count == 0` → return（主菜单场景只有 `SaveManager`，写档会产生"空存档"，让 Continue 误判）。
3. 真正写盘：逐个 `SaveData(ref gameData)` → `dataHandler.Save(gameData)`。

## 2. 数据形状（GameData）

```
GameData
├── HexGridSaveData hexGrid
│   ├── hasData : bool            // false = 读档不重建，保留场景现有网格
│   ├── hexSize / cellSpacing / gridOrigin
│   └── List<HexCellSaveData> cells
│         q / r / heightLevel / cellId
│         position / eulerAngles / localScale
│         heightSamples[7] / vertexHitFlags[6] / walkable / slopeLimit / moveCost / slopeAngle
└── PartyInventorySaveData partyInventory
    ├── hasData : bool
    └── List<UnitInventorySaveData> unitInventories
          unitId
          List<InventoryItemSaveData> backpackItems   // itemId + stackSize
          List<InventoryItemSaveData> equippedItems
```

约束（`JsonUtility`）：
- **只能是 `[Serializable]` 类 + 公共字段**；不支持 `Dictionary`、接口/多态、`null` 语义（null 会被写成默认值）。
- 因此所有"运行时字典"都要在存档时展开成 `List`（背包、单位列表都是这么做的）。
- 字段**加**是向后兼容的（旧档缺字段 = 默认值）；字段**改名/删**会静默丢数据，必须写迁移。

## 3. 网格持久化

- 写：`HexGridManager.SaveData(ref data)` 遍历 `AllCells`，存 Transform + 7 个高度采样 +
  6 个命中标记 + 通行属性；`hasData = cells.Count > 0`。
- 读：`LoadData(data)` → `RebuildFromSaveData()`：`ClearGridInternal()` → 重建层级/材质 →
  还原 `hexSize`（`<= 0.01` 兜底 1.0）→ 逐格还原 Transform/地形数据 → 重新生成 mesh 与描边 →
  `RebuildLookupAndNeighbors()`。
- **读档优先于场景配置**：改了 `hexSize` / `gridRows` / 地形生成规则但没删档，进游戏看到的仍是旧网格。
  这是本项目最常踩的坑——`CLAUDE.md` 的 `[[hexgrid-save-load]]` 记的就是这条。
- 需要重扫地形时：删档（主菜单 New Game 会 `DeleteSaveData`）或临时让 `hexGrid.hasData=false`。

## 4. 背包持久化

- `PartyInventoryManager` 维护 `unitInventoriesDictionary`（运行时 `Dictionary<Unit, InventoryData>`）。
- 写：按单位展开成 `UnitInventorySaveData`，物品只写 `itemId`（`ItemData` 的资源 GUID）+ `stackSize`。
- 读：先建 `pendingRestore[unitId] = record`，再对场景中**已存在**的单位 `TryRestoreUnit`；
  尚未生成的单位在 `OnUnitSpawned` 时按需还原（处理"单位生成在前/读档在后"的时序）。
- `itemId → ItemData` 靠 Inspector 上的 `itemDatabase`（`List<ItemData>`）。漏登记会告警
  `找不到 itemId=... 对应的物品，可能未加入 itemDatabase`，物品直接丢失。
  编辑器里有 `Tools/...` 菜单可扫描项目自动填充 `itemDatabase`。
- `unitId` 是单位稳定标识：`Unit.OnValidate` 在编辑器里生成 GUID，**prefab 资产本身保持空**，
  场景实例若继承到相同 id 会重新生成（避免多实例共用 id → 背包互相覆盖）。
  存档里出现重复 `unitId` 时 `SaveData`/`LoadData` 都会 `LogError`，并提示用
  `Tools/存档/修复单位 UnitId（去重）`（`UnitIdFixer`）修复。

## 5. 当前**没有**持久化的东西

改需求前先确认，别假设它已经存了：
- 单位 HP / 护甲 / 魔抗 / 经验 / 等级 / 属性点
- 当前模式（`GameMode`）、回合数、行动序、AP、技能剩余冷却
- Buff/Debuff 列表
- 单位世界坐标（只随网格重建回位，不单独存）
- 已死亡单位状态（`DeadState`）、战利品箱内容

也就是说：**读档 = 重建地形 + 还原背包**，不是"恢复一局战斗"。
做"中途存档"需要新增一个 `CombatSaveData` 并让 `UnitStats` / `TurnManager` / `BuffManager` 实现 `ISaveManager`。

## 6. 不变量与坑

- **只在 `OnApplicationQuit` 存盘**：编辑器里停止 Play 会触发，但崩溃/强杀进程会丢进度。
  要做"关键节点自动存"（如战斗结束、进入场景），直接调 `SaveManager.Instance.SaveGame()`。
- 主菜单不会写档（`saveManagers.Count == 0` 的保护）——如果你在 `MainMenu` 里新增了
  任意 `ISaveManager`，这个保护就失效，会立刻生成空存档让 Continue 亮起。
- `PartyInventoryManager.LoadData` 虽然标了 `[System.Obsolete]`，**仍在实际调用链上**（`ISaveManager`）。
  看到 Obsolete 不要直接删。
- 读档发生在 `Start`，早于任何 `Update`；依赖"读档后"的逻辑应放在 `Start` 之后或用事件，
  不要在 `Awake` 里假设数据已就绪。
- `FileDataHandler.Save` 用 `FileMode.Create` 直接覆盖，非原子写；写一半崩溃会得到坏文件
  （`Load` 会 catch 并返回 null，表现为"存档没了"）。要更稳就先写 `.tmp` 再替换。
- 单位是场景实例：`unitId` 变了（重新生成/换 prefab）→ 旧档的背包找不到主人。

## 7. 扩展手册：新增一个持久化子系统

1. **数据**：新建 `[System.Serializable] class XxxSaveData`（只放可序列化字段），
   并在 `GameData` 里加 `public XxxSaveData xxx = new XxxSaveData();`。
2. **声明 hasData**：照 `hexGrid.hasData` / `partyInventory.hasData` 的模式，
   用它在读档时决定"无数据就保留场景现状"。
3. **实现接口**：在负责的 MonoBehaviour 上 `: ISaveManager`，写 `LoadData(GameData)` 与
   `SaveData(ref GameData)`（注意 `ref`）。脚本放在场景里即被自动发现，无需注册。
4. **旧档兼容**：读档时对 null / 空列表 / 缺字段做默认值兜底（参考
   `RebuildFromSaveData` 对 `hexSize <= 0.01` 的处理）。
5. **保存时机**：默认等 Quit；需要更早保存就显式调用 `SaveGame()`（注意主菜单保护）。
6. **验证顺序**：先 `SaveGame()` → 看 JSON 文件 → 重启 Play → 确认 `LoadGame` 已还原。

### 更具体的例子：持久化单位 HP/等级
`UnitStats` 实现 `ISaveManager`，`SaveData` 里按 `unit.UnitId` 写 `currentHealth`、`Level`、
`currentExp`、各 `Stat.baseValue`；`LoadData` 里同样按 `unitId` 回填，并记得在回填后
`currentHealth = Mathf.Clamp(...)`、刷新 UI（`OnDamaged` / `OnAttributePointsChanged`）。

## 8. 验证清单（unityMCP）

- 存档文件：`execute_code` 拼 `Path.Combine(Application.persistentDataPath, "data.fzxdev")`，
  打印 `File.Exists` 与文件大小/前 200 字符。
- 内存态：读 `SaveManager.Instance.HasSaveData()`；`GameData` 需要反射或临时字段才能看到内容。
- 网格是否来自存档：对比 `HexGridManager.Instance.AllCells.Count` 与场景参数（`gridRows*gridCols`），
  不一致通常说明读档接管了。
- 背包丢物品：`read_console` 过滤 `itemId` / `unitId` 告警；
  主菜单 `Continue` 状态由 `MainMenuUI.Start` 的 `HasSaveData()` 决定。