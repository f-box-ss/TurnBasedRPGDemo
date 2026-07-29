using UnityEngine;

public interface ISaveManager
{   
    

    void LoadData(GameData _data)
    {
        
    }

    void SaveData(ref GameData _data)//ref: 在调用数据时 可以改变它
    {
        
    }
}
