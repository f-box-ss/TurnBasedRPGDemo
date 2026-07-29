using UnityEngine;

/// <summary>
/// 跳跃眩晕地刺单体：挂载在地刺预制体上。
/// 生成时检查所在格子是否有敌方单位/可破坏物，有则造成伤害。
/// 由 Skill_JumpStun 逐行实例化时注入施法者和所在格信息。
/// </summary>
public class JumpStunSpike : MonoBehaviour
{
    /// <summary>施法者属性（伤害来源）</summary>
    private UnitStats casterStats;

    /// <summary>施法者阵营</summary>
    private bool casterIsEnemy;

    /// <summary>伤害类别，由技能通过 Initialize 注入</summary>
    private DamageCategory damageCategory = DamageCategory.Physic;

    /// <summary>魔法伤害子类型，由技能通过 Initialize 注入</summary>
    private MagicDamageType magicDamageType = MagicDamageType.Fire;

    /// <summary>所在格子坐标</summary>
    private HexCoordinates cellCoords;

    /// <summary>是否已结算伤害（防止重复触发）</summary>
    private bool damageDealt;

    /// <summary>
    /// 初始化地刺：注入施法者信息和所在格子坐标，立即结算伤害。
    /// 由 Skill_JumpStun 在 Instantiate 后调用。
    /// </summary>
    public void Initialize(UnitStats _casterStats, bool _casterIsEnemy, HexCoordinates _cellCoords,
        DamageCategory _damageCategory = DamageCategory.Physic,
        MagicDamageType _magicType = MagicDamageType.Fire)
    {
        casterStats = _casterStats;
        casterIsEnemy = _casterIsEnemy;
        cellCoords = _cellCoords;
        damageCategory = _damageCategory;
        magicDamageType = _magicType;

        TryDealDamage();
    }

    private void Start()
    {
        // 兜底：Initialize 可能在 Awake 前调用（GameObject 激活时 Start 稍晚），
        // Start 中再做一次无害尝试
        TryDealDamage();
    }

    /// <summary>
    /// 对所在格子上的敌方单位 + 可破坏物造成伤害。
    /// </summary>
    private void TryDealDamage()
    {
        if (damageDealt) return;
        if (casterStats == null) return;

        damageDealt = true;

        // 对所在格子上的敌方单位造成伤害
        if (UnitManager.Instance != null)
        {
            var aliveUnits = UnitManager.Instance.GetAliveUnitList();
            if (aliveUnits != null)
            {
                for (int i = 0; i < aliveUnits.Count; i++)
                {
                    Unit target = aliveUnits[i];
                    if (target == null) continue;
                    if (target.GetIsEnemy() == casterIsEnemy) continue;
                    if (target.currentGridPos != cellCoords) continue;

                    UnitStats targetStats = target.GetComponent<UnitStats>();
                    if (targetStats != null && !targetStats.GetWhetherUnitDead())
                    {
                        casterStats.DoDamage(targetStats, damageCategory, magicDamageType);
                    }
                    break; // 每格至多一个单位
                }
            }
        }

        // 对所在格上的可破坏物造成伤害
        if (HexGridManager.Instance != null)
        {
            HexCell cell = HexGridManager.Instance.GetCell(cellCoords);
            if (cell != null)
            {
                float destructibleRadius = HexGridManager.Instance.hexSize;
                DestructibleDamage.ApplyInRadius(
                    cell.worldCenter, destructibleRadius, casterStats,
                    damageCategory, magicDamageType);
            }
        }
    }
}
