using System;
using System.Collections.Generic;
using UnityEngine;

public class UnitStats : MonoBehaviour
{
    private Unit unit;

    [Header("Major Stats")]
    public Stat strength;
    public Stat agility;
    public Stat intelligence;
    public Stat vitality;

    [Header("Offensive Stats")]
    [UnityEngine.Serialization.FormerlySerializedAs("damage")]
    public Stat physicalDamage;
    public Stat critPower;
    public Stat critChance;

    [Header("Defensive Stats")]
    public Stat maxHealth;
    public Stat armor;
    public Stat evasion;
    public Stat magicResistance;

    [Header("Magic Stats")]
    public Stat fireDamage;
    public Stat iceDamage;
    [UnityEngine.Serialization.FormerlySerializedAs("lightingDamage")]
    public Stat poisonDamage;
    public Stat arcaneDamage;

    [Header("Level")]
    [SerializeField] private int level = 1;
    public int Level
    {
        get => level;
        private set
        {
            if (level != value)
            {
                level = value;
            }
        }
    }

    [Header("Experience")]
    [Tooltip("当前已累积经验值（朝向下一级）")]
    [SerializeField] private int currentExp;

    [Tooltip("可用属性点（升级获得，分配后消耗）")]
    [SerializeField] private int availableAttributePoints;

    [Tooltip("敌人被击败时奖励的经验值（仅敌方单位有效）")]
    [SerializeField] private int experienceReward = 50;

    [Tooltip("XP 公式基数：RequiredXP = baseXPRequirement × Level ^ xpExponent")]
    [SerializeField] private int baseXPRequirement = 100;

    [Tooltip("XP 公式幂次（1.4 = 多项式增长，不指数爆炸）")]
    [SerializeField] private float xpExponent = 1.4f;

    /// <summary>可用属性点数（公开只读，供 UI 查询）</summary>
    public int AvailableAttributePoints => availableAttributePoints;

    /// <summary>属性点变化事件（升级获得或分配消耗时触发，供 UI 刷新按钮显隐）</summary>
    public event Action OnAttributePointsChanged;

    /// <summary>Buff/Debuff 管理器（同 GameObject 上的 BuffManager 组件引用）</summary>
    private BuffManager buffManager;

    /// <summary>Level 显示的 Stat 对象（allStats 中动态创建，升级时同步更新）</summary>
    private Stat levelStat;

    public event EventHandler OnDead;
    public event EventHandler OnDamaged;
    public event EventHandler OnArmorChanged;
    public event EventHandler OnMagicResistanceChanged;

    /// <summary>全局伤害飘字事件（伤害值, 类别, 魔法子类型, 目标世界坐标）</summary>
    public static event Action<int, DamageCategory, MagicDamageType, Vector3> OnAnyDamagePopup;

    /// <summary>全局升级飘字事件（单位世界坐标）</summary>
    public static event Action<Vector3> OnLevelUp;

    /// <summary>触发全局伤害飘字事件（供类外调用，如 FrostRainArea）</summary>
    public static void InvokeDamagePopup(int _damage, DamageCategory _category, MagicDamageType _magicType, Vector3 _worldPos)
    {
        OnAnyDamagePopup?.Invoke(_damage, _category, _magicType, _worldPos);
    }

    [SerializeField] private int currentHealth;
    [SerializeField] private int currentArmorValue;
    [SerializeField] private int currentMagicResistanceValue;

    public List<Stat> allStats;

    private bool isDead;

    private void Awake()
    {
        // Level 独立 Stat 对象（Inspector 中无对应字段，代码内创建供 UI 显示用）
        levelStat = new Stat();
        levelStat.type = Stat.StatType.Level;
        levelStat.SetDefaultValue(level);

        allStats = new List<Stat>
        {
            strength, agility, intelligence, vitality,
            physicalDamage, critPower, critChance,
            maxHealth, armor, evasion, magicResistance,
            fireDamage, iceDamage, poisonDamage, arcaneDamage,
            levelStat,
        };

        unit = GetComponent<Unit>();

        // 确保 BuffManager 存在（若无则自动添加）
        buffManager = GetComponent<BuffManager>();
        if (buffManager == null)
        {
            buffManager = gameObject.AddComponent<BuffManager>();
        }

        // 防御性检查：核心 Stat 字段未在 Inspector 中赋值时跳过事件订阅，避免 NPE
        if (maxHealth == null || armor == null || magicResistance == null || critPower == null)
        {
            Debug.LogError($"UnitStats ({name}): 核心 Stat 字段（maxHealth/armor/magicResistance/critPower）未在 Inspector 中赋值，属性系统将无法正常工作。");
            return;
        }

        // 订阅 maxHealth 修正值变化：同步调整当前生命值 + 通知 UI 刷新
        // （Buff/装备/升级等所有来源的修改均通过此回调自动同步，无需各处手动调整）
        // vitality: 每点增加10%最大生命值（通过 GetMaxHealth() 计算）
        maxHealth.onModifierChanged += (delta) =>
        {
            int effectiveDelta = Mathf.RoundToInt(delta * (1f + vitality.GetValue() * 0.10f));
            currentHealth += effectiveDelta;
            if (currentHealth < 1)
            {
                currentHealth = 1;
            }

            OnDamaged?.Invoke(this, EventArgs.Empty);
        };

        // 护甲修正值变化：同步调整当前护甲值 + 通知 UI 刷新
        // （StoneShield 等 Buff 通过 AddModifier/RemoveModifier 自动触发）
        armor.onModifierChanged += (delta) =>
        {
            currentArmorValue += delta;
            if (currentArmorValue < 0)
            {
                currentArmorValue = 0;
            }

            OnArmorChanged?.Invoke(this, EventArgs.Empty);
        };

        // 魔抗修正值变化：同步调整当前魔抗值 + 通知 UI 刷新
        magicResistance.onModifierChanged += (delta) =>
        {
            currentMagicResistanceValue += delta;
            if (currentMagicResistanceValue < 0)
            {
                currentMagicResistanceValue = 0;
            }

            OnMagicResistanceChanged?.Invoke(this, EventArgs.Empty);
        };

        critPower.SetDefaultValue(150);
        currentHealth = GetMaxHealth();
        currentArmorValue = armor.GetValue();
        currentMagicResistanceValue = magicResistance.GetValue();
    }

    private void Start()
    {
        
    }


    /// <summary>
    /// [已废弃] 旧版自动属性加成。由新的属性点手动分配系统取代。
    /// 保留空实现以兼容可能的外部调用。
    /// </summary>
    [System.Obsolete]
    private void UpdateLevelStats()
    {
    }

    // ══════════════════════════════════════════════
    //  经验值与升级
    // ══════════════════════════════════════════════

    /// <summary>
    /// 计算从当前等级升到下一级所需的经验值。
    /// 公式：baseXPRequirement × Level ^ xpExponent（多项式增长，不会指数爆炸）。
    /// </summary>
    public int GetXPForNextLevel()
    {
        int effectiveLevel = Mathf.Max(1, level);
        return Mathf.RoundToInt(baseXPRequirement * Mathf.Pow(effectiveLevel, xpExponent));
    }

    /// <summary>
    /// 获取当前累积经验值（公开只读，供 UI 显示用）。
    /// </summary>
    public int GetCurrentExp() => currentExp;

    /// <summary>
    /// 获得经验值。自动处理升级（包括连续多级）。
    /// 每升一级获得 1 个可用属性点。
    /// </summary>
    public void GainExp(int amount)
    {
        if (isDead) return;
        if (amount <= 0) return;

        currentExp += amount;

        int levelsGained = 0;
        while (currentExp >= GetXPForNextLevel())
        {
            currentExp -= GetXPForNextLevel();
            LevelUp();
            levelsGained++;
        }

    }

    /// <summary>
    /// 升级：等级 +1，获得 1 属性点，同步 Level 显示 Stat。
    /// </summary>
    /// <summary>
    /// 升级：等级 +1，获得 1 属性点，自动加成固定属性。
    /// 每级固定提升：+20 最大生命值、+5 物理伤害、+5 全系魔法伤害。
    /// </summary>
    private void LevelUp()
    {
        level++;
        availableAttributePoints++;

        // 固定属性加成（每级）
        maxHealth.AddModifier(20);       // +20 最大生命值，onModifierChanged 自动同步 currentHealth
        physicalDamage.AddModifier(5);   // +5 物理伤害
        fireDamage.AddModifier(5);       // +5 火伤
        iceDamage.AddModifier(5);        // +5 冰伤
        poisonDamage.AddModifier(5);     // +5 毒伤
        arcaneDamage.AddModifier(5);     // +5 奥伤

        // 同步 allStats 中的 Level 值（供 UI 显示）
        if (levelStat != null)
        {
            levelStat.SetDefaultValue(level);
        }

        // 升级时恢复满生命值
        currentHealth = GetMaxHealth();

        OnAttributePointsChanged?.Invoke();
        OnLevelUp?.Invoke(transform.position);
    }

    /// <summary>
    /// 消耗 1 属性点，为目标属性永久 +1（修改 baseValue）。
    /// 仅对四大主属性（Strength/Agility/Intelligence/Vitality）有效。
    /// </summary>
    public void UseAttributePoint(Stat.StatType statType)
    {
        if (availableAttributePoints <= 0) return;

        switch (statType)
        {
            case Stat.StatType.Strength:
                strength.IncreaseBaseValue(1);
                break;
            case Stat.StatType.Agility:
                agility.IncreaseBaseValue(1);
                break;
            case Stat.StatType.Intelligence:
                intelligence.IncreaseBaseValue(1);
                break;
            case Stat.StatType.Vitality:
                vitality.IncreaseBaseValue(1);
                break;
            default:
                return;
        }

        availableAttributePoints--;
        OnAttributePointsChanged?.Invoke();
    }

    // ══════════════════════════════════════════════
    //  Combat
    // ══════════════════════════════════════════════

    public void DoDamage(UnitStats targetUnitStats,
        DamageCategory category = DamageCategory.Physic,
        MagicDamageType magicType = MagicDamageType.Fire,
        bool applyElementalAilment = true)
    {
        if (TargetCanAvoidAttack(targetUnitStats))
        {
            // 闪避飘字提示
            if (FloatingTextManager.Instance != null)
            {
                FloatingTextManager.Instance.ShowFloatingText("未命中", Color.gray,
                    targetUnitStats.transform.position);
            }
            return;
        }

        if (category == DamageCategory.Physic)
        {
            ApplyPhysicalDamage(targetUnitStats);
        }
        else
        {
            ApplyMagicalDamage(targetUnitStats, magicType, applyElementalAilment);
        }
    }

    /// <summary>物理伤害：physicalDamage × (1 + strength × 5%) → 暴击判定 → 护甲吸收</summary>
    private void ApplyPhysicalDamage(UnitStats targetUnitStats)
    {
        // strength: 每点增加5%物理伤害
        int totalDamage = Mathf.RoundToInt(physicalDamage.GetValue() * (1f + strength.GetValue() * 0.05f));

        bool isCrit = CanCrit();
        if (isCrit)
            totalDamage = CalculateCriticalDamage(totalDamage);

        if (isCrit && FloatingTextManager.Instance != null)
        {
            FloatingTextManager.Instance.ShowDamageFloatingText(
                $"暴击 {totalDamage}", DamageCategory.Physic, MagicDamageType.Fire,
                targetUnitStats.transform.position);
        }
        else
        {
            OnAnyDamagePopup?.Invoke(totalDamage, DamageCategory.Physic, MagicDamageType.Fire,
                targetUnitStats.transform.position);
        }

        targetUnitStats.AbsorbPhysicalDamage(totalDamage);
    }

    /// <summary>魔法伤害：对应元素 × (1 + intelligence × 5%) → 暴击判定 → 魔抗吸收 → 元素异常判定</summary>
    private void ApplyMagicalDamage(UnitStats targetUnitStats,
        MagicDamageType magicType, bool applyElementalAilment)
    {
        int elementalDamage = GetElementalDamageValue(magicType);
        // intelligence: 每点增加5%魔法伤害（所有类型）
        int totalMagicalDamage = Mathf.RoundToInt(elementalDamage * (1f + intelligence.GetValue() * 0.05f));

        bool isCrit = CanCrit();
        if (isCrit)
            totalMagicalDamage = CalculateCriticalDamage(totalMagicalDamage);

        if (isCrit && FloatingTextManager.Instance != null)
        {
            FloatingTextManager.Instance.ShowDamageFloatingText(
                $"暴击 {totalMagicalDamage}", DamageCategory.Magic, magicType,
                targetUnitStats.transform.position);
        }
        else
        {
            OnAnyDamagePopup?.Invoke(totalMagicalDamage, DamageCategory.Magic, magicType,
                targetUnitStats.transform.position);
        }

        targetUnitStats.AbsorbMagicDamage(totalMagicalDamage);

        if (!applyElementalAilment || elementalDamage <= 0)
            return;

        // 奥术伤害无异常类型
        if (magicType == MagicDamageType.Arcane)
            return;

        // 元素异常施加条件：元素伤害 > 目标当前魔抗，或目标魔抗已被击穿（≤ 0）
        int targetCurrentMR = targetUnitStats.GetCurrentMagicResistance();
        if (targetCurrentMR > 0 && elementalDamage <= targetCurrentMR)
            return;

        BuffType ailmentType = MagicTypeToAilment(magicType);
        BuffManager targetBuffManager = targetUnitStats.GetComponent<BuffManager>();
        if (targetBuffManager != null)
        {
            targetBuffManager.ApplyBuff(ailmentType, -1f, unit);
        }
    }

    /// <summary>根据魔法子类型获取对应的元素伤害属性值</summary>
    private int GetElementalDamageValue(MagicDamageType magicType)
    {
        switch (magicType)
        {
            case MagicDamageType.Fire:   return fireDamage.GetValue();
            case MagicDamageType.Ice:    return iceDamage.GetValue();
            case MagicDamageType.Poison: return poisonDamage.GetValue();
            case MagicDamageType.Arcane: return arcaneDamage.GetValue();
            default: return 0;
        }
    }

    /// <summary>魔法子类型 → 对应元素异常 BuffType</summary>
    private static BuffType MagicTypeToAilment(MagicDamageType magicType)
    {
        switch (magicType)
        {
            case MagicDamageType.Fire:   return BuffType.Burning;
            case MagicDamageType.Ice:    return BuffType.Chilled;
            case MagicDamageType.Poison: return BuffType.Corrosion;
            default: return BuffType.Burning;
        }
    }

    // ══════════════════════════════════════════════
    //  Buff/Debuff（委托给 BuffManager）
    // ══════════════════════════════════════════════

    public void TakeDamage(int damageAmount)
    {
        currentHealth -= damageAmount;

        if (currentHealth < 0)
            currentHealth = 0;

        OnDamaged?.Invoke(this, EventArgs.Empty);

        if (currentHealth == 0)
        {
            Die();
        }
        else
        {
            // 非致命伤害 → 播放受伤动画
            TryEnterHurtState();
        }
    }

    /// <summary>
    /// 尝试进入受伤状态（非致命时播放 Hurt 动画）。
    /// 护甲/魔抗削减和 HP 减少均可触发。
    /// </summary>
    private void TryEnterHurtState()
    {
        if (isDead) return;
        if (unit == null || unit.hurtState == null) return;

        unit.stateMachine.ChangeState(unit.hurtState);
    }

    /// <summary>
    /// 治疗指定数值的生命值，不超过最大生命值。
    /// 由治疗技能调用。
    /// </summary>
    /// <param name="_healAmount">治疗量</param>
    public void Heal(int _healAmount)
    {
        if (_healAmount <= 0) return;
        if (isDead) return;

        int maxHP = GetMaxHealth();
        currentHealth = Mathf.Min(currentHealth + _healAmount, maxHP);

        // 通知 UI 刷新（UnitStatWorldUI 等订阅 OnDamaged 来感知血量变化）
        OnDamaged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 直接增减当前生命值，不受 maxHealth 上限限制（负值则扣减，最小值 1）。
    /// 供 FalseLife 等 Buff 到期时使用：RemoveModifier 自动扣减全额加成后，
    /// 调用此方法返还一半，使净损失仅为加成量的 50%。
    /// </summary>
    public void ModifyHealthRaw(int _amount)
    {
        if (isDead) return;

        currentHealth += _amount;
        if (currentHealth < 1)
            currentHealth = 1;

        OnDamaged?.Invoke(this, EventArgs.Empty);
    }

    private void Die()
    {
        if (isDead)
        {
            return;
        }

        isDead = true;

        // 死亡时清除所有 Buff（永久/限时均移除），触发 onRemove 恢复属性修正。
        // 此前仅移除 FalseLife，但 StoneShield 等 Buff 也应随死亡移除。
        if (buffManager != null)
        {
            buffManager.ClearAllBuffs();
        }

        // 切换到死亡状态机（关闭选中/碰撞体/待处理技能）
        if (unit != null && unit.stateMachine != null && unit.deadState != null)
        {
            unit.stateMachine.ChangeState(unit.deadState);
        }

        // 死亡时清空护甲和魔抗
        currentArmorValue = 0;
        currentMagicResistanceValue = 0;
        OnArmorChanged?.Invoke(this, EventArgs.Empty);
        OnMagicResistanceChanged?.Invoke(this, EventArgs.Empty);

        OnDead?.Invoke(this, EventArgs.Empty);

        // 敌人死亡时，所有友方单位获得经验值
        if (unit != null && unit.GetIsEnemy() && experienceReward > 0)
        {
            GrantExperienceToFriendlyUnits(experienceReward);
        }
    }

    /// <summary>
    /// 将经验值分发给所有存活友方单位。
    /// </summary>
    private static void GrantExperienceToFriendlyUnits(int xpAmount)
    {
        if (UnitManager.Instance == null) return;

        List<Unit> friendlyUnits = UnitManager.Instance.GetFriendlyUnitList();
        if (friendlyUnits == null) return;

        for (int i = 0; i < friendlyUnits.Count; i++)
        {
            Unit friendly = friendlyUnits[i];
            if (friendly == null) continue;

            UnitStats stats = friendly.GetComponent<UnitStats>();
            if (stats != null && !stats.GetWhetherUnitDead())
            {
                stats.GainExp(xpAmount);
            }
        }
    }

    // ══════════════════════════════════════════════
    //  Turn-system binding
    // ══════════════════════════════════════════════

    private void TurnSystem_OnTurnChanged(object sender, EventArgs e)
    {
        
    }

    /// <summary>
    /// Reset armor and magic resistance to their maximum values.
    /// Called at the start of this unit's turn in turn-based mode.
    /// </summary>
    public void ResetArmorAndResistance()
    {
        currentArmorValue = armor.GetValue();
        currentMagicResistanceValue = magicResistance.GetValue();
        OnArmorChanged?.Invoke(this, EventArgs.Empty);
        OnMagicResistanceChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 回合制：结算 Buff 效果（-6s 时长 + 执行 Tick）。
    /// 由 TurnManager 在单位回合开始时调用。
    /// </summary>
    public void SettleAlimentsEffect()
    {
        if (buffManager != null)
        {
            buffManager.SettleTurnEffects();
        }
    }

    /// <summary>
    /// 即时制：每帧递减 Buff 时长。
    /// 由 GameModeManager.Update() 调用。
    /// </summary>
    public void UpdateAilmentsRealTime(float deltaTime)
    {
        if (buffManager != null)
        {
            buffManager.UpdateRealTime(deltaTime);
        }
    }

    // ══════════════════════════════════════════════
    //  Combat formulas (private)
    // ══════════════════════════════════════════════

    private bool TargetCanAvoidAttack(UnitStats targetUnitStats)
    {
        int totalEvasion = targetUnitStats.evasion.GetValue();

        // Buff 修正：感电等 Buff 提供闪避加成
        BuffManager targetBuffManager = targetUnitStats.GetComponent<BuffManager>();
        if (targetBuffManager != null)
        {
            totalEvasion += BuffEffects.CalculateEvasionBonus(targetBuffManager.ActiveBuffs);
        }

        return UnityEngine.Random.Range(0, 100) < totalEvasion;
    }

    /// <summary>
    /// Physical damage consumes armor first. Each point of damage depletes 1 armor.
    /// When armor reaches 0, remaining damage overflows to HP.
    /// When Chilled, armor is only 80% effective — 20% of blocked damage still penetrates.
    /// </summary>
    public void AbsorbPhysicalDamage(int damage)
    {
        int absorbed = Mathf.Min(damage, currentArmorValue);
        currentArmorValue -= absorbed;
        OnArmorChanged?.Invoke(this, EventArgs.Empty);

        int overflow = damage - absorbed;

        // Buff 修正：护甲有效性降低时，被挡伤害的 (1 - effectiveness) 穿透到 HP
        if (buffManager != null && buffManager.ActiveBuffs.Count > 0)
        {
            float effectiveness = BuffEffects.CalculateArmorEffectiveness(buffManager.ActiveBuffs);
            if (effectiveness < 1.0f)
            {
                int penetrated = Mathf.RoundToInt(absorbed * (1.0f - effectiveness));
                overflow += penetrated;
            }
        }

        if (overflow > 0)
            TakeDamage(overflow);

        // 存活时才进入 HurtState（避免和 DeadState 冲突导致抽搐）
        if (absorbed > 0 && !isDead)
        {
            TryEnterHurtState();
        }

        // StoneShield 耗尽检测：仅在护甲因受击减少后触发
        if (buffManager != null)
        {
            buffManager.CheckStoneShieldDepletion();
        }
    }

    /// <summary>
    /// Magic damage consumes magic resistance first. Each point of magic damage
    /// depletes 1 MR. When MR reaches 0, remaining damage overflows to HP.
    /// </summary>
    public void AbsorbMagicDamage(int damage)
    {
        int absorbed = Mathf.Min(damage, currentMagicResistanceValue);
        currentMagicResistanceValue -= absorbed;
        OnMagicResistanceChanged?.Invoke(this, EventArgs.Empty);

        int overflow = damage - absorbed;
        if (overflow > 0)
            TakeDamage(overflow);

        // 存活时才进入 HurtState（避免和 DeadState 冲突导致抽搐）
        if (absorbed > 0 && !isDead)
        {
            TryEnterHurtState();
        }

        // StoneShield 耗尽检测：仅在魔抗因受击减少后触发
        if (buffManager != null)
        {
            buffManager.CheckStoneShieldDepletion();
        }
    }

    private bool CanCrit()
    {
        // agility: 每点增加1%暴击几率
        int totalCriticalChance = critChance.GetValue() + agility.GetValue();
        // Random.Range(0, 100) 返回 [0, 99]，用 < 保证 30% 即为 30/100 概率
        return UnityEngine.Random.Range(0, 100) < totalCriticalChance;
    }

    private int CalculateCriticalDamage(int damage)
    {
        // agility: 每点增加5%暴击伤害
        float totalCritPower = (critPower.GetValue() + agility.GetValue() * 5f) * .01f;
        float critDamage = damage * totalCritPower;
        return Mathf.RoundToInt(critDamage);
    }

    // ══════════════════════════════════════════════
    //  Public accessors
    // ══════════════════════════════════════════════

    public float GetHealthNormalized()
    {
        int maxHP = GetMaxHealth();
        return maxHP > 0 ? (float)currentHealth / maxHP : 0f;
    }

    public int GetCurrentHealth() => currentHealth;

    public int GetMaxHealth()
    {
        // vitality: 每点增加10%最大生命值
        return Mathf.RoundToInt(maxHealth.GetValue() * (1f + vitality.GetValue() * 0.10f));
    }

    /// <summary>
    /// Current armor as a 0–1 fraction of max armor.
    /// </summary>
    public float GetArmorNormalized()
    {
        int max = armor.GetValue();
        return max > 0 ? (float)currentArmorValue / max : 0f;
    }

    public int GetCurrentArmor() => currentArmorValue;

    public int GetMaxArmor() => armor.GetValue();

    /// <summary>
    /// Current magic resistance as a 0–1 fraction of max MR.
    /// </summary>
    public float GetMagicResistanceNormalized()
    {
        int max = magicResistance.GetValue();
        return max > 0 ? (float)currentMagicResistanceValue / max : 0f;
    }

    public int GetCurrentMagicResistance() => currentMagicResistanceValue;

    public int GetMaxMagicResistance() => magicResistance.GetValue();

    /// <summary>
    /// 直接削减当前护甲值（不经过伤害管线，不触发护甲吸收/溢出 HP）。
    /// 用于腐蚀等百分比削减效果。不影响护甲最大值（Stat 系统）。
    /// </summary>
    /// <param name="_amount">削减量</param>
    public void ReduceArmor(int _amount)
    {
        if (_amount <= 0) return;

        currentArmorValue = Mathf.Max(0, currentArmorValue - _amount);
        OnArmorChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 直接削减当前魔抗值（不经过伤害管线，不触发魔抗吸收/溢出 HP）。
    /// 用于腐蚀等百分比削减效果。不影响魔抗最大值（Stat 系统）。
    /// </summary>
    /// <param name="_amount">削减量</param>
    public void ReduceMagicResistance(int _amount)
    {
        if (_amount <= 0) return;

        currentMagicResistanceValue = Mathf.Max(0, currentMagicResistanceValue - _amount);
        OnMagicResistanceChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 恢复当前护甲值（不超过最大值）。
    /// 用于消耗品/技能等恢复效果。
    /// </summary>
    /// <param name="_amount">恢复量</param>
    public void RestoreArmor(int _amount)
    {
        if (_amount <= 0) return;

        int maxArmor = GetMaxArmor();
        currentArmorValue = Mathf.Min(maxArmor, currentArmorValue + _amount);
        OnArmorChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 恢复当前魔抗值（不超过最大值）。
    /// 用于消耗品/技能等恢复效果。
    /// </summary>
    /// <param name="_amount">恢复量</param>
    public void RestoreMagicResistance(int _amount)
    {
        if (_amount <= 0) return;

        int maxMR = GetMaxMagicResistance();
        currentMagicResistanceValue = Mathf.Min(maxMR, currentMagicResistanceValue + _amount);
        OnMagicResistanceChanged?.Invoke(this, EventArgs.Empty);
    }

    public Unit GetUnit() => unit;

    public bool GetWhetherUnitDead() => isDead;

    /// <summary>
    /// 有效暴击率（含敏捷加成）：critChance + agility（每点敏捷 +1% 暴击率）
    /// </summary>
    public int GetEffectiveCritChance()
    {
        return critChance.GetValue() + agility.GetValue();
    }

    /// <summary>
    /// 有效暴击伤害倍率百分比（含敏捷加成）：critPower + agility × 5（每点敏捷 +5% 暴击伤害）
    /// 显示值 = 百分比形式（如 200 表示 200% = 2.0x），与伤害公式中 ×0.01 之前的值一致。
    /// </summary>
    public int GetEffectiveCritPower()
    {
        return critPower.GetValue() + agility.GetValue() * 5;
    }

    /// <summary>
    /// 根据伤害类别计算伤害标量（不含暴击/护甲/异常结算）。
    /// 用于对不走完整伤害管线的目标（如可破坏物 IDamageable）造成伤害。
    /// Physic = physicalDamage × (1 + strength × 5%)，Magic = 对应元素 × (1 + intelligence × 5%)。
    /// </summary>
    public int GetDamageValue(DamageCategory category, MagicDamageType magicType)
    {
        if (category == DamageCategory.Physic)
            // strength: 每点增加5%物理伤害
            return Mathf.RoundToInt(physicalDamage.GetValue() * (1f + strength.GetValue() * 0.05f));
        else
            // intelligence: 每点增加5%魔法伤害（所有类型）
            return Mathf.RoundToInt(GetElementalDamageValue(magicType) * (1f + intelligence.GetValue() * 0.05f));
    }

    [System.Obsolete("Use GetDamageValue(DamageCategory, MagicDamageType) instead.")]
    public int GetTotalDamageValue()
    {
        // strength: 每点增加5%物理伤害
        int physical = Mathf.RoundToInt(physicalDamage.GetValue() * (1f + strength.GetValue() * 0.05f));
        // intelligence: 每点增加5%魔法伤害（所有类型）
        int magical = Mathf.RoundToInt((fireDamage.GetValue() + iceDamage.GetValue()
            + poisonDamage.GetValue() + arcaneDamage.GetValue())
            * (1f + intelligence.GetValue() * 0.05f));
        return physical + magical;
    }

    public string GetUnitName()
    {
        return unit.name;
    }
}
