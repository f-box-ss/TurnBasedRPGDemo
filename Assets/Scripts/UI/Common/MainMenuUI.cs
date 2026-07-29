using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
public class MainMenuUI : MonoBehaviour
{
    [SerializeField] private string sceneName = "MainScene";
    [SerializeField] private GameObject continueButton;
    [SerializeField] private GameObject darkScreen;
    private Animator screenFadeAnim;
    private bool _isFading;
    private static readonly int FadeInHash = Animator.StringToHash("FadeIn");

    private void Awake()
    {
        if (darkScreen == null)
        {
            Debug.LogError("MainMenuUI: darkScreen 未在 Inspector 中赋值，渐黑动画将无法播放。");
            return;
        }

        screenFadeAnim = darkScreen.GetComponent<Animator>();
        if (screenFadeAnim == null)
        {
            Debug.LogWarning("MainMenuUI: darkScreen 上未找到 Animator 组件，渐黑动画将无法播放。");
        }
    }

    private void Start()
    {
        // continueButton 未在 Inspector 赋值时直接跳过，避免空引用
        if (continueButton == null)
        {
            Debug.LogWarning("MainMenuUI: continueButton 未赋值，跳过存档检测。请在 Inspector 关联 Continue 按钮。");
            return;
        }

        CanvasGroup canvasGroup = continueButton.GetComponent<CanvasGroup>();
        if (canvasGroup == null)
        {
            return;
        }

        // SaveManager.Instance 可能尚未就绪（场景缺失或执行顺序），保守视为无存档
        bool hasSave = SaveManager.Instance != null && SaveManager.Instance.HasSaveData();
        if (!hasSave)
        {
            // 无存档：调暗并真正禁用 Continue 按钮（仅改 alpha 不影响点击，需同时关掉交互与射线拦截）
            canvasGroup.alpha = .4f;
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;
        }
    }

    public void NewGame()
    {
        // 与 Start 一致地防御 SaveManager.Instance 为空（场景缺失或执行顺序）
        if (SaveManager.Instance != null)
        {
            SaveManager.Instance.DeleteSaveData();
        }

        StartFadeAndLoad();
    }

    public void ContinueGame()
    {
        StartFadeAndLoad();
    }

    /// <summary>触发渐黑动画，等 clip 播完后再加载场景。</summary>
    private void StartFadeAndLoad()
    {
        // 防止重复点击导致多次协程叠加
        if (_isFading)
        {
            return;
        }

        StartCoroutine(FadeAndLoadCoroutine());
    }

    private IEnumerator FadeAndLoadCoroutine()
    {
        _isFading = true;
        // 使用 Trigger 而非 Bool：AnyState → FadeIn 的过渡不会被反复触发
        screenFadeAnim.SetTrigger(FadeInHash);

        // 等一帧让 Animator 进入 FadeIn 状态，再读取实际 clip 时长
        yield return null;
        float duration = screenFadeAnim.GetCurrentAnimatorStateInfo(0).length;
        yield return new WaitForSeconds(duration);       

        SceneManager.LoadScene(sceneName);
    }

    public void ExitGame()
    {
        Debug.Log("Exit Game");
        //Application.Quit();
    }
}
