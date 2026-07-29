using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 全局拖拽控制器（单例）。
/// 挂载到背包 UI 所在的 Canvas 上，管理物品拖拽的视觉反馈与落点检测。
///
/// 流程：
/// 1. ItemSlotUI 长按 0.2s → StartDrag() 显示半透明拖拽图标
/// 2. Update() 中拖拽图标跟随鼠标
/// 3. ItemSlotUI 松手 → EndDrag() GraphicRaycaster 检测落点 → 交换/转移 → 刷新 UI
/// </summary>
public class DragItemController : MonoBehaviour
{
    public static DragItemController Instance;

    [Header("拖拽参数")]
    [Tooltip("长按多久后开始拖拽（秒）")]
    [SerializeField] private float longPressDuration = 0.2f;

    [Tooltip("拖拽图标透明度（0~1）")]
    [SerializeField] private float dragAlpha = 0.75f;

    [Header("ScrollView")]
    [Tooltip("背包所在的 ScrollRect，拖拽期间自动禁用防止滚动")]
    [SerializeField] private ScrollRect scrollRect;

    /// <summary>长按阈值（秒），供 ItemSlotUI 协程使用</summary>
    public static float LongPressDuration { get; private set; }

    /// <summary>是否正在拖拽中</summary>
    public bool IsDragging { get; private set; }

    /// <summary>拖拽源槽位</summary>
    private ItemSlotUI sourceSlot;

    /// <summary>拖拽源所属单位</summary>
    private Unit sourceUnit;

    /// <summary>跟随鼠标的半透明图标</summary>
    private Image dragVisual;

    /// <summary>所在 Canvas 的 GraphicRaycaster（落点检测）</summary>
    private GraphicRaycaster raycaster;

    /// <summary>Raycast 结果复用列表</summary>
    private readonly List<RaycastResult> raycastResults = new List<RaycastResult>();

    #region 生命周期

    private void Awake()
    {
        if (Instance != null)
        {
            Debug.LogError($"[DragItemController] 存在多个实例！{transform} - {Instance}");
            Destroy(gameObject);
            return;
        }
        Instance = this;

        LongPressDuration = longPressDuration;

        raycaster = GetComponent<GraphicRaycaster>();
        if (raycaster == null)
        {
            raycaster = gameObject.AddComponent<GraphicRaycaster>();
        }

        CreateDragVisual();
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
        }
    }

    private void Update()
    {
        if (!IsDragging)
        {
            return;
        }

        // 拖拽源槽位被禁用（面板关闭等）→ 取消拖拽
        if (sourceSlot == null || !sourceSlot.gameObject.activeInHierarchy)
        {
            CancelDrag();
            return;
        }

        // 鼠标松开 → 结束拖拽。
        // 用 Input.GetMouseButton(0) 而非依赖 OnPointerUp，
        // 避免指针移出元素时 Unity 事件系统提前触发 PointerUp 导致拖拽中断。
        if (!Input.GetMouseButton(0))
        {
            EndDrag();
            return;
        }

        UpdateDragVisualPosition();
    }

    #endregion

    #region 拖拽视觉

    /// <summary>
    /// 创建拖拽时跟随鼠标的半透明图标。
    /// 作为 Canvas 的最后一个子节点（渲染在最上层），raycastTarget=false 不阻挡落点检测。
    /// </summary>
    private void CreateDragVisual()
    {
        GameObject go = new GameObject("__DragVisual__");
        go.transform.SetParent(transform, false);
        go.transform.SetAsLastSibling();

        dragVisual = go.AddComponent<Image>();
        dragVisual.raycastTarget = false;
        dragVisual.color = new Color(1f, 1f, 1f, dragAlpha);
        dragVisual.preserveAspect = true;

        RectTransform rt = go.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(56f, 56f);

        go.SetActive(false);
    }

    /// <summary>更新拖拽图标位置到当前鼠标坐标</summary>
    private void UpdateDragVisualPosition()
    {
        if (dragVisual == null)
        {
            return;
        }

        // Screen Space - Overlay Canvas：直接使用屏幕坐标
        dragVisual.transform.position = Input.mousePosition;
    }

    #endregion

    #region 公开接口

    /// <summary>
    /// 开始拖拽（由 ItemSlotUI 长按协程调用）。
    /// </summary>
    /// <param name="_slot">拖拽源槽位</param>
    /// <param name="_unit">源槽位所属单位</param>
    /// <param name="_icon">物品图标</param>
    public void StartDrag(ItemSlotUI _slot, Unit _unit, Sprite _icon)
    {
        if (_slot == null || _unit == null)
        {
            return;
        }

        sourceSlot = _slot;
        sourceUnit = _unit;
        IsDragging = true;

        // 拖拽期间禁用 ScrollView 滚动
        if (scrollRect != null)
        {
            scrollRect.enabled = false;
        }

        dragVisual.sprite = _icon;
        dragVisual.gameObject.SetActive(true);
        UpdateDragVisualPosition();
    }

    /// <summary>
    /// 结束拖拽（由 ItemSlotUI.OnPointerUp 调用）。
    /// 检测鼠标下的 ItemSlotUI，若有效则执行交换/转移，最后刷新 UI。
    /// </summary>
    public void EndDrag()
    {
        if (!IsDragging)
        {
            return;
        }

        ItemSlotUI targetSlot = GetSlotUnderPointer();

        if (targetSlot != null && targetSlot != sourceSlot)
        {
            ExecuteDrop(targetSlot);
        }

        Cleanup();
    }

    /// <summary>
    /// 取消拖拽（面板关闭等场景），不执行任何操作。
    /// </summary>
    public void CancelDrag()
    {
        if (IsDragging)
        {
            Cleanup();
        }
    }

    #endregion

    #region 内部逻辑

    /// <summary>
    /// 用 GraphicRaycaster 检测鼠标当前位置下的 ItemSlotUI。
    /// </summary>
    /// <returns>鼠标下的 ItemSlotUI，未找到返回 null</returns>
    private ItemSlotUI GetSlotUnderPointer()
    {
        if (raycaster == null || EventSystem.current == null)
        {
            return null;
        }

        PointerEventData pointerData = new PointerEventData(EventSystem.current);
        pointerData.position = Input.mousePosition;

        raycastResults.Clear();
        raycaster.Raycast(pointerData, raycastResults);

        for (int i = 0; i < raycastResults.Count; i++)
        {
            ItemSlotUI slot = raycastResults[i].gameObject.GetComponent<ItemSlotUI>();
            if (slot != null)
            {
                return slot;
            }
        }

        return null;
    }

    /// <summary>
    /// 执行物品转移/交换。
    /// </summary>
    private void ExecuteDrop(ItemSlotUI _targetSlot)
    {
        // 获取目标单位
        BagUI targetBag = _targetSlot.GetComponentInParent<BagUI>();
        if (targetBag == null)
        {
            return;
        }

        Unit targetUnit = targetBag.GetBelongedUnit();
        if (targetUnit == null)
        {
            return;
        }

        // 执行交换/转移
        PartyInventoryManager.Instance.SwapOrTransferItems(
            sourceUnit, sourceSlot.GetSlotIndex(),
            targetUnit, _targetSlot.GetSlotIndex()
        );

        // 刷新所有背包 UI
        if (PartyInventoryUI.Instance != null)
        {
            PartyInventoryUI.Instance.RefreshAllBags();
        }
    }

    /// <summary>清理拖拽状态</summary>
    private void Cleanup()
    {
        IsDragging = false;
        sourceSlot = null;
        sourceUnit = null;

        if (dragVisual != null)
        {
            dragVisual.gameObject.SetActive(false);
        }

        // 恢复 ScrollView 滚动
        if (scrollRect != null)
        {
            scrollRect.enabled = true;
        }
    }

    #endregion
}
