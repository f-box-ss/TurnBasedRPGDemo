using System.Collections.Generic;
using UnityEngine;
using System.Linq;
using System.IO;
public class SaveManager : MonoBehaviour
{
    public static SaveManager Instance { get; private set; }

    [SerializeField] private string fileName;
    private GameData gameData;
    private List<ISaveManager> saveManagers;
    private FileDataHandler dataHandler;

    [ContextMenu("Delete Save file")]
    public void DeleteSaveData()
    {
        EnsureDataHandler();
        dataHandler.Delete();
    }
    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Debug.LogWarning("SavaManager: 检测到多个实例，已销毁重复项。");
            DestroyImmediate(gameObject);
            return;
        }
    }

    private void Start()
    {
        EnsureDataHandler();
        saveManagers = FindAllSaveManagers();

        LoadGame();
    }

    /// <summary>
    /// 确保 dataHandler 已初始化（含 fileName 空串兜底）。
    /// 供 Start / HasSaveData / DeleteSaveData 复用，避免因执行顺序早于 Start 而空引用。
    /// </summary>
    private void EnsureDataHandler()
    {
        // fileName 未在 Inspector 填写（默认空串）时兜底，避免 Path.Combine 得到目录路径
        // 导致存档静默读写失败（Load 恒 null、Save 对目录 FileMode.Create 抛异常被吞）
        if (string.IsNullOrWhiteSpace(fileName))
        {
            Debug.LogWarning("SaveManager: fileName 未配置，已回退为默认 \"savegame.json\"。");
            fileName = "savegame.json";
        }

        if (dataHandler == null)
        {
            dataHandler = new FileDataHandler(Application.persistentDataPath, fileName);
        }
    }

    public void NewGame()
    {
        gameData = new GameData();
    }

    public void LoadGame()
    {
        gameData = dataHandler.Load();

        if(this.gameData == null)
        {
            Debug.Log("No Save Data Found");
            NewGame();
        }

        foreach(ISaveManager saveManager in saveManagers)
        {
            saveManager.LoadData(gameData);
        }
    }

    public void SaveGame()
    {
        // 组件被禁用时 Start 不执行但 OnApplicationQuit 仍会派发，此时二者为 null，
        // 直接返回避免 NullReferenceException
        if (saveManagers == null || dataHandler == null)
        {
            return;
        }

        // 没有任何数据提供者（ISaveManager）时不写档：
        // 主菜单场景里只有 SaveManager 本身、没有 HexGridManager/PartyInventoryManager，
        // 若照常写档会生成"空存档"文件，使 Continue 按钮误判为已有存档。
        // 只有真正进入 MainScene（存在数据提供者）后才写档。
        if (saveManagers.Count == 0)
        {
            return;
        }

        foreach(ISaveManager saveManager in saveManagers)
        {
            saveManager.SaveData(ref gameData);
        }

        dataHandler.Save(gameData);
    }

    private void OnApplicationQuit()
    {
        SaveGame();
    }

    private List<ISaveManager> FindAllSaveManagers()
    {
        IEnumerable<ISaveManager> saveManagers = FindObjectsByType<MonoBehaviour>().OfType<ISaveManager>();

        return new List<ISaveManager>(saveManagers);
    }

    public bool HasSaveData()
    {
        // 可能在本组件 Start 之前被 MainMenuUI 调用，此处确保 dataHandler 已就绪
        EnsureDataHandler();

        return dataHandler.Load() != null;
    }
}
