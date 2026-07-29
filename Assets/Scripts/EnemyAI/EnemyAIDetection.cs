using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 敌人探测与战斗触发（静态辅助类）。
/// 从 EnemyAI 中抽取出来，负责即时制下的友方探测和战斗触发逻辑。
/// </summary>
public static class EnemyAIDetection
{
    /// <summary>
    /// 检测探测范围内是否有友方（!isEnemy）存活单位。
    /// </summary>
    /// <param name="_enemy">执行探测的敌方 Unit</param>
    /// <param name="_detectionRange">探测范围（格数）</param>
    /// <returns>true 表示范围内有友方存活单位</returns>
    public static bool DetectFriendlyInRange(Unit _enemy, int _detectionRange)
    {
        if (_enemy == null)
        {
            return false;
        }

        if (UnitManager.Instance == null)
        {
            return false;
        }

        List<Unit> friendlies = UnitManager.Instance.GetFriendlyUnitList();
        if (friendlies == null || friendlies.Count == 0)
        {
            return false;
        }

        HexCoordinates enemyPos = _enemy.currentGridPos;

        for (int i = 0; i < friendlies.Count; i++)
        {
            Unit friendly = friendlies[i];
            if (friendly == null)
            {
                continue;
            }

            // 跳过死亡的
            UnitStats stats = friendly.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead())
            {
                continue;
            }

            int dist = enemyPos.DistanceTo(friendly.currentGridPos);
            if (dist <= _detectionRange)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 触发战斗：将探测范围 2 倍内的所有存活单位标记为战斗状态，
    /// 加入 UnitManager 战斗列表，并强制切换到回合制模式。
    /// </summary>
    /// <param name="_enemy">触发战斗的敌方 Unit</param>
    /// <param name="_detectionRange">探测范围（格数）</param>
    public static void TriggerCombat(Unit _enemy, int _detectionRange)
    {
        MarkCombatUnits(_enemy, _detectionRange);

        // 根据当前模式决定后续处理：
        // - 即时制 → 强制切换到回合制（完整启动流程）
        // - 已在回合制（和平手动 Tab 后走进探测范围）→ 通知 TurnManager 中途加入战斗
        if (GameModeManager.Instance != null)
        {
            if (GameModeManager.Instance.CurrentMode == GameMode.TurnBased)
            {
                if (TurnManager.Instance != null)
                {
                    TurnManager.Instance.HandleCombatTriggeredDuringTurn();
                }
            }
            else
            {
                GameModeManager.Instance.SwitchToTurnBasedMode();
            }
        }
    }

    /// <summary>
    /// 仅标记战斗单位（不切换模式）。
    /// 供 GameModeManager 手动 Tab 进入回合制时预先标记附近的战斗参与单位。
    /// 返回实际标记的单位总数（0 = 范围内无敌方/友方对，不触发战斗）。
    /// </summary>
    /// <param name="_enemy">触发战斗的敌方 Unit</param>
    /// <param name="_detectionRange">探测范围（格数）</param>
    /// <returns>被标记为战斗状态的单位数量</returns>
    public static int MarkCombatUnits(Unit _enemy, int _detectionRange)
    {
        if (_enemy == null || UnitManager.Instance == null)
        {
            return 0;
        }

        int combatRange = _detectionRange * 2;

        // 将范围内的所有存活单位标记为战斗状态
        List<Unit> aliveUnits = UnitManager.Instance.GetAliveUnitList();
        int count = 0;
        if (aliveUnits != null)
        {
            for (int i = 0; i < aliveUnits.Count; i++)
            {
                Unit u = aliveUnits[i];
                if (u == null)
                {
                    continue;
                }

                int dist = _enemy.currentGridPos.DistanceTo(u.currentGridPos);
                if (dist <= combatRange)
                {
                    u.isInCombat = true;
                    UnitManager.Instance.AddToCombatList(u);
                    count++;
                }
            }
        }

        return count;
    }

    /// <summary>
    /// 扫描所有敌方单位，若其探测范围内存在友方单位，则将其周围
    /// detectionRange*2 范围内的单位标记为战斗状态。
    /// 供 GameModeManager 在手动 Tab 进入回合制前调用。
    /// </summary>
    /// <returns>是否触发了战斗（至少有一个敌人探测到友方）</returns>
    public static bool TryTriggerCombatFromProximity()
    {
        if (UnitManager.Instance == null)
        {
            return false;
        }

        List<Unit> enemies = UnitManager.Instance.GetEnemyUnitList();
        if (enemies == null || enemies.Count == 0)
        {
            return false;
        }

        bool anyTriggered = false;

        for (int i = 0; i < enemies.Count; i++)
        {
            Unit enemy = enemies[i];
            if (enemy == null) continue;

            // 已处于战斗状态 → 跳过
            if (enemy.isInCombat) continue;

            // 跳过死亡的
            UnitStats stats = enemy.GetComponent<UnitStats>();
            if (stats != null && stats.GetWhetherUnitDead()) continue;

            // 获取该敌人的探测范围
            EnemyAI ai = enemy.GetComponent<EnemyAI>();
            int detectionRange = (ai != null) ? ai.DetectionRange : 5;

            if (DetectFriendlyInRange(enemy, detectionRange))
            {
                MarkCombatUnits(enemy, detectionRange);
                anyTriggered = true;
            }
        }

        return anyTriggered;
    }
}
