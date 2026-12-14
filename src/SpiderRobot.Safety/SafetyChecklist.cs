using System.Text.Json;
using SpiderRobot.Core;

namespace SpiderRobot.Safety;

public sealed class SafetyChecklistItem
{
    public string Id { get; set; } = "";
    public string Category { get; set; } = "";
    public string Description { get; set; } = "";
    public bool Required { get; set; } = true;
    public bool Passed { get; set; }
    public string Evidence { get; set; } = "";
}

/// <summary>
/// 安全验证清单骨架，参考 ISO 10218-2 Annex G / ISO 12100 / ISO 13849-1 /
/// ISO 13850 / ISO/TS 15066 的常见验证项。
///
/// 注意：这是工程自检清单，不是认证报告；正式验收必须由有资质的安全人员
/// 按整机风险评估执行，并进行急停、停止距离、力/压力等实测。
/// </summary>
public sealed class SafetyChecklist
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public List<SafetyChecklistItem> Items { get; set; } = CreateDefaultItems();

    public static List<SafetyChecklistItem> CreateDefaultItems() => new()
    {
        Item("RA-01", "风险评估", "按 ISO 12100 完成整机风险评估，识别夹点、碰撞、飞出物、电气等危险。"),
        Item("ES-01", "急停", "每个操作位置都能触发急停；按 ISO 13850 / IEC 60204-1 验证。"),
        Item("ES-02", "急停复位", "急停复位后不得自动重启，必须人工确认。"),
        Item("SR-01", "安全控制系统", "安全相关控制回路达到风险评估要求的 PLr（常见 PLd Cat 3 / SIL 2）。"),
        Item("SG-01", "防护装置", "安全门/围栏/光幕符合 ISO 13857 / ISO 14120 / ISO 13855 / ISO 14119。"),
        Item("LM-01", "运动限制", "软/硬限位、机械止挡、工作空间限制已配置并验证。"),
        Item("LM-02", "停止距离", "测量急停/安全门触发后的停止距离和超程，确认安全距离足够。"),
        Item("TP-01", "示教器", "示教器使能装置（三档开关）和急停功能正常。"),
        Item("RS-01", "重启/联锁", "安全门关闭后不能自动运动，需人工复位/启动。"),
        Item("CO-01", "协作模式", "如涉及协作操作，按 ISO/TS 15066 验证力和压力限制（本项目通常不涉及）。"),
        Item("FT-01", "功能测试", "逐项触发安全功能，记录结果和测试日期。"),
        Item("SW-01", "软件联锁", "上位机安全监控只作为辅助，不得替代硬线安全回路。"),
        Item("SW-02", "失效安全", "通讯中断、视觉超时、控制器心跳丢失时进入受控停止。"),
        Item("OP-01", "操作培训", "操作员/维护人员完成安全培训并有记录。"),
        Item("OP-02", "LOTO", "锁定挂牌/能量隔离程序已建立。"),
        Item("FAT-01", "验收", "FAT/SAT 安全验收签字，问题闭环。"),
    };

    public bool IsComplete()
        => Items.Where(i => i.Required).All(i => i.Passed);

    public OperationResult Validate()
    {
        var missing = Items
            .Where(i => i.Required && !i.Passed)
            .Select(i => $"{i.Id} {i.Category}")
            .ToList();

        return missing.Count == 0
            ? OperationResult.Ok()
            : OperationResult.Fail("安全验证未完成：" + string.Join("；", missing));
    }

    public OperationResult Save(string path)
    {
        try
        {
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
            File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
            return OperationResult.Ok();
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"保存安全清单失败：{ex.Message}");
        }
    }

    public OperationResult Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return OperationResult.Fail($"安全清单不存在：{path}");
            }
            SafetyChecklist? loaded = JsonSerializer.Deserialize<SafetyChecklist>(
                File.ReadAllText(path), JsonOptions);
            if (loaded == null)
            {
                return OperationResult.Fail("安全清单内容无效。");
            }
            Items = loaded.Items;
            return OperationResult.Ok();
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"读取安全清单失败：{ex.Message}");
        }
    }

    private static SafetyChecklistItem Item(
        string id, string category, string description)
        => new()
        {
            Id = id,
            Category = category,
            Description = description,
        };
}
