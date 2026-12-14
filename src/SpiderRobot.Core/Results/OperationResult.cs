namespace SpiderRobot.Core;

/// <summary>
/// 统一的操作结果。所有服务层方法都返回它，避免到处抛异常。
/// </summary>
public readonly record struct OperationResult(bool Success, string? Error = null)
{
    public static OperationResult Ok() => new(true);
    public static OperationResult Fail(string error) => new(false, error);

    public override string ToString() => Success ? "OK" : $"FAIL: {Error}";
}

public readonly record struct OperationResult<T>(bool Success, T? Value, string? Error = null)
{
    public static OperationResult<T> Ok(T value) => new(true, value);
    public static OperationResult<T> Fail(string error) => new(false, default, error);

    public override string ToString()
        => Success ? $"OK: {Value}" : $"FAIL: {Error}";
}
