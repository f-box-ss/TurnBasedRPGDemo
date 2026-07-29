using UnityEngine;

public class InputManager : MonoBehaviour
{
    public static InputManager Instance { get; private set; }

    [Header("层级")]
    [Tooltip("ItemObject 所在的 Layer（用于 UnitIdleState 判断点击是否在物品上）")]
    [SerializeField] private LayerMask itemLayerMask;

    /// <summary>ItemObject 所在层级（公开只读，供 UnitIdleState 使用）</summary>
    public LayerMask ItemLayerMask => itemLayerMask;

    [Tooltip("DeadUnit 所在的 Layer（用于 UnitIdleState 判断点击是否在死亡敌人尸体上）")]
    [SerializeField] private LayerMask deadUnitLayerMask;

    /// <summary>DeadUnit 所在层级（公开只读，供 UnitIdleState 使用）</summary>
    public LayerMask DeadUnitLayerMask => deadUnitLayerMask;

    private void Awake()
    {
        if (Instance != null)
        {
            Debug.LogError("There's more than one InputManager" + transform + "-" + Instance);
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }


    public Vector2 GetMouseScreenPosition()
    {
        return Input.mousePosition;
    }

    public bool IsMouseButtonDownLeft()
    {
        return Input.GetMouseButtonDown(0);
    }

    public Vector2 GetCameraMoveVector()
    {
        Vector2 inputMoveDir = new Vector2(0, 0);
        if (Input.GetKey(KeyCode.W))
        {
            inputMoveDir.y += 1f;
        }

        if (Input.GetKey(KeyCode.S))
        {
            inputMoveDir.y -= 1f;
        }

        if (Input.GetKey(KeyCode.A))
        {
            inputMoveDir.x -= 1f;
        }

        if (Input.GetKey(KeyCode.D))
        {
            inputMoveDir.x += 1f;
        }

        return inputMoveDir;
    }



    //中键拖拽视角旋转
    public float GetCameraRotateAmount()
    {
        
        if (Input.GetMouseButton(2))//按住鼠标中键来旋转视角
        {
            // 获取鼠标横向拖拽值
            float mouseX = Input.GetAxis("Mouse X");
            return mouseX;
        }
        return 0f;
    }

    public float GetCameraZoomAmount()
    {
        float zoomAmount = 0f;
        
        if (Input.mouseScrollDelta.y > 0)
        {
            zoomAmount -= 1f;
        }
        if (Input.mouseScrollDelta.y < 0)
        {
            zoomAmount += 1f;
        }
        return zoomAmount;
    }

    public float GetCameraFOVZoomAmount()
    {
        float targetVerticalFOV = 0f;

        if (Input.GetKey(KeyCode.LeftControl))
        {
            
            if (Input.mouseScrollDelta.y > 0)
            {
                targetVerticalFOV -= 5f;
            }
            if (Input.mouseScrollDelta.y < 0)
            {
                targetVerticalFOV += 5f;
            }
        }

        return targetVerticalFOV;
    }

    public bool GetForbidFollowOffset()
    {
        return Input.GetKey(KeyCode.LeftControl);
    }
}
