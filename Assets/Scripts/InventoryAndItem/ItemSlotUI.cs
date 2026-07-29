using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;


public class ItemSlotUI : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerEnterHandler, IPointerExitHandler
{
    [SerializeField] private Image itemImage;
    [SerializeField] private TextMeshProUGUI itemText;

    [Header("右键转移菜单")]
    [Tooltip("挂载 ItemTransferMenu 组件的 GameObject（右键时弹出）。子类（EnemyLootSlotUI）可复用。")]
    [SerializeField] protected ItemTransferMenu transferMenu;

    /// <summary>由外部容器（BagUI / EnemyBagUI）在初始化时注入 transferMenu 引用</summary>
    public void SetTransferMenu(ItemTransferMenu _menu)
    {
        transferMenu = _menu;
    }

    [Header("悬浮提示")]
    [Tooltip("场景中的 HoverTooltip 组件（通常挂在 Canvas 下的 TooltipPanel 上，与技能共用）")]
    [SerializeField] private HoverTooltip tooltip;

    private BagUI belongedBag;

    public InventoryItem item;

    /// <summary>当前槽位在 BagUI 中的索引（0-based），由 BagUI 在 Awake 中设置</summary>
    private int slotIndex;

    /// <summary>子类可重写以禁用拖拽（如 EquipmentSlotUI）</summary>
    protected virtual bool CanDrag
    {
        get { return true; }
    }

    /// <summary>子类可重写以使用单击触发（EquipmentSlotUI），默认双击触发</summary>
    protected virtual bool RequireDoubleClick
    {
        get { return true; }
    }

    /// <summary>上一次 PointerDown 的按钮</summary>
    private PointerEventData.InputButton pressedButton;

    /// <summary>长按检测协程引用</summary>
    private Coroutine longPressCoroutine;

    /// <summary>PointerDown 时的鼠标位置（用于检测是否移动取消）</summary>
    private Vector2 pointerDownPos;

    /// <summary>本槽位是否已进入拖拽状态</summary>
    private bool isDragging;

    /// <summary>双击窗口是否激活（等待第二次点击）</summary>
    private bool waitingForDoubleClick;

    /// <summary>双击窗口超时协程</summary>
    private Coroutine doubleClickCoroutine;

    /// <summary>双击窗口时长（秒）</summary>
    private const float DoubleClickWindow = 0.3f;

    private void Awake()
    {
        belongedBag = GetComponentInParent<BagUI>();
    }

    #region 槽位索引

    /// <summary>由 BagUI 调用，设置槽位在背包中的顺序索引</summary>
    public void SetSlotIndex(int _index)
    {
        slotIndex = _index;
    }

    /// <summary>获取槽位索引</summary>
    public int GetSlotIndex()
    {
        return slotIndex;
    }

    #endregion

    #region 槽位数据

    public void UpdateSlot(InventoryItem newItem)
    {

        item = newItem;

        itemImage.color = Color.white;

        if (item != null)
        {
            itemImage.sprite = item.data.icon;

            if (item.stackSize > 1)
            {
                itemText.text = item.stackSize.ToString();
            }
            else
            {
                itemText.text = "";
            }
        }
    }

    public void CleanUpSlot()
    {
        item = null;

        itemImage.sprite = null;
        itemImage.color = Color.clear;
        itemText.text = "";
    }

    #endregion

    #region 输入处理

    /// <summary>
    /// 按下时：右键立即弹菜单；
    /// 左键若在双击窗口内 → 触发双击（装备）；
    /// 左键不在双击窗口内 → 启动长按检测。
    /// </summary>
    public virtual void OnPointerDown(PointerEventData eventData)
    {
        if (item == null || item.data == null)
        {
            return;
        }

        pressedButton = eventData.button;

        // 右键：立即弹出转移菜单（不受长按影响）
        if (eventData.button == PointerEventData.InputButton.Right)
        {
            ShowTransferMenu();
            return;
        }

        // 左键
        if (eventData.button == PointerEventData.InputButton.Left)
        {
            // 双击窗口内再次按下 → 双击
            if (RequireDoubleClick && waitingForDoubleClick)
            {
                waitingForDoubleClick = false;
                StopDoubleClickTimeout();
                HandleLeftClick();
                return;
            }

            // 不在双击窗口内 → 启动长按检测
            if (CanDrag)
            {
                pointerDownPos = eventData.position;
                longPressCoroutine = StartCoroutine(LongPressDetect());
            }
        }
    }

    /// <summary>
    /// 抬起时：若已进入拖拽仅重置本地状态（松手检测由 DragItemController.Update 接管）。
    /// 若非拖拽：需要双击则启动双击窗口；不需要双击则直接触发单击。
    ///
    /// 注意：Unity 事件系统在指针移出元素时可能提前触发 OnPointerUp，
    /// 因此不能在这里调用 EndDrag()——统一由 DragItemController 的 Update
    /// 通过 Input.GetMouseButton(0) 检测真正的鼠标松开。
    /// </summary>
    public void OnPointerUp(PointerEventData eventData)
    {
        StopLongPress();

        if (isDragging)
        {
            isDragging = false;
            return;
        }

        if (pressedButton == PointerEventData.InputButton.Left)
        {
            if (RequireDoubleClick)
            {
                // 第一次松手 → 启动双击等待窗口
                if (!waitingForDoubleClick)
                {
                    waitingForDoubleClick = true;
                    doubleClickCoroutine = StartCoroutine(DoubleClickTimeout());
                }
            }
            else
            {
                // 不需要双击 → 直接触发
                HandleLeftClick();
            }
        }

        pressedButton = PointerEventData.InputButton.Left;
    }

    /// <summary>双击窗口超时：超时后重置，下次点击视为新一次单击</summary>
    private IEnumerator DoubleClickTimeout()
    {
        yield return new WaitForSeconds(DoubleClickWindow);
        waitingForDoubleClick = false;
        doubleClickCoroutine = null;
    }

    /// <summary>停止双击超时协程</summary>
    private void StopDoubleClickTimeout()
    {
        if (doubleClickCoroutine != null)
        {
            StopCoroutine(doubleClickCoroutine);
            doubleClickCoroutine = null;
        }
    }

    /// <summary>
    /// 左键确认行为（RequireDoubleClick=true 时为双击，=false 时为单击）。
    /// 子类可重写（如 EquipmentSlotUI 重写为卸下装备）。
    /// </summary>
    protected virtual void HandleLeftClick()
    {
        if (item == null || item.data == null)
        {
            return;
        }

        // 仅装备类型物品可装备
        if (item.data.itemType == ItemType.Equipment)
        {
            // 装备到左侧面板当前显示的单位（由 UnitToggleItemInInventory 或世界选中决定）
            Unit targetUnit = PartyInventoryUI.Instance != null
                ? PartyInventoryUI.Instance.DisplayedUnit
                : null;

            if (targetUnit == null)
            {
                return;
            }

            if (PartyInventoryManager.Instance == null || PartyInventoryUI.Instance == null)
            {
                return;
            }

            Unit bagUnit = belongedBag.GetBelongedUnit();

            // 从物品所在背包移除
            InventoryData fromInventoryData = PartyInventoryManager.Instance.GetInventory(bagUnit);
            fromInventoryData.RemoveItem(item.data);

            // 装备到目标单位
            InventoryData toInventoryData = PartyInventoryManager.Instance.GetInventory(targetUnit);
            toInventoryData.EquipItem(item.data);

            PartyInventoryUI.Instance.RefreshAllBags();
            PartyInventoryUI.Instance.ShowUnitPanel(targetUnit);
        }
    }

    #endregion

    #region 长按拖拽

    /// <summary>
    /// 长按检测协程：等待 LongPressDuration 秒后，
    /// 若鼠标未明显移动，则进入拖拽状态。
    /// </summary>
    private IEnumerator LongPressDetect()
    {
        float duration = DragItemController.LongPressDuration;
        yield return new WaitForSeconds(duration);

        // 等待期间鼠标移动超过阈值 → 取消拖拽
        if (Vector2.Distance(Input.mousePosition, pointerDownPos) > 5f)
        {
            yield break;
        }

        // 二次确认：协程结束时数据仍然有效
        if (item == null || item.data == null)
        {
            yield break;
        }

        if (DragItemController.Instance == null)
        {
            yield break;
        }

        // 进入拖拽
        isDragging = true;

        BagUI bag = GetComponentInParent<BagUI>();
        Unit unit = bag?.GetBelongedUnit();

        DragItemController.Instance.StartDrag(this, unit, item.data.icon);
    }

    /// <summary>停止长按检测协程（不影响已开始的拖拽）</summary>
    private void StopLongPress()
    {
        if (longPressCoroutine != null)
        {
            StopCoroutine(longPressCoroutine);
            longPressCoroutine = null;
        }
    }

    #endregion

    #region 右键转移菜单

    /// <summary>
    /// 右键弹出物品转移菜单，列出所有可转移到的友方单位。
    /// 菜单出现在该 ItemSlotUI 的右下角。
    /// </summary>
    private void ShowTransferMenu()
    {
        if (transferMenu == null)
        {
            Debug.LogWarning("[ItemSlotUI] transferMenu 未配置，请在 Inspector 中拖入 ItemTransferMenu 组件。", this);
            return;
        }

        Unit fromUnit = belongedBag.GetBelongedUnit();
        if (fromUnit == null)
        {
            return;
        }

        // 计算当前槽位右下角屏幕坐标作为菜单锚点
        RectTransform slotRect = GetComponent<RectTransform>();
        Vector3[] corners = new Vector3[4];
        slotRect.GetWorldCorners(corners);
        Vector2 slotBottomRight = corners[3]; // 右下角（世界空间 = 屏幕空间，Overlay Canvas）

        int stackSize = item.stackSize;
        transferMenu.Show(item.data, fromUnit, slotBottomRight, stackSize);
    }

    #endregion

    #region 悬浮提示

    /// <summary>鼠标进入：显示物品描述悬浮框（面板下边缘对齐槽位上边缘）</summary>
    public void OnPointerEnter(PointerEventData eventData)
    {
        if (item == null || item.data == null || tooltip == null)
        {
            return;
        }

        string desc = item.data.GetItemDescription();
        if (string.IsNullOrEmpty(desc))
        {
            return;
        }

        tooltip.Show(desc, GetComponent<RectTransform>(), HoverTooltip.TooltipType.Item);
    }

    /// <summary>鼠标离开：隐藏悬浮框</summary>
    public void OnPointerExit(PointerEventData eventData)
    {
        if (tooltip != null)
        {
            tooltip.Hide();
        }
    }

    /// <summary>
    /// 强制隐藏悬浮提示（子类在拾取/清理槽位后手动调用，
    /// 因为 CleanUpSlot 不会触发 OnPointerExit，tooltip 会残留）。
    /// </summary>
    protected void HideTooltip()
    {
        if (tooltip != null)
        {
            tooltip.Hide();
        }
    }

    #endregion
}
