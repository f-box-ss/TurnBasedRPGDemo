using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 动画事件触发器。
/// 挂载在 Animator 所在 GameObject 上，通过 Animation Event 调用公开方法，
/// 在动画的指定帧触发弹道生成和动画完成等事件。
/// </summary>
public class AnimationTrigger : MonoBehaviour
{
    /// <summary>弹道生成时机（由 Animation Event 调用）</summary>
    public UnityEvent OnProjectileSpawn;

    /// <summary>动画完成时机（由 Animation Event 调用）</summary>
    public UnityEvent OnAnimationComplete;

    /// <summary>
    /// 由 Animation Event 调用，触发弹道生成。
    /// 在动画窗口中添加 Event，选择此方法即可。
    /// </summary>
    public void TriggerProjectileSpawn()
    {
        OnProjectileSpawn?.Invoke();
    }

    /// <summary>
    /// 由 Animation Event 调用，触发动画完成。
    /// 在动画窗口中添加 Event，选择此方法即可。
    /// </summary>
    public void TriggerAnimationComplete()
    {
        OnAnimationComplete?.Invoke();
    }
}
