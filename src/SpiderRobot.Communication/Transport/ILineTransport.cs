using SpiderRobot.Core;

namespace SpiderRobot.Communication.Transport;

/// <summary>
/// 一行一条消息的传输层。控制器/PLC/脚本设备很多都用这种简单协议：
///   上位机: G01 X10 Y20\n
///   控制器: Ok\n
/// </summary>
public interface ILineTransport : IDisposable
{
    bool IsConnected { get; }
    Task<OperationResult> ConnectAsync(CancellationToken cancellationToken = default);
    Task<OperationResult> SendLineAsync(string line, CancellationToken cancellationToken = default);
    Task<OperationResult<string>> ReadLineAsync(
        TimeSpan timeout, CancellationToken cancellationToken = default);
    void Disconnect();
}
