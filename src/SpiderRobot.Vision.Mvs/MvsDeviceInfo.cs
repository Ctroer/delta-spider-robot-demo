namespace SpiderRobot.Vision.Mvs;

public sealed class MvsDeviceInfo
{
    public int Index { get; set; }
    public uint LayerType { get; set; }
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";
    public string Model { get; set; } = "";
    public string Serial { get; set; } = "";

    public override string ToString()
        => $"#{Index} {Kind} {Name} (S/N {Serial})";
}
