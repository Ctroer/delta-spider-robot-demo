using System.Net.Sockets;
using System.Text;
using SpiderRobot.Core;

namespace SpiderRobot.Communication.Transport;

/// <summary>
/// 以太网 TCP 行传输。对应正运动控制器的 ZAux_OpenEth 之外的“裸 TCP”场景，
/// 也适用于 Delta-X 这种 G 代码文本协议。
/// </summary>
public sealed class TcpLineTransport : ILineTransport
{
    private readonly string _host;
    private readonly int _port;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private TcpClient? _client;
    private StreamReader? _reader;
    private StreamWriter? _writer;

    public TcpLineTransport(string host, int port)
    {
        _host = host;
        _port = port;
    }

    public bool IsConnected => _client?.Connected == true;

    public async Task<OperationResult> ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (IsConnected)
        {
            return OperationResult.Ok();
        }

        try
        {
            Disconnect();
            var client = new TcpClient
            {
                NoDelay = true,
            };
            await client.ConnectAsync(_host, _port, cancellationToken);
            NetworkStream stream = client.GetStream();
            _client = client;
            _reader = new StreamReader(stream, Encoding.UTF8, false, 4096, leaveOpen: true);
            _writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen: true)
            {
                AutoFlush = true,
                NewLine = "\n",
            };
            return OperationResult.Ok();
        }
        catch (Exception ex)
        {
            Disconnect();
            return OperationResult.Fail($"TCP 连接 {_host}:{_port} 失败：{ex.Message}");
        }
    }

    public async Task<OperationResult> SendLineAsync(
        string line, CancellationToken cancellationToken = default)
    {
        if (_writer == null)
        {
            return OperationResult.Fail("TCP 未连接。");
        }

        await _sendLock.WaitAsync(cancellationToken);
        try
        {
            await _writer.WriteLineAsync(line.AsMemory(), cancellationToken);
            return OperationResult.Ok();
        }
        catch (Exception ex)
        {
            Disconnect();
            return OperationResult.Fail($"发送失败：{ex.Message}");
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async Task<OperationResult<string>> ReadLineAsync(
        TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        StreamReader? reader = _reader;
        if (reader == null)
        {
            return OperationResult<string>.Fail("TCP 未连接。");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            string? line = await reader.ReadLineAsync(timeoutCts.Token);
            if (line == null)
            {
                Disconnect();
                return OperationResult<string>.Fail("连接被对方关闭。");
            }
            return OperationResult<string>.Ok(line);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return OperationResult<string>.Fail($"等待回复超时（{timeout.TotalMilliseconds:F0} ms）。");
        }
        catch (Exception ex)
        {
            Disconnect();
            return OperationResult<string>.Fail($"读取失败：{ex.Message}");
        }
    }

    public void Disconnect()
    {
        try { _writer?.Dispose(); } catch { /* ignore */ }
        try { _reader?.Dispose(); } catch { /* ignore */ }
        try { _client?.Dispose(); } catch { /* ignore */ }
        _writer = null;
        _reader = null;
        _client = null;
    }

    public void Dispose()
    {
        Disconnect();
        _sendLock.Dispose();
    }
}
