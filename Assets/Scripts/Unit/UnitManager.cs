using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 单位管理器（单例）。
/// 维护场景中所有 Unit 的列表，提供注册、注销和遍历功能。
/// </summary>
public class UnitManager : MonoBehaviour
{
    public static UnitManager Instance { get; private set; }

    /// <summary>场景中所有活着的单位（保留向后兼容）</summary>
    public List<Unit> units { get; private set; }

    #region 分类列表

    /// <summary>所有曾出现的单位（通过 OnUnitSpawn 事件添加）</summary>
    private List<Unit> allUnitsList = new List<Unit>();

    /// <summary>当前存活的单位（通过 OnDead 事件移除）</summary>
    private List<Unit> aliveUnitsList = new List<Unit>();

    /// <summary>友方单位（isEnemy == false）</summary>
    private List<Unit> friendlyUnitsList = new List<Unit>();

    /// <summary>敌方单位（isEnemy == true）</summary>
    private List<Unit> enemyUnitsList = new List<Unit>();

    /// <summary>处于战斗状态的单位列表</summary>
    private List<Unit> combatUnitsList = new List<Unit>();

    #endregion

    #region Unity 生命周期

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Debug.LogWarning("UnitManager: 检测到多个实例，已销毁重复项。");
            DestroyImmediate(gameObject);
            return;
        }

        units = new List<Unit>();

        // 订阅单位生成事件（Awake 先于所有 Unit.Start 执行，确保不会漏收）
        Unit.OnUnitSpawn += OnUnitSpawned;
    }

    private void OnDestroy()
    {
        Unit.OnUnitSpawn -= OnUnitSpawned;
    }

    #endregion

    #region 注册 / 注销

    /// <summary>
    /// 注册一个单位到管理列表中。
    /// 由 Unit.Start 调用。
    /// </summary>
    public void Register(Unit _unit)
    {
        if (_unit == null)
        {
            return;
        }

        if (!units.Contains(_unit))
        {
            units.Add(_unit);
        }
    }

    /// <summary>
    /// 从管理列表中注销一个单位。
    /// 由 Unit.OnDestroy 调用。
    /// </summary>
    public void Unregister(Unit _unit)
    {
        if (_unit == null)
        {
            return;
        }

        units.Remove(_unit);

        // 清理所有分类列表
        allUnitsList.Remove(_unit);
        aliveUnitsList.Remove(_unit);
        friendlyUnitsList.Remove(_unit);
        enemyUnitsList.Remove(_unit);
        combatUnitsList.Remove(_unit);
    }

    /// <summary>
    /// 获取当前选中的单位。
    /// 遍历所有单位，返回 isSelected 为 true 的第一个单位；没有则返回 null。
    /// </summary>
    public Unit GetSelectedUnit()
    {
        for (int i = 0; i < units.Count; i++)
        {
            Unit u = units[i];
            if (u != null && u.isSelected)
            {
                return u;
            }
        }

        return null;
    }

    #endregion

    #region 事件处理

    /// <summary>
    /// OnUnitSpawn 回调：将新单位加入各分类列表，并为存活列表绑定死亡监听。
    /// </summary>
    private void OnUnitSpawned(Unit _unit)
    {
        if (_unit == null)
        {
            return;
        }

        // 全部单位列表
        if (!allUnitsList.Contains(_unit))
        {
            allUnitsList.Add(_unit);
        }

        // 存活单位列表 + 订阅死亡事件
        if (!aliveUnitsList.Contains(_unit))
        {
            aliveUnitsList.Add(_unit);

            UnitStats stats = _unit.GetComponent<UnitStats>();
            if (stats != null)
            {
                stats.OnDead += OnUnitDied;
            }
        }

        // 友好 / 敌方分类
        if (_unit.GetIsEnemy())
        {
            if (!enemyUnitsList.Contains(_unit))
            {
                enemyUnitsList.Add(_unit);
            }
        }
        else
        {
            if (!friendlyUnitsList.Contains(_unit))
            {
                friendlyUnitsList.Add(_unit);
            }
        }
    }

    /// <summary>
    /// UnitStats.OnDead 回调：从存活列表中移除死亡单位，并取消订阅防止内存泄漏。
    /// </summary>
    private void OnUnitDied(object _sender, EventArgs _e)
    {
        UnitStats stats = _sender as UnitStats;
        if (stats != null)
        {
            stats.OnDead -= OnUnitDied;

            Unit unit = stats.GetUnit();
            if (unit != null)
            {
                aliveUnitsList.Remove(unit);
                combatUnitsList.Remove(unit);
                unit.isInCombat = false;
            }

            // 单位死亡后立即检查战斗是否结束（不等待回合推进）
            if (TurnManager.Instance != null)
            {
                TurnManager.Instance.CheckAndHandleCombatEnd();
            }
        }
    }

    #endregion

    #region 公开访问器

    /// <summary>获取所有曾出现的单位列表</summary>
    public List<Unit> GetAllUnitList()
    {
        return allUnitsList;
    }

    /// <summary>获取当前存活的单位列表</summary>
    public List<Unit> GetAliveUnitList()
    {
        return aliveUnitsList;
    }

    /// <summary>获取友方单位列表（isEnemy == false）</summary>
    public List<Unit> GetFriendlyUnitList()
    {
        return friendlyUnitsList;
    }

    /// <summary>获取敌方单位列表（isEnemy == true）</summary>
    public List<Unit> GetEnemyUnitList()
    {
        return enemyUnitsList;
    }

    /// <summary>获取处于战斗状态的单位列表</summary>
    public List<Unit> GetCombatUnitList()
    {
        return combatUnitsList;
    }

    /// <summary>将单位添加到战斗列表（去重）</summary>
    public void AddToCombatList(Unit _unit)
    {
        if (_unit == null)
        {
            return;
        }

        if (!combatUnitsList.Contains(_unit))
        {
            combatUnitsList.Add(_unit);
        }
    }

    /// <summary>将单位从战斗列表移除</summary>
    public void RemoveFromCombatList(Unit _unit)
    {
        if (_unit == null)
        {
            return;
        }

        combatUnitsList.Remove(_unit);
    }

    /// <summary>
    /// 检查指定六边形网格坐标上是否有存活的单位占据。
    /// 用于寻路时过滤被单位阻挡的格子。
    /// </summary>
    /// <param name="_coords">六边形网格坐标</param>
    /// <returns>true 表示该格子被存活单位占据</returns>
    public bool IsCellOccupied(HexCoordinates _coords)
    {
        for (int i = 0; i < aliveUnitsList.Count; i++)
        {
            Unit u = aliveUnitsList[i];
            if (u != null && u.currentGridPos == _coords)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 清除所有单位的战斗状态并清空战斗列表。
    /// 战斗结束时调用。
    /// </summary>
    public void ClearAllCombatState()
    {
        for (int i = 0; i < combatUnitsList.Count; i++)
        {
            Unit u = combatUnitsList[i];
            if (u != null)
            {
                u.isInCombat = false;
            }
        }

        combatUnitsList.Clear();
    }

    #endregion
}
