---
name: hexgrid-navigation
description: >-
  Works on TurnBasedDemo's hex grid: odd-r offset coordinates, terrain scanning into HexCell,
  A* pathfinding, unit movement along a path, and cell queries (range, neighbors, world<->grid).
  Use when changing grid size/hex size, adding cell types or costs, debugging a unit that
  walks through walls / stands on the wrong cell / refuses to move, or extending pathfinding.
  Not for turn order or AP spending (turn-based-flow), and not for skill targeting
  (skill-casting-pipeline) — those consume this API but own their own rules.
---

# 六边形网格与移动（TurnBasedDemo）

本项目的网格是**运行时程序化生成 + 存进存档**的，不是场景里摆好的物件。
改网格 = 改数据，属于"改存档结构"，必须按第 5 节处理。

## 1. 子系统拓扑

| 关注点 | 类型 | 文件 |
|---|---|---|
| 坐标 / 纯数学 | `HexCoordinates`（struct）、`HexGridUtility`（static） | `Assets/Scripts/HexGrid/HexGridUtility.cs` |
| 网格本体（生成、查询、存档） | `HexGridManager`（单例，ISaveManager） | `Assets/Scripts/HexGrid/HexGridManager.cs` |
| 单格数据与渲染 | `HexCell`（MonoBehaviour） | `Assets/Scripts/HexGrid/HexCell.cs` |
| A* | `HexPathfinding` + `PathNode`（普通类，**每个 Unit 一个实例**） | `Assets/Scripts/HexGrid/HexPathfinding.cs` |
| 路径预览 | `HexPathPreview` | `Assets/Scripts/HexGrid/HexPathPreview.cs` |
| 移动执行 | `UnitMoveState` | `Assets/Scripts/UnitStates/UnitMoveState.cs` |
| 单位持有网格状态 | `Unit.currentGridPos` / `pathfinding` / `currentPath` / `pathIndex` / `targetPosition` | `Assets/Scripts/Unit/Unit.cs` |

## 2. 坐标系统（先读这个，90% 的网格 bug 在这里）

- 存储格式是 **odd-r 偏移坐标** `(q, r)`，外加 `heightLevel`（多层 Ground 叠放时区分高度层）。
  `s = -q - r` 是派生属性，不可单独写。
- **`HexCoordinates.GetNeighbor(int dir)` 必须奇偶行感知**：偶数行/奇数行用两套偏移表
  （`EvenRowOffsets` / `OddRowOffsets`，按 `(r & 1)` 选表）。手写 `q±1`、`r±1` 一定会错。
- **`DistanceTo` 必须先把偏移坐标转立方体坐标**再取 `max(|dq|,|dr|,|ds|)`。
  直接用偏移坐标做差会**高估**部分方向的距离，表现为"范围查询漏格"。
  转换公式：`q_cube = q - (r - (r & 1)) / 2`，`r_cube = r`。
- 世界坐标 ↔ 网格：`HexGridUtility.HexToWorld` / `WorldToHex`，间距为
  `HorizontalSpacing = √3·hexSize`、`VerticalSpacing = 1.5·hexSize`，奇数行额外右移半格。
  `WorldToHex` 内部用立方体取整（`CubeRound`），**返回的 `heightLevel` 恒为 0**；
  需要层级时调用方自行补（`HexGridManager.GetGridPosition` 会先用格子反查再回退）。
- 顶点顺序：`GetVertexXZPositions` / `GetVertexWorldPositions` 的第 0 号顶点在 **+Z**，逆时针。

## 3. 网格数据与查询

`HexGridManager`（单例，`Instance`）关键成员：

- 生成参数：`hexSize`(1.0)、`cellSpacing`(0.03)、`gridRows`/`gridCols`(10/10)、`gridOrigin`、
  `groundLayerMask`、`maxSlopeAngle`(45)、`maxHeightDifference`(3)、`vertexHeightMatchTolerance`(2)、
  `gridYOffset`(0.2)、`generateColliders`、`autoDisableCollidersDuringScan`。
- `ScanTerrain()`：逐格向下 `Physics.RaycastAll` 取中心 + 6 顶点高度（多层 Ground 取最近匹配），
  写入 `HexCell.heightSamples[7]` / `vertexHitFlags[6]`，再判定 `walkable` / `slopeLimit` /
  `moveCost` / `slopeAngle`，最后 `BuildNeighborReferences()`。
- `ClearGrid()` / `ClearGridInternal()`：销毁格子 GameObject 并清空列表。
- 查询：`GetCell(coords)`、`GetCell(q,r)`、`GetCellAtWorldPosition(worldPos)`、
  `GetGridPosition(worldPos)`、`GetNeighbors(cell)`、`GetCellsInRange(center, range, walkableOnly)`
  （BFS，**不计代价**，仅供范围显示/候选集）、`GetEdgeCells()`、`IsInGrid(coords)`、`IsWalkable(coords)`。
- `IsInGrid` / `IsWalkable` 在给定 `heightLevel` 查不到时会**遍历 0..99 层**兜底 —— 是多层场景的正确性来源，
  但也是热点路径上的循环，别在新代码里每帧调用。

`HexCell` 每格持有：`Coordinates`（含 heightLevel）、`worldCenter`、`neighbors`、
`walkable`、`slopeLimit`、`moveCost`、`slopeAngle`、`heightSamples`、`vertexHitFlags`、`cellId`，
以及红/紫描边材质切换（`SetOutlineMaterial` / `ResetOutlineMaterial` / `SetOutlineVisible`，
技能范围高亮直接复用这套）。

## 4. A* 与移动

### 4.1 寻路

- 每个 `Unit` 在 `Awake` 里 `new HexPathfinding()`，在 `Start` 里 `Setup(HexGridManager.Instance)`。
  **不要共享实例**：内部状态（open/closed/缓存）按次调用重置，但并发调用会互相污染。
- `FindPath(start, end)` 返回**含首尾**的坐标列表；失败返回空列表，用 `HasPath()` 判断（别只看 `Count`）。
- 可通行判定（`GetNeighbourList`）：`neighborCell.walkable` + `UnitManager.IsCellOccupied`（存活单位）
  + 可破坏物（`DestructibleDamage.HasDestructibleAt(worldCenter, hexSize*0.5)`，带本次调用缓存，
  层不存在时直接短路）。
- 代价：**只取 `neighborCell.moveCost`**，不叠加高度差、不叠加方向惩罚。
- 启发式：`DistanceTo(a,b) + cross-product tiebreaker * 0.001`（tiebreaker 用于消除等价路径的锯齿）。
- 终点必须 `walkable` 且不被可破坏物占据；**起点允许不可通行**（卡住时也能走出来）。
- 起点 == 终点时直接返回单元素路径并置 `HasPath()=true`。

### 4.2 移动执行（`UnitMoveState`）

1. 进入时先 `unit.InvokeOnHexStepMoved(currentGridPos, path[pathIndex])` —— **借机攻击（OA）就是在这一步拦截的**。
2. 每帧朝 `targetPosition` 做 XZ 平移，Y 用 `Lerp` 贴合地形；只绕世界 Y 轴旋转（`Rotation.x/z` 恒为 0）。
3. 到达阈值：`min(moveSpeed*dt, 0.02)`；到达后对齐坐标、`pathIndex++`、更新 `currentGridPos`（用世界位置反查）。
4. 还有下一段时再 `InvokeOnHexStepMoved`，若 `isMovementInterrupted` 为真则**本帧直接 return**，
   停在当前格等 `Unit.ResumeMovement()`。
5. 走完后：优先切 `postMoveState`（近战技能"移动到目标旁再斩"），否则回 `idleState` 并
   `CheckAutoEndTurn()`；最后触发一次 `onMoveComplete` 并清空。
6. 即时制下允许"移动中再点地面"打断重寻路；**回合制下禁止**（`TryInterruptAndRepath` 直接 return）。

## 5. 不变量与坑

- **网格是存档数据**：`HexGridManager.LoadData` 会用存档重建整张网格，`SaveData` 写 `HexGridSaveData`
  （每格 position/eulerAngles/localScale + heightSamples + vertexHitFlags + 通行属性）。
  改了 `hexSize`/`gridRows`/地形生成规则后，旧存档会优先于场景配置生效 ——
  要么删档（`SaveManager.DeleteSaveData()`，或 `%USERPROFILE%\AppData\LocalLow\DefaultCompany\TurnBasedDemo\data.fzxdev`），
  要么在 `RebuildFromSaveData` 里做兼容。`hasData=false` 时**不动**场景现有网格。
- `heightLevel` 参与 `Equals`/`GetHashCode`/`==`：跨层坐标即使 `(q,r)` 相同也不相等。
  `GetCellsInRange` 用 `GetNeighbor` 传播，会保留初始层的 `heightLevel`。
- 可破坏物阻挡用**半格半径**（`hexSize*0.5`）查询，故意不误伤相邻格；调大会封路。
- `UnitManager.IsCellOccupied` 只统计**存活**单位：死亡单位不挡路（`Unit` 永不 Destroy，只切 Dead 状态）。
- `moveCost` 由 `ScanTerrain` 写入，A* 只认它；想加"沼泽/高低差代价"应该改格子生成，而不是改 A*。
- 路径列表第一个元素是**起点**，`pathIndex` 从 1 开始；`path[0]` 不要当成第一段终点。

## 6. 扩展手册

### 新增/修改网格尺寸或地形
1. 改 `HexGridManager` Inspector 参数 → Editor 里用 `HexGridManagerEditor` 的"生成/销毁网格"按钮，
   或运行时 `ScanTerrain()`。
2. 确认 `groundLayerMask` 覆盖地形层；多层 Ground 靠 `RaycastAll` + `preferredHeight` 匹配。
3. 检查 `maxSlopeAngle` / `maxHeightDifference` 产生的 `slopeLimit` 是否让关键通路变成不可行走。
4. 删存档（见上）后重新生成，避免旧 `HexGridSaveData` 覆盖。

### 新增一种格子代价/属性
1. `HexCell` 加字段 → `HexGridManager.ScanTerrain` 里赋值 → `HexGridSaveData`/`HexCellSaveData` 同步加字段
   （否则读档丢值）。
2. 若是代价：直接写 `cell.moveCost`，A* 自动生效。

### 让移动支持"多段/跳跃/传送"
`UnitMoveState` 只做逐格插值；跳跃应新增 `UnitState`（见 `unit-state-machine`），
不要塞进 MoveState —— 否则 OA 的逐格步进语义会被破坏。

## 7. 验证清单

用 Unity MCP 工具（本机已连 `unityMCP`）快速自检，而不是靠猜：

- 网格实际状态：`execute_code` 里读 `HexGridManager.Instance.AllCells.Count`、
  抽查 `GetCell(q,r).walkable/moveCost/heightSamples`。
- 坐标数学：`execute_code` 构造两个 `HexCoordinates`，对比 `DistanceTo` 与手算立方体距离。
- 寻路：`execute_code` 用某个 Unit 的 `pathfinding.FindPath(from, to)`，打印路径与 `HasPath()`。
- 运行时行为：`manage_editor` 进 Play 模式后 `read_console` 看
  `HexPathfinding: 起点/终点 ... 不在网格范围内 / 不可通行` 这类告警。

## 8. 与 CLAUDE.md 的偏差（以代码为准）

- CLAUDE.md 写"代价 = 距离 + 高度差惩罚"：**当前实现没有高度惩罚**，代价只有 `cell.moveCost`。
- CLAUDE.md 写 `HexGridManager` 约 1001 行：实际约 1277 行（含存档重建）。
- `HexCell` 的 `slopeLimit` 与 `walkable` 是两个独立字段，`walkable` 才是寻路门槛。