using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 回合顺序条 UI 控制器（双轮次布局）。
/// 挂载在 Canvas/TurnOrderPanel 上，管理所有单位头像的排序、高亮与动画。
///
/// 层级结构（在 Unity Inspector 中手动搭建）：
/// TurnOrderPanel（本脚本）
/// ├── CurrentViewport（Mask）
/// │   └── CurrentContent（HorizontalLayoutGroup + ContentSizeFitter，childAlignment=MiddleRight）
/// │       └── TurnPortraitUI（当前轮次头像，右对齐，锚点右侧=紧靠分隔符）
/// ├── Separator（轮次分隔线 Image）
/// └── NextViewport（Mask）
///     └── NextContent（HorizontalLayoutGroup + ContentSizeFitter，childAlignment=MiddleLeft）
///         └── TurnPortraitUI（下一轮次头像，左对齐，锚点左侧=紧靠分隔符）
///
/// 两侧队列紧靠分隔符：
/// - CurrentContent 的 RectTransform 锚点设在右边缘（pivot=右上），内容向左生长
/// - NextContent 的 RectTransform 锚点设在左边缘（pivot=左上），内容向右生长
/// - 代码在 Awake 中通过 SetupContentAnchors() 强制设置锚点
///
/// 敏捷排序：左右队列均按敏捷从高到低从左到右排列。
///
/// 动画说明：
/// - 行动结束：当前轮次头像下移淡出（0.3s），剩余头像向分隔符方向靠拢
/// - 轮次切换：右侧整体左滑进入左侧（0.4s），预生成新的右侧队列
/// </summary>
public class TurnOrderUI : MonoBehaviour
{
    [Header("预制体")]
    [Tooltip("单个单位头像预制体（需挂载 UnitPortraitUI 组件）")]
    [SerializeField] private GameObject turnPortraitPrefab;

    [Header("容器引用")]
    [Tooltip("当前轮次头像容器（左侧，挂载 HorizontalLayoutGroup）")]
    [SerializeField] private RectTransform currentContent;

    [Tooltip("下一轮次头像容器（右侧，挂载 HorizontalLayoutGroup）")]
    [SerializeField] private RectTransform nextContent;

    [Tooltip("轮次分隔线（位于左右容器之间）")]
    [SerializeField] private Image separator;

    /// <summary>TurnOrderPanel 自身的 CanvasGroup（回合制 alpha=1，即时制 alpha=0）</summary>
    private CanvasGroup turnOrderCanvasGroup;

    [Header("动画参数")]
    [Tooltip("行动结束/死亡移除动画时长（秒）")]
    [SerializeField] private float removeDuration = 0.3f;

    [Tooltip("新单位插入动画时长（秒）")]
    [SerializeField] private float insertDuration = 0.3f;

    [Tooltip("轮次切换动画时长（秒）")]
    [SerializeField] private float roundTransitionDuration = 0.4f;

    [Tooltip("头像下移/升起距离（像素）")]
    [SerializeField] private float verticalMoveDistance = 80f;

    #region 运行时状态

    /// <summary>当前轮次头像列表（左侧，正在行动中）</summary>
    private readonly List<UnitPortraitUI> currentPortraits = new List<UnitPortraitUI>();

    /// <summary>下一轮次头像列表（右侧，预览）</summary>
    private readonly List<UnitPortraitUI> nextPortraits = new List<UnitPortraitUI>();

    /// <summary>下一轮次容器原始父节点（动画复位用）</summary>
    private RectTransform nextContentOriginalParent;

    /// <summary>是否正在播放动画</summary>
    private bool isAnimating;

    /// <summary>排队等待播放的动画回调队列（FIFO）。
    /// 用队列而非单个字段：动画播放期间可能有多个事件（回合结束 + 新单位生成等）到来，
    /// 单字段会被后者覆盖导致前面的动画被静默丢弃，使回合条与实际状态脱节。</summary>
    private readonly Queue<Action> pendingAnimationQueue = new Queue<Action>();

    /// <summary>已绑定 OnDead 事件的 UnitStats 集合</summary>
    private readonly Dictionary<Unit, UnitStats> subscribedDeathEvents = new Dictionary<Unit, UnitStats>();

    #endregion

    #region Unity 生命周期

    private void Awake()
    {
        if (nextContent != null)
        {
            nextContentOriginalParent = (RectTransform)nextContent.parent;
        }

        turnOrderCanvasGroup = GetComponent<CanvasGroup>();

        // 强制设置锚点，使队列内容紧靠分隔符：
        // CurrentContent（左，childAlignment=MiddleRight）→ 右锚点靠分隔符，内容向左生长
        // NextContent  （右，childAlignment=MiddleLeft ）→ 左锚点靠分隔符，内容向右生长
        SetupContentAnchors();
    }

    /// <summary>
    /// 设置两个 Content 容器的 RectTransform 锚点，使其紧靠分隔符。
    /// CurrentContent 锚定到 Viewport 右边缘（靠分隔符），内容向左生长。
    /// NextContent 锚定到 Viewport 左边缘（靠分隔符），内容向右生长。
    /// 配合 HorizontalLayoutGroup 的 childAlignment 和 ContentSizeFitter 实现紧贴效果。
    /// </summary>
    private void SetupContentAnchors()
    {
        if (currentContent != null)
        {
            // 右对齐：锚点和轴心都在右侧，内容从右向左生长
            currentContent.anchorMin = new Vector2(1f, 0.5f);
            currentContent.anchorMax = new Vector2(1f, 0.5f);
            currentContent.pivot = new Vector2(1f, 0.5f);
            currentContent.anchoredPosition = Vector2.zero;
        }

        if (nextContent != null)
        {
            // 左对齐：锚点和轴心都在左侧，内容从左向右生长
            nextContent.anchorMin = new Vector2(0f, 0.5f);
            nextContent.anchorMax = new Vector2(0f, 0.5f);
            nextContent.pivot = new Vector2(0f, 0.5f);
            nextContent.anchoredPosition = Vector2.zero;
        }
    }

    private void Start()
    {
        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.OnTurnStarted += OnTurnStarted;
            TurnManager.Instance.OnTurnEnded += OnTurnEnded;
            TurnManager.Instance.OnRoundCompleted += OnRoundCompleted;
            TurnManager.Instance.OnCombatStart += OnCombatStart;
            TurnManager.Instance.OnCombatEnd += OnCombatEnd;
        }

        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.OnModeChanged += OnModeChanged;
        }

        Unit.OnUnitSpawn += OnUnitSpawned;

        if (GameModeManager.Instance != null
            && GameModeManager.Instance.CurrentMode == GameMode.TurnBased)
        {
            InitializeDisplay();
        }
    }

    private void OnDestroy()
    {
        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.OnTurnStarted -= OnTurnStarted;
            TurnManager.Instance.OnTurnEnded -= OnTurnEnded;
            TurnManager.Instance.OnRoundCompleted -= OnRoundCompleted;
            TurnManager.Instance.OnCombatStart -= OnCombatStart;
            TurnManager.Instance.OnCombatEnd -= OnCombatEnd;
        }

        if (GameModeManager.Instance != null)
        {
            GameModeManager.Instance.OnModeChanged -= OnModeChanged;
        }

        Unit.OnUnitSpawn -= OnUnitSpawned;
        UnsubscribeAllDeathEvents();
    }

    #endregion

    #region 事件处理

    private void OnTurnStarted(Unit _unit)
    {
        if (_unit == null)
        {
            return;
        }

        for (int i = 0; i < currentPortraits.Count; i++)
        {
            if (currentPortraits[i] != null)
            {
                currentPortraits[i].SetHighlighted(currentPortraits[i].Unit == _unit);
            }
        }
    }

    private void OnTurnEnded(Unit _unit)
    {
        if (_unit == null)
        {
            return;
        }

        UnitPortraitUI portrait = FindPortraitInList(currentPortraits, _unit);
        if (portrait == null)
        {
            return;
        }

        StartOrEnqueueAnimation(() => StartCoroutine(AnimateRemoveFromCurrent(portrait)));
    }

    /// <summary>
    /// 战斗开始：重建头像显示。
    /// 正常流程中由 OnModeChanged 触发初始化，但回合中途触发战斗时模式不变，
    /// OnModeChanged 不会触发，因此需要单独监听 OnCombatStart 来刷新 UI。
    /// </summary>
    private void OnCombatStart()
    {
        if (GameModeManager.Instance == null
            || GameModeManager.Instance.CurrentMode != GameMode.TurnBased)
        {
            return;
        }

        InitializeDisplay();
    }

    private void OnRoundCompleted()
    {
        UnsubscribeAllDeathEvents();
        StartOrEnqueueAnimation(() => StartCoroutine(AnimateRoundTransition()));
    }

    private void OnCombatEnd()
    {
        StopAllCoroutines();
        UnsubscribeAllDeathEvents();
        ClearAllImmediate();
        isAnimating = false;
        pendingAnimationQueue.Clear();

        // 确保 nextContent 回到原始父节点下（动画期间可能被临时 reparent 到了 TurnOrderPanel）
        if (nextContent != null && nextContentOriginalParent != null
            && nextContent.parent != nextContentOriginalParent)
        {
            nextContent.SetParent(nextContentOriginalParent, false);
        }
    }

    private void OnModeChanged(GameMode _oldMode, GameMode _newMode)
    {
        if (_newMode == GameMode.TurnBased)
        {
            SetTurnOrderAlpha(1f);
            InitializeDisplay();
        }
        else
        {
            SetTurnOrderAlpha(0f);

            StopAllCoroutines();
            UnsubscribeAllDeathEvents();
            ClearAllImmediate();
            isAnimating = false;
            pendingAnimationQueue.Clear();

            // 确保 nextContent 回到原始父节点下
            if (nextContent != null && nextContentOriginalParent != null
                && nextContent.parent != nextContentOriginalParent)
            {
                nextContent.SetParent(nextContentOriginalParent, false);
            }
        }
    }

    private void OnUnitSpawned(Unit _unit)
    {
        if (_unit == null)
        {
            return;
        }

        if (GameModeManager.Instance == null
            || GameModeManager.Instance.CurrentMode != GameMode.TurnBased)
        {
            return;
        }

        if (FindPortraitInList(currentPortraits, _unit) != null
            || FindPortraitInList(nextPortraits, _unit) != null)
        {
            return;
        }

        StartOrEnqueueAnimation(() => StartCoroutine(AnimateInsertToBoth(_unit)));
    }

    #endregion

    #region 初始化

    public void InitializeDisplay()
    {
        ClearAllImmediate();
        UnsubscribeAllDeathEvents();

        // 确保 nextContent 在正确的父节点下（动画期间可能被临时 reparent）
        if (nextContent != null && nextContentOriginalParent != null
            && nextContent.parent != nextContentOriginalParent)
        {
            nextContent.SetParent(nextContentOriginalParent, false);
        }

        // 构建当前轮次（从 TurnManager）
        RebuildCurrentFromTurnManager();

        // 构建下一轮次（所有存活单位按敏捷排序）
        RebuildNextFromAliveUnits();

        // 高亮当前行动单位
        HighlightCurrentUnit();

        // 强制布局
        if (currentContent != null)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(currentContent);
        }
        if (nextContent != null)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(nextContent);
        }
    }

    /// <summary>从 TurnManager 获取当前轮次顺序并构建头像。</summary>
    private void RebuildCurrentFromTurnManager()
    {
        ClearContainer(currentContent, currentPortraits);

        if (TurnManager.Instance == null)
        {
            return;
        }

        List<Unit> turnOrder = TurnManager.Instance.GetTurnOrder();
        if (turnOrder == null || turnOrder.Count == 0)
        {
            return;
        }

        turnOrder.Sort(ByAgilityDescending);

        for (int i = 0; i < turnOrder.Count; i++)
        {
            Unit unit = turnOrder[i];
            if (unit == null)
            {
                continue;
            }

            // 跳过已死亡的单位（turnOrder 中可能残留尚未清理的死亡单位）
            UnitStats stats = unit.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead())
            {
                continue;
            }

            UnitPortraitUI portrait = CreatePortrait(unit, currentContent);
            if (portrait != null)
            {
                currentPortraits.Add(portrait);
                SubscribeDeathEvent(unit);
            }
        }
    }

    /// <summary>从所有存活单位构建下一轮次预览（按敏捷降序）。</summary>
    private void RebuildNextFromAliveUnits()
    {
        ClearContainer(nextContent, nextPortraits);

        List<Unit> aliveUnits = GetAliveUnitsSortedByAgility();
        if (aliveUnits == null || aliveUnits.Count == 0)
        {
            return;
        }

        for (int i = 0; i < aliveUnits.Count; i++)
        {
            Unit unit = aliveUnits[i];
            if (unit == null)
            {
                continue;
            }

            UnitPortraitUI portrait = CreatePortrait(unit, nextContent);
            if (portrait != null)
            {
                nextPortraits.Add(portrait);
                SubscribeDeathEvent(unit);
            }
        }
    }

    #endregion

    #region 动画：当前轮次移除（行动结束）

    /// <summary>
    /// 当前轮次头像下移淡出，剩余头像向分隔符方向靠拢填补空位。
    /// 使用 LayoutRebuild 自动计算目标位置，无需手动判断位移方向。
    /// 下一轮次预览保持不变。
    /// </summary>
    private IEnumerator AnimateRemoveFromCurrent(UnitPortraitUI _portrait)
    {
        if (_portrait == null)
        {
            isAnimating = false;
            ProcessPendingAnimation();
            yield break;
        }

        int index = currentPortraits.IndexOf(_portrait);
        if (index < 0)
        {
            isAnimating = false;
            ProcessPendingAnimation();
            yield break;
        }

        // 仅在单位不再出现在 nextPortraits 中时才取消死亡订阅。
        // 当前轮次头像被移除后，该单位的下一轮次头像仍然存在，
        // 若此期间单位死亡，仍需通过 OnDead 事件清理 nextPortraits 中的头像。
        // 无条件取消订阅会导致死亡事件丢失 → 已死亡单位的头像残留在下一轮队列中。
        if (_portrait.Unit != null && FindPortraitInList(nextPortraits, _portrait.Unit) == null)
        {
            UnsubscribeDeathEvent(_portrait.Unit);
        }

        // 记录被移除头像的本地位置（reparent 后用于动画）
        RectTransform portraitRt = (RectTransform)_portrait.transform;
        Vector3 portraitStartLocalPos = portraitRt.localPosition;

        // 记录所有剩余头像的起始位置
        Dictionary<UnitPortraitUI, Vector3> remainingStartPositions = new Dictionary<UnitPortraitUI, Vector3>();
        for (int i = 0; i < currentPortraits.Count; i++)
        {
            UnitPortraitUI p = currentPortraits[i];
            if (p != null && p != _portrait && p.gameObject.activeSelf)
            {
                remainingStartPositions[p] = p.AnimatedLocalPosition;
            }
        }

        // 将被移除头像从列表中移除，并从 layout 容器中移出（挂到 TurnOrderPanel 下保持世界位置）
        currentPortraits.RemoveAt(index);
        portraitRt.SetParent((RectTransform)transform, true);

        // 强制布局获取剩余头像的正确目标位置
        if (currentContent != null)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(currentContent);
        }

        Dictionary<UnitPortraitUI, Vector3> remainingTargetPositions = new Dictionary<UnitPortraitUI, Vector3>();
        foreach (var kvp in remainingStartPositions)
        {
            if (kvp.Key != null)
            {
                remainingTargetPositions[kvp.Key] = kvp.Key.AnimatedLocalPosition;
            }
        }

        // 将剩余头像恢复到起始位置，准备动画
        foreach (var kvp in remainingStartPositions)
        {
            if (kvp.Key != null)
            {
                kvp.Key.AnimatedLocalPosition = kvp.Value;
            }
        }

        // 动画：被移除头像下移淡出 + 剩余头像平滑滑到新位置
        float elapsed = 0f;
        while (elapsed < removeDuration)
        {
            elapsed += Time.deltaTime;
            float t = EaseOutCubic(elapsed / removeDuration);

            // 被移除头像：下移 + 淡出
            if (_portrait != null)
            {
                _portrait.AnimatedLocalPosition = portraitStartLocalPos
                    + new Vector3(0f, -verticalMoveDistance * t, 0f);
                _portrait.SetAlpha(1f - t);
            }

            // 剩余头像：从起始位置滑动到目标布局位置
            foreach (var kvp in remainingStartPositions)
            {
                UnitPortraitUI p = kvp.Key;
                if (p != null && remainingTargetPositions.ContainsKey(p))
                {
                    p.AnimatedLocalPosition = Vector3.Lerp(
                        kvp.Value, remainingTargetPositions[p], t);
                }
            }

            yield return null;
        }

        // 销毁被移除的头像
        if (_portrait != null)
        {
            Destroy(_portrait.gameObject);
        }

        // 确保所有剩余头像精确到达布局目标位置
        foreach (var kvp in remainingTargetPositions)
        {
            if (kvp.Key != null)
            {
                kvp.Key.AnimatedLocalPosition = kvp.Value;
            }
        }

        if (currentContent != null)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(currentContent);
        }

        isAnimating = false;
        ProcessPendingAnimation();
    }

    #endregion

    #region 动画：轮次切换（右侧整体滑入左侧）

    /// <summary>
    /// 一轮结束 → 右侧队列整体左滑到左侧位置（成为新的当前轮次），
    /// 同时旧的当前轮次（如果还有剩余头像）淡出左移。
    /// 动画结束后预生成新的右侧队列。
    ///
    /// 实现要点（幽灵副本方案）：
    /// 1. 记录 nextContent 中所有头像的世界位置作为动画起点（右侧）
    /// 2. 临时将头像迁入 currentContent 并强制布局，记录目标世界位置（左侧）
    /// 3. 还原头像，在 TurnOrderPanel 层级创建临时副本做世界空间滑动动画
    /// 4. 动画结束后销毁副本，正式迁入 + 重建下一轮次
    ///
    /// 此方案与容器锚点无关，始终使用真实布局位置计算滑动距离。
    /// </summary>
    private IEnumerator AnimateRoundTransition()
    {
        if (currentContent == null || nextContent == null)
        {
            isAnimating = false;
            ProcessPendingAnimation();
            yield break;
        }

        RectTransform turnOrderPanel = (RectTransform)transform;

        // 确保布局正确
        LayoutRebuilder.ForceRebuildLayoutImmediate(currentContent);
        LayoutRebuilder.ForceRebuildLayoutImmediate(nextContent);

        // ===== 1. 记录旧当前轮次头像（用于淡出动画）=====
        List<UnitPortraitUI> oldCurrent = new List<UnitPortraitUI>(currentPortraits);
        Dictionary<UnitPortraitUI, Vector3> oldCurrentStartPositions = new Dictionary<UnitPortraitUI, Vector3>();
        for (int i = 0; i < oldCurrent.Count; i++)
        {
            if (oldCurrent[i] != null)
            {
                oldCurrentStartPositions[oldCurrent[i]] = oldCurrent[i].AnimatedLocalPosition;
            }
        }
        bool hasOldCurrent = oldCurrent.Count > 0;

        // ===== 2. 收集 nextContent 子对象信息 =====
        List<Transform> nextChildren = new List<Transform>();
        List<UnitPortraitUI> nextPortraitComps = new List<UnitPortraitUI>();
        for (int i = 0; i < nextContent.childCount; i++)
        {
            Transform child = nextContent.GetChild(i);
            UnitPortraitUI comp = child.GetComponent<UnitPortraitUI>();
            if (comp != null)
            {
                nextChildren.Add(child);
                nextPortraitComps.Add(comp);
            }
        }

        if (nextChildren.Count == 0)
        {
            // 下一轮次无头像：直接清理并重建
            for (int i = 0; i < oldCurrent.Count; i++)
            {
                if (oldCurrent[i] != null) { Destroy(oldCurrent[i].gameObject); }
            }
            currentPortraits.Clear();
            RebuildNextFromAliveUnits();
            LayoutRebuilder.ForceRebuildLayoutImmediate(nextContent);
            isAnimating = false;
            ProcessPendingAnimation();
            yield break;
        }

        // ===== 3. 记录动画起点（nextContent 子对象当前世界位置）=====
        List<Vector3> startWorldPositions = new List<Vector3>();
        for (int i = 0; i < nextChildren.Count; i++)
        {
            startWorldPositions.Add(nextChildren[i].position);
        }

        // ===== 4. 计算动画终点：临时迁入 currentContent 布局后的世界位置 =====
        // 先保存原始 sibling indices（相对于 nextContent）
        int[] siblingIndices = new int[nextChildren.Count];
        for (int i = 0; i < nextChildren.Count; i++)
        {
            siblingIndices[i] = nextChildren[i].GetSiblingIndex();
        }

        // 迁入 currentContent
        for (int i = 0; i < nextChildren.Count; i++)
        {
            nextChildren[i].SetParent(currentContent, false);
        }
        LayoutRebuilder.ForceRebuildLayoutImmediate(currentContent);

        List<Vector3> endWorldPositions = new List<Vector3>();
        for (int i = 0; i < nextChildren.Count; i++)
        {
            endWorldPositions.Add(nextChildren[i].position);
        }

        // 迁回 nextContent 并恢复 sibling 顺序
        for (int i = 0; i < nextChildren.Count; i++)
        {
            nextChildren[i].SetParent(nextContent, false);
            nextChildren[i].SetSiblingIndex(siblingIndices[i]);
        }
        LayoutRebuilder.ForceRebuildLayoutImmediate(nextContent);

        // ===== 5. 创建幽灵副本（挂在 TurnOrderPanel 下）=====
        List<GameObject> ghosts = new List<GameObject>();
        List<CanvasGroup> ghostCanvasGroups = new List<CanvasGroup>();
        for (int i = 0; i < nextChildren.Count; i++)
        {
            GameObject ghost = Instantiate(nextChildren[i].gameObject, turnOrderPanel);
            ghost.transform.position = startWorldPositions[i];
            // 禁用副本上的交互组件，仅作视觉展示
            UnitPortraitUI ghostUI = ghost.GetComponent<UnitPortraitUI>();
            if (ghostUI != null)
            {
                ghostUI.SetAlpha(1f);
            }
            CanvasGroup cg = ghost.GetComponent<CanvasGroup>();
            if (cg == null)
            {
                cg = ghost.AddComponent<CanvasGroup>();
            }
            ghostCanvasGroups.Add(cg);
            ghosts.Add(ghost);
        }

        // 隐藏真实 nextContent 子对象（动画期间不可见）
        for (int i = 0; i < nextPortraitComps.Count; i++)
        {
            if (nextPortraitComps[i] != null)
            {
                nextPortraitComps[i].SetAlpha(0f);
            }
        }

        // ===== 6. 执行动画：幽灵副本左滑 + 旧当前淡出 =====
        float elapsed = 0f;
        while (elapsed < roundTransitionDuration)
        {
            elapsed += Time.deltaTime;
            float t = EaseInOutCubic(elapsed / roundTransitionDuration);

            // 幽灵副本：从右侧滑到左侧
            for (int i = 0; i < ghosts.Count; i++)
            {
                if (ghosts[i] != null)
                {
                    ghosts[i].transform.position = Vector3.Lerp(
                        startWorldPositions[i], endWorldPositions[i], t);
                }
            }

            // 旧当前轮次：左移淡出
            if (hasOldCurrent)
            {
                for (int i = 0; i < oldCurrent.Count; i++)
                {
                    UnitPortraitUI p = oldCurrent[i];
                    if (p != null && oldCurrentStartPositions.ContainsKey(p))
                    {
                        p.AnimatedLocalPosition = Vector3.Lerp(
                            oldCurrentStartPositions[p],
                            oldCurrentStartPositions[p] + new Vector3(-100f, 0f, 0f),
                            t);
                        p.SetAlpha(1f - t);
                    }
                }
            }

            yield return null;
        }

        // ===== 7. 动画结束：销毁幽灵 + 销毁旧当前 + 正式迁移 + 重建下一轮次 =====
        for (int i = 0; i < ghosts.Count; i++)
        {
            if (ghosts[i] != null) { Destroy(ghosts[i]); }
        }
        ghosts.Clear();

        for (int i = 0; i < oldCurrent.Count; i++)
        {
            if (oldCurrent[i] != null) { Destroy(oldCurrent[i].gameObject); }
        }
        currentPortraits.Clear();

        // 正式迁移：nextContent 子对象 → currentContent
        MoveChildrenToContainer(nextContent, currentContent, worldPositionStays: false);

        // 恢复之前被隐藏的 nextPortraitComps 的 alpha（动画期间设为了 0）
        for (int i = 0; i < nextPortraitComps.Count; i++)
        {
            if (nextPortraitComps[i] != null)
            {
                nextPortraitComps[i].SetAlpha(1f);
            }
        }

        LayoutRebuilder.ForceRebuildLayoutImmediate(currentContent);

        // 交换列表引用
        currentPortraits.AddRange(nextPortraits);
        nextPortraits.Clear();

        // 重建下一轮次
        RebuildNextFromAliveUnits();
        if (nextContent != null)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(nextContent);
        }

        // 高亮 + 分隔线闪烁
        HighlightCurrentUnit();
        if (separator != null)
        {
            separator.gameObject.SetActive(true);
            StartCoroutine(FlashSeparator());
        }

        isAnimating = false;
        ProcessPendingAnimation();
    }

    /// <summary>
    /// 将源容器的所有子对象移动到目标容器。
    /// </summary>
    private void MoveChildrenToContainer(RectTransform _from, RectTransform _to, bool worldPositionStays = false)
    {
        if (_from == null || _to == null)
        {
            return;
        }

        while (_from.childCount > 0)
        {
            Transform child = _from.GetChild(0);
            child.SetParent(_to, worldPositionStays);
        }
    }

    #endregion

    #region 动画：新单位插入到两侧

    /// <summary>
    /// 新单位加入战斗：
    /// - currentContent：始终插入末尾（新单位当前轮次排最后），下一轮 BuildTurnOrder 按敏捷重排。
    /// - nextContent：按敏捷降序插入正确位置（预览下一轮排序）。
    /// </summary>
    private IEnumerator AnimateInsertToBoth(Unit _unit)
    {
        if (_unit == null || turnPortraitPrefab == null)
        {
            isAnimating = false;
            ProcessPendingAnimation();
            yield break;
        }

        // ===== 在 nextContent 中插入（带动画）=====
        if (nextContent != null)
        {
            int insertIndex = FindInsertIndexInList(nextPortraits, _unit);
            if (insertIndex < 0)
            {
                insertIndex = nextPortraits.Count;
            }

            // 记录现有头像的当前本地位置（布局位置）
            Dictionary<UnitPortraitUI, Vector3> oldPositions = new Dictionary<UnitPortraitUI, Vector3>();
            for (int i = 0; i < nextPortraits.Count; i++)
            {
                if (nextPortraits[i] != null)
                {
                    oldPositions[nextPortraits[i]] = nextPortraits[i].AnimatedLocalPosition;
                }
            }

            // 创建并插入新头像
            GameObject go = Instantiate(turnPortraitPrefab, nextContent);
            go.transform.SetSiblingIndex(insertIndex);
            UnitPortraitUI newPortrait = go.GetComponent<UnitPortraitUI>();
            if (newPortrait == null)
            {
                Destroy(go);
                isAnimating = false;
                ProcessPendingAnimation();
                yield break;
            }

            newPortrait.Setup(_unit, _unit.Avatar);
            newPortrait.SetAlpha(0f);
            nextPortraits.Insert(insertIndex, newPortrait);
            SubscribeDeathEvent(_unit);

            // 强制布局后记录所有头像的目标位置
            LayoutRebuilder.ForceRebuildLayoutImmediate(nextContent);
            Dictionary<UnitPortraitUI, Vector3> targetPositions = new Dictionary<UnitPortraitUI, Vector3>();
            for (int i = 0; i < nextPortraits.Count; i++)
            {
                if (nextPortraits[i] != null)
                {
                    targetPositions[nextPortraits[i]] = nextPortraits[i].AnimatedLocalPosition;
                }
            }

            // 将新头像移到下方作为起始动画位置
            Vector3 newTargetPos = targetPositions[newPortrait];
            Vector3 newStartPos = newTargetPos + new Vector3(0f, -verticalMoveDistance, 0f);
            newPortrait.AnimatedLocalPosition = newStartPos;

            // 将现有头像恢复到旧布局位置（强制布局已覆盖了它们的位置）
            foreach (var kvp in oldPositions)
            {
                if (kvp.Key != null)
                {
                    kvp.Key.AnimatedLocalPosition = kvp.Value;
                }
            }

            // 动画：新头像从下方升起 + 所有头像滑到目标位置
            float elapsed = 0f;
            while (elapsed < insertDuration)
            {
                elapsed += Time.deltaTime;
                float t = EaseOutBack(elapsed / insertDuration);

                newPortrait.AnimatedLocalPosition = Vector3.Lerp(newStartPos, newTargetPos, t);
                newPortrait.SetAlpha(Mathf.Lerp(0f, 1f, t));

                foreach (var kvp in oldPositions)
                {
                    UnitPortraitUI p = kvp.Key;
                    if (p != null && targetPositions.ContainsKey(p))
                    {
                        p.AnimatedLocalPosition = Vector3.Lerp(kvp.Value, targetPositions[p], t);
                    }
                }

                yield return null;
            }

            // 确保所有头像精确到位
            foreach (var kvp in targetPositions)
            {
                if (kvp.Key != null)
                {
                    kvp.Key.AnimatedLocalPosition = kvp.Value;
                }
            }
            newPortrait.SetAlpha(1f);
            LayoutRebuilder.ForceRebuildLayoutImmediate(nextContent);
        }

        // ===== 在 currentContent 中同步插入（始终末尾，不按敏捷排序）=====
        // 新单位在当前轮次排最后行动；下一轮 BuildTurnOrder 会按敏捷重新排序
        if (currentContent != null)
        {
            UnitPortraitUI curPortrait = CreatePortrait(_unit, currentContent);
            if (curPortrait != null)
            {
                // 末尾插入：新头像作为当前容器最后一个子对象
                // currentContent 锚点右侧 + childAlignment=MiddleRight → 最后一个 sibling 在最左侧
                curPortrait.transform.SetAsLastSibling();
                currentPortraits.Add(curPortrait);
                SubscribeDeathEvent(_unit);
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(currentContent);
        }

        isAnimating = false;
        ProcessPendingAnimation();
    }

    #endregion

    #region 辅助方法

    /// <summary>在指定列表中查找头像。</summary>
    private UnitPortraitUI FindPortraitInList(List<UnitPortraitUI> _list, Unit _unit)
    {
        for (int i = 0; i < _list.Count; i++)
        {
            if (_list[i] != null && _list[i].Unit == _unit)
            {
                return _list[i];
            }
        }
        return null;
    }

    /// <summary>确定新单位在指定列表中的插入位置（按 Agility 降序，最高敏捷在前）。</summary>
    private int FindInsertIndexInList(List<UnitPortraitUI> _list, Unit _unit)
    {
        if (_unit == null)
        {
            return _list.Count;
        }

        UnitStats newStats = _unit.GetComponent<UnitStats>();
        int newAgi = (newStats != null) ? newStats.agility.GetValue() : 0;

        for (int i = 0; i < _list.Count; i++)
        {
            UnitPortraitUI p = _list[i];
            if (p == null || p.Unit == null)
            {
                continue;
            }

            UnitStats stats = p.Unit.GetComponent<UnitStats>();
            int agi = (stats != null) ? stats.agility.GetValue() : 0;

            if (newAgi >= agi)
            {
                return i;
            }
        }

        return _list.Count;
    }

    /// <summary>获取 TurnOrderUI 应显示的单位列表（与 TurnManager.BuildTurnOrder 逻辑一致）。</summary>
    private List<Unit> GetAliveUnitsSortedByAgility()
    {
        List<Unit> result = new List<Unit>();

        if (UnitManager.Instance == null)
        {
            return result;
        }

        // 战斗列表非空 → 仅显示战斗参与单位（与 TurnManager.BuildTurnOrder 一致）
        List<Unit> combatList = UnitManager.Instance.GetCombatUnitList();
        List<Unit> sourceList = (combatList != null && combatList.Count > 0)
            ? combatList
            : UnitManager.Instance.GetFriendlyUnitList();

        if (sourceList == null)
        {
            return result;
        }

        for (int i = 0; i < sourceList.Count; i++)
        {
            Unit unit = sourceList[i];
            if (unit == null)
            {
                continue;
            }

            UnitStats stats = unit.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead())
            {
                continue;
            }

            result.Add(unit);
        }

        result.Sort(ByAgilityDescending);
        return result;
    }

    /// <summary>创建单个头像并挂到指定父容器下。</summary>
    private UnitPortraitUI CreatePortrait(Unit _unit, RectTransform _parent)
    {
        if (turnPortraitPrefab == null || _parent == null || _unit == null)
        {
            return null;
        }

        GameObject go = Instantiate(turnPortraitPrefab, _parent);
        UnitPortraitUI portrait = go.GetComponent<UnitPortraitUI>();
        if (portrait == null)
        {
            Debug.LogWarning($"TurnOrderUI: turnPortraitPrefab 上未找到 UnitPortraitUI 组件。");
            Destroy(go);
            return null;
        }

        portrait.Setup(_unit, _unit.Avatar);
        portrait.ResetToDefault();
        return portrait;
    }

    /// <summary>设置 TurnOrderPanel 整体透明度（通过自身 CanvasGroup）。</summary>
    private void SetTurnOrderAlpha(float _alpha)
    {
        if (turnOrderCanvasGroup != null)
        {
            turnOrderCanvasGroup.alpha = Mathf.Clamp01(_alpha);
        }
    }

    /// <summary>
    /// 反转容器内所有子对象的 sibling 顺序。
    /// </summary>
    private static void ReverseChildOrder(RectTransform _container)
    {
        if (_container == null)
        {
            return;
        }

        int count = _container.childCount;
        for (int i = count - 1; i >= 0; i--)
        {
            _container.GetChild(i).SetAsLastSibling();
        }
    }

    /// <summary>清空容器并销毁所有子对象。</summary>
    private void ClearContainer(RectTransform _container, List<UnitPortraitUI> _list)
    {
        // 先清理列表中的引用
        _list.Clear();

        if (_container == null)
        {
            return;
        }

        // 先 Detach 所有子对象（立即从布局中移除，不影响同帧重建时的 sibling index），
        // 再用 Destroy 延迟销毁（避免 DestroyImmediate 在动画事件回调中报错）。
        for (int i = _container.childCount - 1; i >= 0; i--)
        {
            Transform child = _container.GetChild(i);
            if (child != null)
            {
                child.SetParent(null);
                Destroy(child.gameObject);
            }
        }
    }

    /// <summary>清空所有头像（两侧 + 列表）。</summary>
    private void ClearAllImmediate()
    {
        ClearContainer(currentContent, currentPortraits);
        ClearContainer(nextContent, nextPortraits);

        // 清理动画期间被 reparent 到 TurnOrderPanel 下的孤儿头像（动画被中断时残留）
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            UnitPortraitUI portrait = transform.GetChild(i).GetComponent<UnitPortraitUI>();
            if (portrait != null)
            {
                portrait.transform.SetParent(null);
                Destroy(portrait.gameObject);
            }
        }
    }

    /// <summary>高亮当前 TurnManager 的 CurrentTurnUnit。</summary>
    private void HighlightCurrentUnit()
    {
        if (TurnManager.Instance == null || TurnManager.Instance.CurrentTurnUnit == null)
        {
            return;
        }

        Unit currentUnit = TurnManager.Instance.CurrentTurnUnit;
        for (int i = 0; i < currentPortraits.Count; i++)
        {
            if (currentPortraits[i] != null)
            {
                currentPortraits[i].SetHighlighted(currentPortraits[i].Unit == currentUnit);
            }
        }
    }

    private void StartOrEnqueueAnimation(Action _coroutineStarter)
    {
        if (_coroutineStarter == null)
        {
            return;
        }

        if (isAnimating)
        {
            // 播放中：入队，不覆盖已排队的动画（避免静默丢弃）
            pendingAnimationQueue.Enqueue(_coroutineStarter);
        }
        else
        {
            isAnimating = true;
            _coroutineStarter.Invoke();
        }
    }

    private void ProcessPendingAnimation()
    {
        if (pendingAnimationQueue.Count > 0)
        {
            // 取出下一个排队动画。重新置 isAnimating=true，
            // 使该动画运行期间新到来的请求继续入队而非并发启动。
            Action callback = pendingAnimationQueue.Dequeue();
            isAnimating = true;
            callback?.Invoke();
        }
    }

    /// <summary>按 Agility 降序比较两个 Unit。</summary>
    private static int ByAgilityDescending(Unit a, Unit b)
    {
        UnitStats sa = a != null ? a.GetComponent<UnitStats>() : null;
        UnitStats sb = b != null ? b.GetComponent<UnitStats>() : null;
        int agiA = (sa != null) ? sa.agility.GetValue() : 0;
        int agiB = (sb != null) ? sb.agility.GetValue() : 0;
        return agiB.CompareTo(agiA);
    }

    #endregion

    #region 死亡事件

    private void SubscribeDeathEvent(Unit _unit)
    {
        if (_unit == null || subscribedDeathEvents.ContainsKey(_unit))
        {
            return;
        }

        UnitStats stats = _unit.GetComponent<UnitStats>();
        if (stats != null)
        {
            stats.OnDead += OnUnitDied;
            subscribedDeathEvents[_unit] = stats;
        }
    }

    private void UnsubscribeDeathEvent(Unit _unit)
    {
        if (_unit == null)
        {
            return;
        }

        if (subscribedDeathEvents.TryGetValue(_unit, out UnitStats stats))
        {
            if (stats != null)
            {
                stats.OnDead -= OnUnitDied;
            }
            subscribedDeathEvents.Remove(_unit);
        }
    }

    private void UnsubscribeAllDeathEvents()
    {
        foreach (var kvp in subscribedDeathEvents)
        {
            if (kvp.Value != null)
            {
                kvp.Value.OnDead -= OnUnitDied;
            }
        }
        subscribedDeathEvents.Clear();
    }

    /// <summary>
    /// 单位死亡：从两侧列表中同时移除（不区分当前/下一轮次）。
    /// </summary>
    private void OnUnitDied(object _sender, EventArgs _e)
    {
        UnitStats stats = _sender as UnitStats;
        if (stats == null)
        {
            return;
        }

        Unit deadUnit = stats.GetUnit();
        if (deadUnit == null)
        {
            return;
        }

        UnsubscribeDeathEvent(deadUnit);

        // 从当前轮次移除
        UnitPortraitUI curPortrait = FindPortraitInList(currentPortraits, deadUnit);
        if (curPortrait != null)
        {
            currentPortraits.Remove(curPortrait);
            if (curPortrait != null)
            {
                // Detach 后延迟销毁：OnUnitDied 可能在动画事件回调链中被触发
                // （如 SwordSlash → Die → OnDead），DestroyImmediate 会报错。
                curPortrait.transform.SetParent(null);
                Destroy(curPortrait.gameObject);
            }

            if (currentContent != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(currentContent);
            }
        }

        // 从下一轮次移除
        UnitPortraitUI nextPortrait = FindPortraitInList(nextPortraits, deadUnit);
        if (nextPortrait != null)
        {
            nextPortraits.Remove(nextPortrait);
            if (nextPortrait != null)
            {
                nextPortrait.transform.SetParent(null);
                Destroy(nextPortrait.gameObject);
            }

            if (nextContent != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(nextContent);
            }
        }
    }

    #endregion

    #region 分隔线闪烁

    private IEnumerator FlashSeparator()
    {
        if (separator == null)
        {
            yield break;
        }

        separator.color = new Color(1f, 1f, 1f, 0.8f);
        yield return new WaitForSeconds(0.5f);

        float fadeDuration = 0.3f;
        float elapsed = 0f;
        while (elapsed < fadeDuration)
        {
            elapsed += Time.deltaTime;
            float t = elapsed / fadeDuration;
            separator.color = new Color(1f, 1f, 1f, Mathf.Lerp(0.8f, 0f, t));
            yield return null;
        }

        separator.gameObject.SetActive(false);
    }

    #endregion

    #region 缓动函数

    private static float EaseOutCubic(float t)
    {
        float u = 1f - t;
        return 1f - u * u * u;
    }

    private static float EaseInOutCubic(float t)
    {
        if (t < 0.5f)
        {
            return 4f * t * t * t;
        }

        float u = -2f * t + 2f;
        return 1f - u * u * u * 0.5f;
    }

    private static float EaseOutBack(float t)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        float u = t - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }

    #endregion
}
