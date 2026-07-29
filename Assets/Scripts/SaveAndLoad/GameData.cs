using System.Collections.Generic;
using UnityEngine;

[System.Serializable]
public class GameData
{
    /// <summary>HexGridManager 生成的六边形网格存档数据</summary>
    public HexGridSaveData hexGrid = new HexGridSaveData();

    /// <summary>全队伍各单位的背包 / 装备存档数据</summary>
    public PartyInventorySaveData partyInventory = new PartyInventorySaveData();

    public GameData()
    {
        
    }

}
