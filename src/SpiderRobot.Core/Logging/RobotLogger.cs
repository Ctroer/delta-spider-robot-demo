namespace SpiderRobot.Core.Logging;

public interface IRobotLogger
{
    IReadOnlyList<string> Recent { get; }
    void Info(string message);
    void Warn(string message);
    void Error(string message);
}

/// <summary>控制台 + 内存日志，离线测试和 Host 都能用。</summary>
public sealed class RobotLogger : IRobotLogger
{
    private readonly object _gate = new();
    private readonly List<string> _entries = new();
    private readonly bool _echoToConsole;

    public RobotLogger(bool echoToConsole = true)
    {
        _echoToConsole = echoToConsole;
    }

    public IReadOnlyList<string> Recent
    {
        get
        {
            lock (_gate)
            {
                return _entries.ToList();
            }
        }
    }

    public void Info(string message) => Add("INFO", message);
    public void Warn(string message) => Add("WARN", message);
    public void Error(string message) => Add("ERROR", message);

    private void Add(string level, string message)
    {
        string line = $"{DateTimeOffset.Now:HH:mm:ss.fff} [{level}] {message}";
        lock (_gate)
        {
            _entries.Add(line);
            if (_entries.Count > 5000)
            {
                _entries.RemoveRange(0, _entries.Count - 5000);
            }
        }
        if (_echoToConsole)
        {
            Console.WriteLine(line);
        }
    }
}
