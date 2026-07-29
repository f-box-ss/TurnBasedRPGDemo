using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 音频管理器（单例，DontDestroyOnLoad）。
/// 管理背景音乐播放：主菜单 / 探索 / 战斗 / 胜利，支持交叉淡入淡出。
/// 通过订阅 TurnManager 事件自动切换，不主动查询游戏状态。
/// </summary>
public class AudioManager : MonoBehaviour
{
    public static AudioManager Instance { get; private set; }

    [Header("音乐片段")]
    [SerializeField] private AudioClip menuMusic;
    [SerializeField] private AudioClip normalMusic;
    [SerializeField] private AudioClip battleMusic;
    [SerializeField] private AudioClip victoryMusic;

    [Header("过渡")]
    [Tooltip("交叉淡入淡出持续时间（秒）")]
    [SerializeField] private float crossfadeDuration = 1f;

    [Tooltip("音乐音量")]
    [SerializeField] [Range(0f, 1f)] private float musicVolume = 0.7f;

    private AudioSource sourceA;
    private AudioSource sourceB;
    private bool isUsingSourceA = true;

    private Coroutine crossfadeCoroutine;
    private Coroutine victoryCoroutine;

    /// <summary>当前正在播放的音乐片段（用于防重入判断）</summary>
    private AudioClip currentMusic;

    #region Unity 生命周期

    private void Awake()
    {
        if (Instance != null)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        // 创建两个 AudioSource 用于交叉淡入淡出
        sourceA = gameObject.AddComponent<AudioSource>();
        sourceB = gameObject.AddComponent<AudioSource>();
        sourceA.loop = true;
        sourceB.loop = true;
        sourceA.volume = 0f;
        sourceB.volume = 0f;
    }

    private void Start()
    {
        // 订阅场景加载事件（包括初始场景后的每次加载）
        SceneManager.sceneLoaded += OnSceneLoaded;

        // 尝试订阅 TurnManager 事件（TurnManager.Awake 可能尚未执行，防御性判空）
        TrySubscribeTurnManager();

        // 根据当前场景播放初始音乐
        PlayMusicForScene(SceneManager.GetActiveScene().name);
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;

        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.OnCombatStart -= OnCombatStart;
            TurnManager.Instance.OnCombatEnd -= OnCombatEnd;
        }
    }

    #endregion

    #region 事件处理

    /// <summary>
    /// 场景加载回调：重新订阅 TurnManager 事件 + 切换场景对应音乐。
    /// 每次都先解绑再绑定，防止重复订阅。
    /// </summary>
    private void OnSceneLoaded(Scene _scene, LoadSceneMode _mode)
    {
        // 停止正在进行的胜利音乐协程（场景切换时立即终止）
        if (victoryCoroutine != null)
        {
            StopCoroutine(victoryCoroutine);
            victoryCoroutine = null;
        }

        TrySubscribeTurnManager();
        PlayMusicForScene(_scene.name);
    }

    /// <summary>
    /// 战斗开始回调：切换到战斗音乐。
    /// </summary>
    private void OnCombatStart()
    {
        PlayMusic(battleMusic, crossfade: true, loop: true);
    }

    /// <summary>
    /// 战斗结束回调：播放胜利音乐 → 切回探索音乐。
    /// </summary>
    private void OnCombatEnd()
    {
        if (victoryCoroutine != null)
        {
            StopCoroutine(victoryCoroutine);
        }
        victoryCoroutine = StartCoroutine(VictoryMusicSequence());
    }

    #endregion

    #region 订阅管理

    /// <summary>
    /// 尝试订阅 TurnManager 事件（先解绑再绑定，保证幂等）。
    /// TurnManager.Instance 为 null 时静默跳过（场景中可能不存在 TurnManager 预制体）。
    /// </summary>
    private void TrySubscribeTurnManager()
    {
        if (TurnManager.Instance == null)
        {
            return;
        }

        TurnManager.Instance.OnCombatStart -= OnCombatStart;
        TurnManager.Instance.OnCombatEnd -= OnCombatEnd;
        TurnManager.Instance.OnCombatStart += OnCombatStart;
        TurnManager.Instance.OnCombatEnd += OnCombatEnd;
    }

    #endregion

    #region 音乐切换

    /// <summary>
    /// 根据场景名播放对应音乐。
    /// MainMenu → 主菜单音乐，其余场景 → 探索音乐。
    /// </summary>
    private void PlayMusicForScene(string _sceneName)
    {
        if (_sceneName == "MainMenu")
        {
            PlayMusic(menuMusic, crossfade: false, loop: true);
        }
        else
        {
            PlayMusic(normalMusic, crossfade: false, loop: true);
        }
    }

    /// <summary>
    /// 播放指定音乐片段。
    /// </summary>
    /// <param name="_clip">要播放的音乐片段（null 时静默跳过）</param>
    /// <param name="crossfade">是否使用交叉淡入淡出过渡</param>
    /// <param name="loop">是否循环播放</param>
    private void PlayMusic(AudioClip _clip, bool crossfade, bool loop)
    {
        if (_clip == null)
        {
            return;
        }

        // 已在播放同一片段，跳过（防止重复触发导致音乐重头播放）
        if (_clip == currentMusic)
        {
            return;
        }

        currentMusic = _clip;

        if (crossfadeCoroutine != null)
        {
            StopCoroutine(crossfadeCoroutine);
        }

        if (crossfade)
        {
            crossfadeCoroutine = StartCoroutine(CrossfadeCoroutine(_clip, loop));
        }
        else
        {
            // 立即切换：当前活跃的 AudioSource 直接切换 clip
            AudioSource active = GetActiveSource();
            active.Stop();
            active.clip = _clip;
            active.loop = loop;
            active.volume = musicVolume;
            active.Play();

            // 静音闲置的 AudioSource
            AudioSource inactive = GetInactiveSource();
            inactive.Stop();
            inactive.volume = 0f;
        }
    }

    /// <summary>
    /// 交叉淡入淡出协程：新片段在闲置 AudioSource 上淡入，当前活跃 AudioSource 淡出。
    /// 使用 Time.unscaledDeltaTime 确保战斗暂停（Time.timeScale=0）时过渡也正常进行。
    /// </summary>
    private IEnumerator CrossfadeCoroutine(AudioClip _newClip, bool _loop)
    {
        AudioSource incoming = GetInactiveSource();
        AudioSource outgoing = GetActiveSource();

        incoming.clip = _newClip;
        incoming.loop = _loop;
        incoming.volume = 0f;
        incoming.Play();

        float elapsed = 0f;
        while (elapsed < crossfadeDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = elapsed / crossfadeDuration;
            incoming.volume = Mathf.Lerp(0f, musicVolume, t);
            outgoing.volume = Mathf.Lerp(musicVolume, 0f, t);
            yield return null;
        }

        incoming.volume = musicVolume;
        outgoing.volume = 0f;
        outgoing.Stop();

        // 交换活跃标记
        isUsingSourceA = !isUsingSourceA;
        crossfadeCoroutine = null;
    }

    /// <summary>
    /// 胜利音乐序列：播放胜利音乐（不循环）→ 等待播完 → 交叉淡入切回探索音乐。
    /// </summary>
    private IEnumerator VictoryMusicSequence()
    {
        // 播放胜利音乐（非循环）
        PlayMusic(victoryMusic, crossfade: false, loop: false);

        if (victoryMusic != null)
        {
            yield return new WaitForSeconds(victoryMusic.length);
        }
        else
        {
            // 未赋值胜利音乐时的兜底：等待 3 秒后切回
            yield return new WaitForSeconds(3f);
        }

        // 切回探索音乐（交叉淡入）
        currentMusic = null; // 重置，否则 PlayMusic 会因为 _clip == currentMusic 而跳过
        PlayMusic(normalMusic, crossfade: true, loop: true);
        victoryCoroutine = null;
    }

    #endregion

    #region 辅助

    /// <summary>获取当前活跃的 AudioSource（正在播放的）</summary>
    private AudioSource GetActiveSource()
    {
        return isUsingSourceA ? sourceA : sourceB;
    }

    /// <summary>获取当前闲置的 AudioSource（用于淡入新片段）</summary>
    private AudioSource GetInactiveSource()
    {
        return isUsingSourceA ? sourceB : sourceA;
    }

    #endregion
}
