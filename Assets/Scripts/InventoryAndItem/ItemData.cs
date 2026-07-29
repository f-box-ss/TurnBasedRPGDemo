using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

public enum ItemType
{
    Material,
    Equipment,
    Consumable,
    SkillBook
}


[CreateAssetMenu(fileName = "New Item Data", menuName = "Data/Item")]
public class ItemData : ScriptableObject
{
    public ItemType itemType;
    public string itemName;
    public Sprite icon;
    public GameObject itemModel;
    public string itemId;

    [Header("描述")]
    [TextArea(3, 6)]
    [Tooltip("物品描述文本（支持 TMP 富文本标签如 <b>、<color>）。鼠标悬浮 ItemSlotUI 时显示。\n子类可重写 GetItemDescription() 追加自动生成的属性信息。")]
    [SerializeField] protected string itemDescription;

    /// <summary>
    /// 获取物品描述文本。鼠标悬浮 ItemSlotUI 时由 Tooltip 显示。
    /// 子类可重写以在自定义描述后追加属性信息（如装备数值、消耗品效果）。
    /// </summary>
    public virtual string GetItemDescription()
    {
        return string.IsNullOrEmpty(itemDescription) ? "" : itemDescription;
    }

    private void OnValidate()
    {
        #if UNITY_EDITOR
        string path = AssetDatabase.GetAssetPath(this);
        itemId = AssetDatabase.AssetPathToGUID(path);
        #endif
    }
}
