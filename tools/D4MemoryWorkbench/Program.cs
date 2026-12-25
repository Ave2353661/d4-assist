using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/status", () =>
{
    var processes = Process.GetProcessesByName("Diablo IV");
    var found = new List<object>();
    foreach (var process in processes)
    {
        try
        {
            string? path = null;
            DateTimeOffset? started = null;
            try { path = process.MainModule?.FileName; } catch { /* Access can be denied; keep process visible. */ }
            try { started = process.StartTime; } catch { /* Process may exit while being inspected. */ }
            found.Add(new
            {
                processId = process.Id,
                processName = process.ProcessName,
                executablePath = path,
                startTime = started
            });
        }
        catch { /* Ignore a process that exited during enumeration. */ }
        finally { process.Dispose(); }
    }

    return Results.Ok(new
    {
        checkedAt = DateTimeOffset.Now,
        game = new
        {
            detected = found.Count > 0,
            processCount = found.Count,
            processes = found
        },
        memoryEngine = new
        {
            state = "not-connected",
            message = "进程检测已接通；ACD 实时读取适配器正在开发中。当前不会把演示数据伪装成实时数据。"
        },
        safety = new
        {
            host = "127.0.0.1",
            readOnly = true,
            writesToGameMemory = false
        }
    });
});

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));

await app.StartAsync();
var server = app.Services.GetRequiredService<IServer>();
var addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses;
var url = addresses?.SingleOrDefault() ?? "http://127.0.0.1";
Console.WriteLine();
Console.WriteLine("ACD Memory Workbench");
Console.WriteLine($"本地地址：{url}");
Console.WriteLine("仅监听 127.0.0.1；按 Ctrl+C 退出。");
try
{
    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
}
catch (Exception ex)
{
    Console.WriteLine($"无法自动打开浏览器，请手动访问：{url} ({ex.Message})");
}
await app.WaitForShutdownAsync();
