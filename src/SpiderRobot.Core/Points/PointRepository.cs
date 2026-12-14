using System.Text.Json;
using SpiderRobot.Core.Models;

namespace SpiderRobot.Core.Points;

/// <summary>
/// 点位仓库：JSON 文件持久化。示教点位、视觉点位、托盘生成点位都存这里。
/// 生产环境可以换成数据库，但接口保持不变。
/// </summary>
public sealed class PointRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly object _gate = new();
    private readonly Dictionary<string, RobotPoint> _points =
        new(StringComparer.OrdinalIgnoreCase);

    public PointRepository(string filePath)
    {
        FilePath = filePath;
    }

    public string FilePath { get; }

    public IReadOnlyList<RobotPoint> All
    {
        get
        {
            lock (_gate)
            {
                return _points.Values
                    .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
        }
    }

    public OperationResult Load()
    {
        lock (_gate)
        {
            if (!File.Exists(FilePath))
            {
                return OperationResult.Ok(); // 第一次运行没有文件是正常的
            }

            try
            {
                string json = File.ReadAllText(FilePath);
                List<RobotPoint>? list = JsonSerializer.Deserialize<List<RobotPoint>>(json, JsonOptions);
                _points.Clear();
                foreach (RobotPoint point in list ?? new List<RobotPoint>())
                {
                    if (!string.IsNullOrWhiteSpace(point.Name))
                    {
                        _points[point.Name] = point;
                    }
                }
                return OperationResult.Ok();
            }
            catch (Exception ex)
            {
                return OperationResult.Fail($"读取点位文件失败：{ex.Message}");
            }
        }
    }

    public OperationResult Save()
    {
        lock (_gate)
        {
            try
            {
                string? directory = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                string json = JsonSerializer.Serialize(
                    _points.Values.OrderBy(p => p.Name).ToList(), JsonOptions);
                File.WriteAllText(FilePath, json);
                return OperationResult.Ok();
            }
            catch (Exception ex)
            {
                return OperationResult.Fail($"保存点位文件失败：{ex.Message}");
            }
        }
    }

    public OperationResult Upsert(RobotPoint point)
    {
        if (string.IsNullOrWhiteSpace(point.Name))
        {
            return OperationResult.Fail("点位必须有名字。");
        }

        lock (_gate)
        {
            _points[point.Name] = point;
        }
        return OperationResult.Ok();
    }

    public bool TryGet(string name, out RobotPoint? point)
    {
        lock (_gate)
        {
            return _points.TryGetValue(name, out point);
        }
    }

    public OperationResult Remove(string name)
    {
        lock (_gate)
        {
            return _points.Remove(name)
                ? OperationResult.Ok()
                : OperationResult.Fail($"点位 '{name}' 不存在。");
        }
    }
}
