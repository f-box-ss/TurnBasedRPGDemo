using UnityEngine;

/// <summary>
/// 调试辅助：在 Start 中启用 UnitIdleState 的 DebugGroundClick 开关。
/// 挂载到场景中任意 GameObject 上即可。
/// 启用后，每次左键点击被 UnitIdleState 拦截时会在 Console 输出原因。
/// 排查完毕后移除此组件或禁用 GameObject。
/// </summary>
public class GroundClickDebugEnabler : MonoBehaviour
{
    [Tooltip("勾选后启用调试日志")]
    [SerializeField] private bool enableDebug = true;

    private void Start()
    {
        UnitIdleState.DebugGroundClick = enableDebug;
        if (enableDebug)
        {
            Debug.Log("[GroundClickDebug] UnitIdleState 调试日志已启用。选中角色后点击地面，观察 Console 中的拦截原因。排查完毕后移除此组件。");
        }
    }

    private void OnDestroy()
    {
        UnitIdleState.DebugGroundClick = false;
    }
}
