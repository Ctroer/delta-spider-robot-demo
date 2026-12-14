namespace SpiderRobot.Ui;

/// <summary>
/// 当前登录用户。演示用：管理员默认密码 1234（与参考说明书一致）。
/// 真实项目应改成账号表/哈希/权限矩阵，不要把密码写死在代码里。
/// </summary>
public sealed class UserSession
{
    public string UserName { get; set; } = "操作员";
    public bool IsAdmin { get; set; }

    public override string ToString()
        => IsAdmin ? $"{UserName}（管理员）" : UserName;
}
