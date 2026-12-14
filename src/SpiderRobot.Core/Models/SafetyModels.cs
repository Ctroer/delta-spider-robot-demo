namespace SpiderRobot.Core.Models;

/// <summary>安全输入。真实项目里这些信号来自安全继电器/PLC/控制器 IO。</summary>
public sealed class SafetyInputs
{
    public bool EmergencyStopPressed { get; set; }
    public bool SafetyDoorOpen { get; set; }
    public bool AirPressureOk { get; set; } = true;
    public bool ControllerHeartbeatOk { get; set; } = true;
    public bool VisionHeartbeatOk { get; set; } = true;
    public bool ServoFault { get; set; }
}

public enum SafetyLevel
{
    Normal = 0,
    Warning = 1,
    Fault = 2,
}

public sealed class SafetyStatus
{
    public SafetyLevel Level { get; set; } = SafetyLevel.Normal;
    public bool CanMotion { get; set; } = true;
    public List<string> Reasons { get; set; } = new();

    public override string ToString()
        => $"{Level}, CanMotion={CanMotion}" +
           (Reasons.Count == 0 ? "" : $", {string.Join("; ", Reasons)}");
}
