using UnityEngine;

/// <summary>
/// 敌人战利品数据组件。挂载到敌方 Unit 上，在 Inspector 中设置战利品物品。
/// 敌人死亡后，由 DeadEnemyLootInteraction 读取此数据并在 EnemyBagUI 中展示。
/// </summary>
public class EnemyLoot : MonoBehaviour
{
    [Header("战利品")]
    [Tooltip("敌人携带的战利品列表。在 Inspector 中拖入 ItemData（ScriptableObject），\n每个非 null 条目对应 EnemyBagUI 中的一个 ItemSlotUI。")]
    [SerializeField] private ItemData[] lootItems;

    /// <summary>战利品物品数据数组（只读）</summary>
    public ItemData[] LootItems
    {
        get { return lootItems; }
    }

    /// <summary>
    /// 将指定索引的战利品标记为已拾取（设为 null）。
    /// 关闭面板后重新打开时，已拾取的物品不再显示。
    /// </summary>
    /// <param name="_index">战利品在数组中的索引</param>
    public void MarkItemAsLooted(int _index)
    {
        if (lootItems != null && _index >= 0 && _index < lootItems.Length)
        {
            lootItems[_index] = null;
        }
    }

    /// <summary>是否有任何有效战利品</summary>
    public bool HasAnyLoot
    {
        get
        {
            if (lootItems == null || lootItems.Length == 0)
            {
                return false;
            }

            for (int i = 0; i < lootItems.Length; i++)
            {
                if (lootItems[i] != null)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
