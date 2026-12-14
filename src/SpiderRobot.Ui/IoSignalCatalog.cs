namespace SpiderRobot.Ui;

/// <summary>一个 IO 信号：端口号（占位，-1 表示未配置）+ 名称 + 是否安全信号。</summary>
internal sealed record IoSignal(string Port, string Name, bool IsSafety = false);

/// <summary>
/// IO 信号清单，参考《Delta 柔性上料设备使用说明书》V5.0 第四章，
/// 端口号是说明书默认值，正式点位表确认后替换。
/// </summary>
internal static class IoSignalCatalog
{
    /// <summary>安全输入：联动 SafetyMonitor（急停/安全门/气压/心跳/伺服故障）。</summary>
    public static readonly IoSignal[] SafetyInputs =
    {
        new("4", "急停", true),
        new("-1", "安全门", true),
        new("-1", "气压正常", true),
        new("-1", "控制器心跳", true),
        new("-1", "视觉心跳", true),
        new("-1", "伺服故障", true),
    };

    public static readonly IoSignal[] Inputs =
    {
        new("5", "启动"),
        new("7", "停止"),
        new("6", "复位"),
        new("-8", "真空检测"),
        new("-5", "缺料检测"),
        new("3", "旋转轴原点"),
        new("0", "轴1原点"),
        new("1", "轴2原点"),
        new("2", "轴3原点"),
        new("24", "驱动器报警"),
        new("-1", "安全光栅信号"),
        new("-1", "清除报警"),
        new("-1", "允许放料1"),
        new("-1", "允许放料2"),
        new("-1", "允许放料3"),
        new("-1", "允许放料4"),
        new("-1", "允许取料"),
        new("-1", "皮带到达"),
        new("-1", "夹紧信号"),
        new("-1", "IO切换编码1"),
        new("-1", "IO切换编码2"),
        new("-1", "IO切换编码3"),
        new("-1", "IO切换编码4"),
        new("-1", "送料轴取料完成"),
        new("-1", "送料轴原点"),
        new("-1", "送料轴正限位"),
        new("-1", "送料轴负限位"),
        new("-1", "下料完成"),
        new("-1", "新盘就绪"),
        new("-1", "料盘到位"),
        new("-1", "白板有料"),
        new("-1", "上相机触发"),
        new("-1", "下相机触发"),
    };

    public static readonly IoSignal[] Outputs =
    {
        new("10", "红灯"),
        new("8", "黄灯"),
        new("9", "绿灯"),
        new("11", "蜂鸣器"),
        new("-1", "安全输出"),
        new("-2", "放料就绪"),
        new("-1", "回原完成"),
        new("-1", "设备报警"),
        new("-1", "心跳"),
        new("-1", "启动输出信号"),
        new("-2", "完成信号1"),
        new("-2", "完成信号2"),
        new("-2", "完成信号3"),
        new("-2", "完成信号4"),
        new("-1", "皮带移动"),
        new("-1", "放料到位"),
        new("-1", "模板切换完成"),
        new("-1", "送料轴到位"),
        new("-1", "请求下料"),
        new("-1", "放料完成"),
        new("-1", "上相机光源"),
        new("-1", "下相机光源"),
        new("-1", "真空阀"),
        new("-1", "吹气阀"),
    };
}
