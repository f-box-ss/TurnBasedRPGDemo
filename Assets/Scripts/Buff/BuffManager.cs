using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Buff/Debuff 管理器（挂载在 Unit 上，与 UnitStats 同级）。
///
/// 职责：维护 activeBuffs 列表，处理 Apply / Remove / Settle / Tick 生命周期。
/// 效果逻辑委托给 BuffEffects 静态注册表，自身不关心具体 Buff 做什么。
///
/// 双模式支持：
/// - 回合制：TurnManager 调用 SettleTurnEffects()，每次减 6s + 执行 Tick 效果
/// - 即时制：GameModeManager 调用 UpdateRealTime(deltaTime)，每满 6s 减一回合时长 + 执行 Tick 效果
/// </summary>
public class BuffManager : MonoBehaviour
{
    /// <summary>当前活跃的 Buff 列表（公开只读，供 BuffEffects / UI 查询）</summary>
    public IReadOnlyList<BuffInstance> ActiveBuffs => activeBuffs;

    private List<BuffInstance> activeBuffs = new List<BuffInstance>();

    /// <summary>Buff 施加事件（BuffType → UI 刷新）</summary>
    public event Action<BuffType> OnBuffApplied;

    /// <summary>Buff 移除事件（BuffType → UI 刷新）</summary>
    public event Action<BuffType> OnBuffRemoved;

    #region 公共 API

    /// <summary>
    /// 对单位施加一个 Buff/Debuff。
    /// </summary>
    /// <param name="_type">Buff 类型</param>
    /// <param name="_duration">持续时间（秒），-1 = 使用 BuffEffects 默认值</param>
    /// <param name="_sourceUnit">施加者（可为 null）</param>
    /// <param name="_initialCustomData">初始 customData，在 ExecuteApply 之前写入 BuffInstance（可为 null）</param>
    public void ApplyBuff(BuffType _type, float _duration = -1f, Unit _sourceUnit = null,
        Dictionary<string, object> _initialCustomData = null)
    {
        if (_duration < 0f)
        {
            _duration = BuffEffects.GetDefaultDuration(_type);
        }

        float maxDuration = BuffEffects.GetMaxDuration(_type);

        // 处理互斥冲突：先移除冲突的 Buff
        BuffType[] conflicts = BuffEffects.GetConflicts(_type);
        if (conflicts != null)
        {
            for (int i = 0; i < conflicts.Length; i++)
            {
                RemoveBuffSilent(conflicts[i]);
            }
        }

        // 查找是否已存在同类型 Buff
        BuffInstance existing = FindBuff(_type);
        if (existing != null)
        {
            // 叠加时长并 clamp（maxDuration <= 0 视为无上限）
            existing.remainingDuration += _duration;
            if (maxDuration > 0f)
            {
                existing.remainingDuration = Mathf.Clamp(existing.remainingDuration, 0f, maxDuration);
            }

            // 同步更新初始时长（倒计时圆环分母），等比例缩放
            existing.initialDuration += _duration;
            if (maxDuration > 0f)
            {
                existing.initialDuration = Mathf.Clamp(existing.initialDuration, 0f, maxDuration);
            }

            existing.sourceUnit = _sourceUnit ?? existing.sourceUnit;
        }
        else
        {
            BuffInstance newBuff = new BuffInstance(_type, _duration, _sourceUnit);
            // maxDuration <= 0 视为无上限，不钳制
            if (maxDuration > 0f)
            {
                newBuff.remainingDuration = Mathf.Clamp(newBuff.remainingDuration, 0f, maxDuration);
            }

            newBuff.initialDuration = newBuff.remainingDuration;

            // 在 ExecuteApply 之前写入初始 customData（供技能传入动态参数）
            if (_initialCustomData != null)
            {
                foreach (var kv in _initialCustomData)
                {
                    newBuff.customData[kv.Key] = kv.Value;
                }
            }

            activeBuffs.Add(newBuff);

            // 首次施加时触发 Apply 效果（属性修正等）
            UnitStats stats = GetComponent<UnitStats>();
            BuffEffects.ExecuteApply(_type, stats, newBuff);
        }

        OnBuffApplied?.Invoke(_type);
    }

    /// <summary>
    /// 移除指定类型的 Buff（会触发 OnBuffRemoved 事件）。
    /// </summary>
    /// <param name="_type">要移除的 Buff 类型</param>
    public void RemoveBuff(BuffType _type)
    {
        if (RemoveBuffSilent(_type))
        {
            OnBuffRemoved?.Invoke(_type);
        }
    }

    /// <summary>
    /// 移除所有负面效果（Debuff），保留增益 Buff。
    /// 由群体治疗等技能调用。
    /// </summary>
    public void RemoveAllDebuffs()
    {
        UnitStats stats = GetComponent<UnitStats>();

        for (int i = activeBuffs.Count - 1; i >= 0; i--)
        {
            BuffInstance buff = activeBuffs[i];
            if (BuffEffects.IsDebuff(buff.type))
            {
                BuffEffects.ExecuteRemove(buff.type, stats, buff);
                activeBuffs.RemoveAt(i);
                OnBuffRemoved?.Invoke(buff.type);
            }
        }
    }

    /// <summary>
    /// 清除所有 Buff。
    /// </summary>
    public void ClearAllBuffs()
    {
        UnitStats stats = GetComponent<UnitStats>();

        // 收集列表（遍历中不能直接修改 activeBuffs）
        BuffInstance[] snapshot = new BuffInstance[activeBuffs.Count];
        for (int i = 0; i < activeBuffs.Count; i++)
        {
            snapshot[i] = activeBuffs[i];
        }

        activeBuffs.Clear();

        for (int i = 0; i < snapshot.Length; i++)
        {
            BuffEffects.ExecuteRemove(snapshot[i].type, stats, snapshot[i]);
            OnBuffRemoved?.Invoke(snapshot[i].type);
        }
    }

    /// <summary>检查单位身上是否有指定类型的 Buff</summary>
    public bool HasBuff(BuffType _type)
    {
        return FindBuff(_type) != null;
    }

    /// <summary>获取指定类型的 Buff 实例（不存在时返回 null）</summary>
    public BuffInstance GetBuff(BuffType _type)
    {
        return FindBuff(_type);
    }

    #endregion

    #region 生命周期（由 TurnManager / GameModeManager 驱动）

    /// <summary>
    /// 回合制：回合开始时结算 Buff。
    /// 每回合减 6s 时长 → 执行 Tick 效果（如燃烧 DOT）→ 移除过期 Buff。
    /// </summary>
    public void SettleTurnEffects()
    {
        const float turnDuration = 6f;

        UnitStats stats = GetComponent<UnitStats>();

        // 先执行 Tick 效果，再减时长（确保第一个回合就触发 DOT）
        for (int i = activeBuffs.Count - 1; i >= 0; i--)
        {
            BuffInstance buff = activeBuffs[i];
            BuffEffects.ExecuteTick(buff.type, stats, buff);
        }

        // 减时长并移除过期的（永久 Buff 跳过）
        for (int i = activeBuffs.Count - 1; i >= 0; i--)
        {
            BuffInstance buff = activeBuffs[i];
            if (BuffEffects.IsPermanent(buff.type))
            {
                continue;
            }

            buff.remainingDuration -= turnDuration;

            if (buff.remainingDuration <= 0f)
            {
                BuffType removedType = buff.type;
                BuffEffects.ExecuteRemove(removedType, stats, buff);
                activeBuffs.RemoveAt(i);
                OnBuffRemoved?.Invoke(removedType);
            }
        }
    }

    /// <summary>
    /// 即时制：每满 6 秒计一回合，触发 Tick 效果并减一回合时长。
    /// 与技能冷却（Skill.UpdateCooldownRealTime）逻辑相同：6 秒 = 1 回合。
    /// </summary>
    /// <param name="_deltaTime">本帧时间增量</param>
    public void UpdateRealTime(float _deltaTime)
    {
        UnitStats stats = GetComponent<UnitStats>();
        const float turnDuration = 6f;

        for (int i = activeBuffs.Count - 1; i >= 0; i--)
        {
            BuffInstance buff = activeBuffs[i];
            if (BuffEffects.IsPermanent(buff.type))
            {
                continue;
            }

            buff.turnTimer += _deltaTime;
            while (buff.turnTimer >= turnDuration)
            {
                buff.turnTimer -= turnDuration;

                // 每个 6s 边界触发 Tick 效果（燃烧 DOT 等），然后减一回合时长。
                // 顺序与回合制 SettleTurnEffects() 一致：先 Tick → 再减时长 → 检查过期。
                BuffEffects.ExecuteTick(buff.type, stats, buff);

                buff.remainingDuration -= turnDuration;

                if (buff.remainingDuration <= 0f)
                {
                    BuffType removedType = buff.type;
                    BuffEffects.ExecuteRemove(removedType, stats, buff);
                    activeBuffs.RemoveAt(i);
                    OnBuffRemoved?.Invoke(removedType);
                    break;
                }
            }
        }
    }

    #endregion

    #region 内部辅助

    /// <summary>查找指定类型的 Buff（不触发事件）</summary>
    private BuffInstance FindBuff(BuffType _type)
    {
        for (int i = 0; i < activeBuffs.Count; i++)
        {
            if (activeBuffs[i].type == _type)
            {
                return activeBuffs[i];
            }
        }
        return null;
    }

    /// <summary>静默移除 Buff（不触发事件），返回是否实际移除了</summary>
    private bool RemoveBuffSilent(BuffType _type)
    {
        for (int i = activeBuffs.Count - 1; i >= 0; i--)
        {
            if (activeBuffs[i].type == _type)
            {
                BuffInstance removed = activeBuffs[i];
                UnitStats stats = GetComponent<UnitStats>();
                BuffEffects.ExecuteRemove(removed.type, stats, removed);
                activeBuffs.RemoveAt(i);
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 检查 StoneShield Buff 的额外护甲与魔抗是否已全部被击穿。
    /// 由 UnitStats.AbsorbPhysicalDamage / AbsorbMagicDamage 在承受伤害后主动调用，
    /// 仅当护甲/魔抗因受伤而减少时才触发检测，避免 Buff 施加时误判耗尽。
    /// 若两者均耗尽，移除 Buff（VFX 随之销毁）。
    /// </summary>
    public void CheckStoneShieldDepletion()
    {
        BuffInstance stoneShield = FindBuff(BuffType.StoneShield);
        if (stoneShield == null)
        {
            return;
        }

        UnitStats stats = GetComponent<UnitStats>();
        if (stats == null)
        {
            return;
        }

        // 从 BuffInstance.customData 读取实际加成值（由 onApply 存入），
        // 兼容百分比和固定值两种模式
        int stoneArmorBonus = stoneShield.customData.TryGetValue("armorAdded", out object a)
            ? (int)a : 0;
        int stoneMRBonus = stoneShield.customData.TryGetValue("mrAdded", out object m)
            ? (int)m : 0;

        int baseArmor = stats.armor.GetValue() - stoneArmorBonus;
        int baseMR = stats.magicResistance.GetValue() - stoneMRBonus;

        bool armorDepleted = stats.GetCurrentArmor() <= baseArmor;
        bool mrDepleted = stats.GetCurrentMagicResistance() <= baseMR;

        if (armorDepleted && mrDepleted)
        {
            RemoveBuff(BuffType.StoneShield);
        }
    }

    #endregion
}
