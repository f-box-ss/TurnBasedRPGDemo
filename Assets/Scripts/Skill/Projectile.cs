using System;
using UnityEngine;

/// <summary>
/// 简易飞行弹道组件。
/// 挂载在技能生成的弹道预制体上，以固定速度飞向目标位置，到达后自动销毁。
/// </summary>
public class Projectile : MonoBehaviour
{
    [Tooltip("飞行速度（世界单位/秒）")]
    [SerializeField]
    private float speed = 10f;

    [Tooltip("到达目标的最小判定距离")]
    [SerializeField]
    private float arrivalThreshold = 0.1f;

    [Tooltip("弹体消失时生成的特效（可选）")]
    [SerializeField]
    private GameObject endVFX;

    /// <summary>飞行目标世界坐标</summary>
    private Vector3 targetPosition;

    /// <summary>是否已初始化目标位置</summary>
    private bool initialized;

    /// <summary>弹道到达目标时触发的回调，由技能脚本绑定伤害逻辑</summary>
    public Action OnArrival;

    /// <summary>
    /// 设置弹道目标位置，由技能脚本在 Instantiate 后调用。
    /// </summary>
    public void SetTarget(Vector3 _targetPosition)
    {
        this.targetPosition = _targetPosition;
        initialized = true;
    }

    /// <summary>
    /// 设置飞行速度（可选，用于在实例化后覆盖预制体默认值）。
    /// </summary>
    public void SetSpeed(float _newSpeed)
    {
        speed = _newSpeed;
    }

    private void Update()
    {
        if (!initialized)
        {
            return;
        }

        Vector3 currentPos = transform.position;
        Vector3 delta = targetPosition - currentPos;
        float dist = delta.magnitude;

        // 到达目标：销毁弹道
        if (dist <= arrivalThreshold)
        {
            OnArrived();
            return;
        }

        // 向目标移动
        float step = speed * Time.deltaTime;
        if (step >= dist)
        {
            // 本帧可达：直接对齐
            transform.position = targetPosition;
            OnArrived();
            return;
        }

        Vector3 moveDir = delta / dist;
        transform.position = currentPos + moveDir * step;

        // 飞行朝向：面朝飞行方向
        transform.forward = moveDir;
    }

    /// <summary>
    /// 弹道到达目标时调用：触发伤害回调并销毁自身。
    /// 子类可重写以在到达时注入额外逻辑（如范围伤害），
    /// 重写时应调用 base.OnArrived() 以复用单体回调 / 消失特效 / 自我销毁。
    /// </summary>
    protected virtual void OnArrived()
    {
        OnArrival?.Invoke();

        // 生成消失特效，3 秒后自动清除
        if (endVFX != null)
        {
            GameObject vfx = Instantiate(endVFX, transform.position, Quaternion.identity);
            Destroy(vfx, 3f);
        }

        Destroy(gameObject);
    }
}
