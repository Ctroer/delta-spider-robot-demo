using SpiderRobot.Core;

namespace SpiderRobot.Communication.Transport;

public sealed class MockLineResponse
{
    public string? Line { get; init; }
    public TimeSpan Delay { get; init; } = TimeSpan.Zero;
    public bool Disconnect { get; init; }
    public bool Timeout { get; init; }

    public static MockLineResponse Ok(string line, TimeSpan? delay = null)
        => new() { Line = line, Delay = delay ?? TimeSpan.Zero };

    public static MockLineResponse Silent(TimeSpan? delay = null)
        => new() { Timeout = true, Delay = delay ?? TimeSpan.Zero };

    public static MockLineResponse Drop()
        => new() { Disconnect = true };
}

/// <summary>
/// 离线测试用传输层：把预置回复按顺序返回，可模拟超时、断线、延迟。
/// </summary>
public sealed class MockLineTransport : ILineTransport
{
    private readonly Queue<MockLineResponse> _responses = new();
    private readonly object _gate = new();

    public bool IsConnected { get; private set; }
    public List<string> SentLines { get; } = new();
    public int ConnectCount { get; private set; }

    /// <summary>设置后，每次 SendLine 自动生成一条回复，便于模拟“收到指令立即 Ok”。</summary>
    public Func<string, string?>? AutoResponder { get; set; }

    public void Enqueue(MockLineResponse response)
    {
        lock (_gate)
        {
            _responses.Enqueue(response);
        }
    }

    public Task<OperationResult> ConnectAsync(CancellationToken cancellationToken = default)
    {
        ConnectCount++;
        IsConnected = true;
        return Task.FromResult(OperationResult.Ok());
    }

    public Task<OperationResult> SendLineAsync(
        string line, CancellationToken cancellationToken = default)
    {
        if (!IsConnected)
        {
            return Task.FromResult(OperationResult.Fail("Mock 未连接。"));
        }

        SentLines.Add(line);
        if (AutoResponder != null)
        {
            string? response = AutoResponder(line);
            if (response != null)
            {
                Enqueue(MockLineResponse.Ok(response));
            }
        }
        return Task.FromResult(OperationResult.Ok());
    }

    public async Task<OperationResult<string>> ReadLineAsync(
        TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (!IsConnected)
        {
            return OperationResult<string>.Fail("Mock 未连接。");
        }

        MockLineResponse response;
        lock (_gate)
        {
            if (_responses.Count == 0)
            {
                response = MockLineResponse.Silent(timeout);
            }
            else
            {
                response = _responses.Dequeue();
            }
        }

        if (response.Delay > TimeSpan.Zero)
        {
            try
            {
                await Task.Delay(response.Delay, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return OperationResult<string>.Fail("读取被取消。");
            }
        }

        if (response.Disconnect)
        {
            IsConnected = false;
            return OperationResult<string>.Fail("Mock 连接已断开。");
        }
        if (response.Timeout)
        {
            return OperationResult<string>.Fail("等待回复超时（Mock）。");
        }
        return OperationResult<string>.Ok(response.Line ?? "");
    }

    public void Disconnect()
    {
        IsConnected = false;
    }

    public void Dispose()
    {
        Disconnect();
    }
}
