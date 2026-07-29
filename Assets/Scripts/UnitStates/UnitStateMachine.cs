public class UnitStateMachine
{
    public UnitState currentState { get; private set; }

    public void Initialize(UnitState _startState)
    {
        currentState = _startState;
        currentState.Enter();
    }

    public void ChangeState(UnitState _newState)
    {
        if (currentState == null)
        {
            UnityEngine.Debug.LogError("UnitStateMachine: currentState 为 null，可能未调用 Initialize()。");
            return;
        }

        if (_newState == null)
        {
            UnityEngine.Debug.LogError("UnitStateMachine: 尝试切换到 null 状态。");
            return;
        }

        currentState.Exit();
        currentState = _newState;
        currentState.Enter();
    }
}
