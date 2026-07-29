using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 通用飘字管理器（单例）：对象池 + 颜色映射 + 订阅全局伤害/升级事件。
/// 挂载到场景中的持久化 GameObject 上。
/// </summary>
public class FloatingTextManager : MonoBehaviour
{
    public static FloatingTextManager Instance { get; private set; }

    [Header("预制体")]
    [SerializeField] private FloatingText popupPrefab;

    [Header("对象池")]
    [SerializeField] private int poolSize = 15;

    [Header("偏移")]
    [Tooltip("飘字在目标头顶上方的高度偏移")]
    [SerializeField] private float heightOffset = 2.5f;

    private Queue<FloatingText> pool;

    // ──── 颜色映射 ────

    private static readonly Color PhysicColor = new(0.95f, 0.95f, 0.95f);
    private static readonly Color LevelUpColor = Color.yellow;

    private static readonly Dictionary<MagicDamageType, Color> MagicColors = new()
    {
        { MagicDamageType.Fire,   new Color(1f,   0.35f, 0.2f) },
        { MagicDamageType.Ice,    new Color(0.2f,  0.7f,  1f)  },
        { MagicDamageType.Poison, new Color(0.35f, 1f,   0.2f) },
        { MagicDamageType.Arcane, new Color(0.75f, 0.2f,  1f)  },
    };

    // ──── 生命周期 ────

    private void Awake()
    {
        if (Instance != null)
        {
            Debug.LogError("Duplicate FloatingTextManager: " + transform + " - " + Instance);
            Destroy(gameObject);
            return;
        }
        Instance = this;

        if (popupPrefab == null)
        {
            Debug.LogError("FloatingTextManager: popupPrefab 未在 Inspector 中赋值。");
            return;
        }

        pool = new Queue<FloatingText>(poolSize);
        for (int i = 0; i < poolSize; i++)
        {
            FloatingText popup = Instantiate(popupPrefab, transform);
            popup.gameObject.SetActive(false);
            pool.Enqueue(popup);
        }
    }

    private void Start()
    {
        UnitStats.OnAnyDamagePopup += OnDamageDealt;
        UnitStats.OnLevelUp += OnUnitLevelUp;
    }

    private void OnDestroy()
    {
        UnitStats.OnAnyDamagePopup -= OnDamageDealt;
        UnitStats.OnLevelUp -= OnUnitLevelUp;
    }

    // ──── 事件处理 ────

    private void OnDamageDealt(int damage, DamageCategory category, MagicDamageType magicType, Vector3 worldPos)
    {
        FloatingText popup = GetPopup();
        if (popup == null) return;

        Color color = GetDamageColor(category, magicType);
        Vector3 spawnPos = worldPos + Vector3.up * heightOffset;
        popup.Show(damage, color, spawnPos);
    }

    private void OnUnitLevelUp(Vector3 worldPos)
    {
        FloatingText popup = GetPopup();
        if (popup == null) return;

        Vector3 spawnPos = worldPos + Vector3.up * heightOffset;
        popup.ShowText("Level Up!", LevelUpColor, spawnPos);
    }

    // ──── 对象池 ────

    private FloatingText GetPopup()
    {
        if (popupPrefab == null)
        {
            Debug.LogError("FloatingTextManager: popupPrefab 未赋值。");
            return null;
        }

        if (pool.Count > 0)
        {
            return pool.Dequeue();
        }

        FloatingText popup = Instantiate(popupPrefab, transform);
        return popup;
    }

    public void ReturnToPool(FloatingText popup)
    {
        popup.gameObject.SetActive(false);
        pool.Enqueue(popup);
    }

    /// <summary>
    /// 显示自定义文字飘字（用于"未命中"等非数值提示）。
    /// </summary>
    public void ShowFloatingText(string text, Color color, Vector3 worldPos)
    {
        FloatingText popup = GetPopup();
        if (popup == null) return;
        Vector3 spawnPos = worldPos + Vector3.up * heightOffset;
        popup.ShowText(text, color, spawnPos);
    }

    /// <summary>
    /// 显示带伤害类别颜色的文字飘字（用于"暴击 XXX"等）。
    /// 颜色与 OnDamageDealt 使用相同的 GetDamageColor 逻辑。
    /// </summary>
    public void ShowDamageFloatingText(string text, DamageCategory category,
        MagicDamageType magicType, Vector3 worldPos)
    {
        FloatingText popup = GetPopup();
        if (popup == null) return;
        Color color = GetDamageColor(category, magicType);
        Vector3 spawnPos = worldPos + Vector3.up * heightOffset;
        popup.ShowText(text, color, spawnPos);
    }

    // ──── 颜色 ────

    private static Color GetDamageColor(DamageCategory category, MagicDamageType magicType)
    {
        if (category == DamageCategory.Physic)
        {
            return PhysicColor;
        }

        return MagicColors.TryGetValue(magicType, out Color c) ? c : Color.white;
    }
}
