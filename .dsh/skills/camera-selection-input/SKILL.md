---
name: camera-selection-input
description: >-
  TurnBasedDemo's player-facing layer around the world: Cinemachine-based CameraController
  (WASD/middle-drag/scroll zoom, target follow, 0.25s warp), CameraOcclusionHandler transparency,
  InputManager's legacy-input wrappers and layer masks, UnitSelectedSystem selection + highlight, the
  real-time squad-follow, and the hover path preview. Use when the camera cannot follow / snaps / zooms
  wrong, a unit cannot be selected, followers pile up or stop following, obstacles block the view, or
  you are adding a camera or input behaviour. Not for click-to-move rules (hexgrid-navigation) and not
  for UI panels (ui-panel-wiring).
---

# 相机、选中与输入（TurnBasedDemo）

这一层把"玩家的手"接到"世界的规则"上：`InputManager` 读输入 → `CameraController` 动镜头 →
`UnitSelectedSystem` 管选中 → 各状态消费选中单位。**相机走 Cinemachine，不是裸 Transform。**

## 1. 相机（CameraController）

文件：`Assets/Scripts/Camera/CameraController.cs`，单例（重复实例会 `Destroy` 自己）。

依赖：Inspector 必须挂一个 **CinemachineVirtualCamera**，取其 `CinemachineTransposer`；
`Start` 里会校验并 `LogError`，同时把 Transposer 的 XYZ damping 全设为 0。

| 输入 | 行为 |
|---|---|
| WASD（`GetCameraMoveVector`） | 水平移动，固定 10 m/s；**一旦按下就 `followTarget = null`**（解除跟随） |
| 中键拖拽（`GetCameraRotateAmount`） | 只取方向（±1），以 90°/s 绕世界 Y 累积 `_rotationY` |
| 滚轮（`GetCameraZoomAmount`） | `FollowOffset` 的 Y/Z **等比**缩放（BG3 风格俯角不变），Y 夹在 `MIN/MAX_FOLLOW_Y_OFFSET` |
| Ctrl + 滚轮（`GetCameraFOVZoomAmount`） | 改 `m_Lens.FieldOfView`，夹在 5~50 |

两个实现细节（都有注释说明原因，别改回去）：
- 旋转用 `_rotationY` 累加 + `Quaternion.Euler(pitch, _rotationY, 0)` **绝对设置**，
  避免 `Transform.Rotate` 在 Y≈±90° 时 Euler↔Quaternion 翻转导致单帧旋转失效（"阻尼陡增"的假象）。
- pitch 由 `FollowOffset` 反推：`-atan2(offset.y, |offset.z|)`，保证视线仍对准目标。

跟随：
- `SetFollowTarget(Transform)`；`HandleFollow` 对 XZ 用 `xzFollowSpeed`、Y 用 `yFollowSpeed` 平滑，
  目标点 = 角色位置 + **水平反方向** `followBackOffset`（角色偏屏幕上方）。
- `MoveToWorldPosition(pos)`：0.25s Lerp 平滑位移协程（可被下一次调用打断）。
- **模式分工**：即时制下 `OnSelectedUnitChanged_Follow` 自动跟选中单位；
  回合制下该方法直接 return，由 `TurnManager.StartCurrentUnitTurn` 调
  `SetFollowTarget` + `MoveToWorldPosition` 接管。

## 2. 遮挡处理（CameraOcclusionHandler）

每帧检测相机与目标之间（`checkRadius` 球扫）的 `Renderer`，命中则按 `targetAlpha`（0.25）
以 `fadeSpeed`（8）淡出，离开恢复。内部缓存每个 Renderer 的原始材质与生成的半透明材质，
`OnDisable`/`OnDestroy` 时 `RestoreAllRenderers()` —— 否则退出 Play 会残留半透明墙壁。
改材质/换 shader 时要确认它仍能被这套淡出逻辑处理。

## 3. 输入（InputManager）

文件：`Assets/Scripts/Input/InputManager.cs`，单例，只是**旧 Input API 的薄封装 + 层掩码集中配置**。

| 成员 | 用途 |
|---|---|
| `ItemLayerMask` / `DeadUnitLayerMask` | `UnitIdleState` 判断"点击是否该让给拾取/搜刮" |
| `GetMouseScreenPosition()` / `IsMouseButtonDownLeft()` | 世界点击统一入口（部分脚本仍直接 `Input`，两种写法并存） |
| `GetCameraMoveVector()` / `GetCameraRotateAmount()` / `GetCameraZoomAmount()` / `GetCameraFOVZoomAmount()` | 相机输入 |
| `GetForbidFollowOffset()` | 左 Ctrl（同时被 FOV 缩放使用） |

**输入后端事实**：`ProjectSettings.asset` 里 `activeInputHandler: 2` = **Both**。
所以业务代码用的是**旧 `Input` 类**（`Input.GetKey`、`Input.GetAxis("Mouse X")`、`Input.mouseScrollDelta`），
而 UI 的 EventSystem 用的是新输入系统的 `InputSystemUIInputModule`（UPM 已装 `com.unity.inputsystem`）。
新增输入时：
- 继续用旧 API → 与现有代码一致，但注意新输入系统的 Action 不会触发它；
- 改用 `.inputactions` → 需要自己引入 `InputActionAsset` 并保证 Both 模式，别指望自动替换。
- 用 `Input.GetAxis("Mouse X")` 依赖旧 Input Manager 的轴配置，改 Project Settings 会断。

## 4. 选中（UnitSelectedSystem）

文件：`Assets/Scripts/Unit/UnitSelectedSystem.cs`，单例，`selectedUnit` 是**公开字段**（很多系统直接读）。

`SetSelectedUnit(unit)` 的固定动作：
1. `RestoreSelectedHighlight()` —— 把上一个选中单位的 `HighlightEffect.outlineColor` 还原（防残留蓝框）。
2. 把**所有**单位的 `isSelected = false` 并关掉 `UnitSelectedUI`（不只旧选中那个）。
3. 新单位 `isSelected = true`、开选中 UI、`GetComponentInChildren<HighlightEffect>()` 改蓝色并 `UpdateMaterialProperties()`。
4. 订阅新单位的 `UnitActionPoints.OnAPChanged` → 刷新 AP UI；`RefreshActionPointUI()`。
5. `SkillSlotUIContainer.Instance.RefreshAllSlots()` 刷新技能栏。
6. 最后 `OnSelectedUnitChanged?.Invoke(selectedUnit)`。

其它约定：
- `Start` 若无预设选中，自动选**第一个存活友方**。
- 敌方回合开始时 `OnTurnStarted_HideSelectionVisual` 隐藏选中框（视觉层），选中引用不清空。
- `UnitLayerMask` 是全项目"点单位"射线的唯一来源（技能索敌/近战/悬浮都用它）。
- `OnDestroy` 会还原高亮颜色。

**选中 ≠ 可操作**：回合制下还需 `TurnManager.CurrentTurnUnit == unit` 且 AP 未耗尽，
门禁在 `UnitIdleState.CanActInCurrentMode`。

## 5. 小队跟随（SquadFollowManager）

文件：`Assets/Scripts/Unit/SquadFollowManager.cs`，单例，**仅即时制生效**（回合制 `Update` 直接 return）。

- 领导者 = `UnitSelectedSystem.selectedUnit`；跟随者 = 其它存活友方。
- 触发重算：领导者 `currentGridPos` 变化 或 `updateInterval`(0.3s) 到期。
- 分配：在领导者周围 `searchRadius`(1) 圈内用 `assignedCells` 去重分配空格，
  避免多个跟随者抢同一格；`ResolveOverlaps()` 处理残留下的重叠。
- 移动：`followMoveSpeed`(6，略快于领导者的 `Unit.moveSpeed` 5) 走 A*；到点后不再动。
- 监听 `OnSelectedUnitChanged`（换领导）与 `OnModeChanged`（切模式时清状态）。

坑：跟随者走的是 `MoveState`（会触发 `OnHexStepMoved`），所以**敌方借机攻击可以被友方跟随触发**；
回合制下该组件不跑，别指望"队友自动跟上"。

## 6. 路径预览（HexPathPreview）

鼠标悬浮格 → 用独立 `HexPathfinding` 预览从选中单位到该格的路径：
可达段用 `reachableMaterial`、超出移动力的部分用 `unreachableMaterial`。
`startDelay`(0.5s) 延迟启动、`minPreviewInterval`(0.15s) 节流；切到即时制会清预览。
它读 `unit.pendingSkill`：**施法状态期间会跳过高亮**（避免与技能范围高亮打架），
这也是 `UnitIdleState.Enter` 要清 `pendingSkill` 的原因之一。

## 7. 不变量与坑

- **相机依赖 Cinemachine**：`cinemachineVirtualCamera` 未赋值或没有 `Transposer` → `Start` 报错并完全不工作。
  UPM 里是 `com.unity.cinemachine 2.10.7`（v2 的 `CinemachineTransposer`），不是 v3 的 `CinemachineFollow`。
- WASD 会解除跟随，这是故意设计（手动接管）；想"点地面后重新跟随"，走选中变化或 `SetFollowTarget`。
- Ctrl 有两个含义（FOV 缩放 / 禁止 FollowOffset 缩放），加新快捷键前先避开它。
- 中键旋转只吃方向，所以鼠标灵敏度设置不会改变旋转速度；想调手感改 `rotationSpeed`。
- 选中高亮的还原必须成对：`OnDestroy`、`SetSelectedUnit`、`DeadState` 三处都会动选中状态。
- 死亡单位碰撞体会被关闭（`UnitDeadState`），所以"点尸体"走的是 `DeadUnit` 层 + `DeadEnemyLootInteraction`，
  不是普通选中射线。
- 世界点击先过 `EventSystem.IsPointerOverGameObject()` 再射线（见 `ui-panel-wiring` 第 3 节）。

## 8. 扩展手册

### 新增一种相机行为（如边界限制）
加到 `CameraController.HandleMovement/HandleFollow` 的末尾，统一在 `Update` 的固定顺序里执行
（移动 → 旋转 → 缩放 → 跟随）。注意 `followTarget` 为 null 时也要能工作。

### 新增一个可选单位入口（如点击世界单位选中）
调用 `UnitSelectedSystem.Instance.SetSelectedUnit(u)` 即可，**所有 UI/相机/跟随会自动响应**；
不要自己写 `isSelected = true`（会漏掉高亮、AP 订阅、技能栏刷新）。

### 新增一套玩家输入
优先扩展 `InputManager`（集中层掩码与语义化方法），而不是在各状态里散写 `Input.GetKey`。
若要迁到新输入系统，需要同时改 `activeInputHandler`、`.inputactions` 和所有消费方，属于跨系统改动。

## 9. 验证清单（unityMCP）

- 当前选中/跟随：`execute_code` 读 `UnitSelectedSystem.Instance.selectedUnit?.name`、
  `CameraController.Instance` 的 `followTarget`（私有，可反射）与相机位置。
- 遮挡：Play 模式下把镜头转到墙后，看目标是否变半透明；退出后材质是否恢复。
- 跟随：即时制下选中别的单位 → 相机应在 0.25s 内平滑过去；回合制下由回合开始驱动。
- 输入后端：读 `ProjectSettings/ProjectSettings.asset` 的 `activeInputHandler`（应为 2 = Both），
  确认新增输入没有假设 Only New。
- 视觉验证：`manage_camera screenshot` 抓 Game 视图对比。