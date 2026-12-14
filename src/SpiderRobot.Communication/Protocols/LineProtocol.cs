using SpiderRobot.Communication.Transport;
using SpiderRobot.Core;

namespace SpiderRobot.Communication.Protocols;

/// <summary>
/// 一问一答的行协议封装：发送 → 读回复 → 超时重试 → 断线重连。
/// 工业现场最重要的一点：任何命令都应有超时，不能无限等。
/// </summary>
public sealed class LineProtocol
{
    private readonly ILineTransport _transport;
    private readonly TimeSpan _connectTimeout;

    public LineProtocol(ILineTransport transport, TimeSpan? connectTimeout = null)
    {
        _transport = transport;
        _connectTimeout = connectTimeout ?? TimeSpan.FromSeconds(3);
    }

    public ILineTransport Transport => _transport;

    public async Task<OperationResult<string>> RequestAsync(
        string command,
        TimeSpan timeout,
        int retries = 1,
        CancellationToken cancellationToken = default)
    {
        string lastError = "未知错误";

        for (int attempt = 0; attempt <= retries; ++attempt)
        {
            if (!_transport.IsConnected)
            {
                OperationResult connected = await _transport.ConnectAsync(cancellationToken);
                if (!connected.Success)
                {
                    lastError = connected.Error ?? "连接失败";
                    continue;
                }
            }

            OperationResult sent = await _transport.SendLineAsync(command, cancellationToken);
            if (!sent.Success)
            {
                lastError = sent.Error ?? "发送失败";
                _transport.Disconnect();
                continue;
            }

            OperationResult<string> received = await _transport.ReadLineAsync(timeout, cancellationToken);
            if (received.Success)
            {
                return OperationResult<string>.Ok(received.Value!.Trim());
            }

            lastError = received.Error ?? "接收失败";
            if (received.Error?.Contains("超时", StringComparison.Ordinal) == true
                || received.Error?.Contains("断开", StringComparison.Ordinal) == true)
            {
                _transport.Disconnect(); // 下一次重试会重连
            }
        }

        return OperationResult<string>.Fail(
            $"命令 '{command}' 失败（重试 {retries} 次）：{lastError}");
    }

    /// <summary>要求回复精确等于 Ok（不区分大小写）。</summary>
    public async Task<OperationResult> RequestOkAsync(
        string command,
        TimeSpan timeout,
        int retries = 1,
        CancellationToken cancellationToken = default)
    {
        OperationResult<string> response = await RequestAsync(
            command, timeout, retries, cancellationToken);
        if (!response.Success)
        {
            return OperationResult.Fail(response.Error ?? "请求失败");
        }

        return string.Equals(response.Value, "Ok", StringComparison.OrdinalIgnoreCase)
            ? OperationResult.Ok()
            : OperationResult.Fail($"控制器返回错误：{response.Value}");
    }
}
