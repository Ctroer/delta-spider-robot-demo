namespace SpiderRobot.Core.StateMachine;

public enum CellState
{
    Disconnected = 0,
    Connecting,
    Homing,
    Idle,
    Running,
    Paused,
    Stopping,
    Faulted,
    Recovering,
}

/// <summary>
/// 单元状态机。任何设备动作前都应该先确认状态允许。
/// 状态不能随便跳，例如 Running 不能直接回 Idle，必须先 Stopping。
/// </summary>
public sealed class CellStateMachine
{
    private static readonly Dictionary<CellState, CellState[]> Allowed = new()
    {
        [CellState.Disconnected] = new[] { CellState.Connecting },
        [CellState.Connecting] = new[] { CellState.Homing, CellState.Faulted },
        [CellState.Homing] = new[] { CellState.Idle, CellState.Faulted },
        [CellState.Idle] = new[] { CellState.Running, CellState.Disconnected, CellState.Faulted },
        [CellState.Running] = new[] { CellState.Paused, CellState.Stopping, CellState.Faulted },
        [CellState.Paused] = new[] { CellState.Running, CellState.Stopping, CellState.Faulted },
        [CellState.Stopping] = new[] { CellState.Idle, CellState.Faulted },
        [CellState.Faulted] = new[] { CellState.Recovering, CellState.Disconnected },
        [CellState.Recovering] = new[] { CellState.Idle, CellState.Faulted, CellState.Disconnected },
    };

    public CellState State { get; private set; } = CellState.Disconnected;

    public event Action<CellState, CellState>? StateChanged;

    public bool CanTransitionTo(CellState next)
    {
        if (next == CellState.Faulted && State != CellState.Faulted)
        {
            return true; // 任何状态都可以进入故障
        }
        return Allowed.TryGetValue(State, out CellState[]? targets)
            && Array.IndexOf(targets, next) >= 0;
    }

    public OperationResult TransitionTo(CellState next)
    {
        if (!CanTransitionTo(next))
        {
            return OperationResult.Fail($"状态不允许从 {State} 跳到 {next}。");
        }

        CellState previous = State;
        State = next;
        StateChanged?.Invoke(previous, next);
        return OperationResult.Ok();
    }

    /// <summary>故障恢复后强制回到 Disconnected，要求重新连接/回零。</summary>
    public void ForceDisconnected()
    {
        CellState previous = State;
        State = CellState.Disconnected;
        StateChanged?.Invoke(previous, State);
    }
}
