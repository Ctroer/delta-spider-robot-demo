using SpiderRobot.Application;
using SpiderRobot.Core;

Console.OutputEncoding = System.Text.Encoding.UTF8;

Console.WriteLine("SpiderRobot 上位机骨架（离线 Mock）");
Console.WriteLine("====================================");

var workcell = new OfflineWorkcell(echoToConsole: true);
OperationResult init = workcell.Initialize();
if (!init.Success)
{
    Console.WriteLine($"初始化失败：{init.Error}");
    return 1;
}

OperationResult demo = await workcell.RunDemoAsync();
if (!demo.Success)
{
    Console.WriteLine($"演示失败：{demo.Error}");
    return 1;
}

Console.WriteLine();
Console.WriteLine("DEMO PASS");
return 0;
