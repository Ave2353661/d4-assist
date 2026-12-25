using System.Diagnostics;
using System.Globalization;
using System.Net;
using D4MemoryWorkbench;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
builder.Services.AddSingleton<GameMemorySession>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<GameMemorySession>());

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/status", (GameMemorySession session) =>
{
    var processes = Process.GetProcessesByName("Diablo IV");
    var found = new List<object>();
    foreach (var process in processes)
    {
        try
        {
            string? path = null;
            DateTimeOffset? started = null;
            try { path = process.MainModule?.FileName; } catch { }
            try { started = process.StartTime; } catch { }
            found.Add(new
            {
                processId = process.Id,
                processName = process.ProcessName,
                executablePath = path,
                startTime = started
            });
        }
        catch { }
        finally { process.Dispose(); }
    }

    var memory = session.Status();
    return Results.Ok(new
    {
        checkedAt = DateTimeOffset.Now,
        game = new
        {
            detected = found.Count > 0,
            processCount = found.Count,
            processes = found
        },
        memoryEngine = memory,
        safety = new
        {
            host = "127.0.0.1",
            readOnly = true,
            writesToGameMemory = false
        }
    });
});

app.MapGet("/api/acds", (GameMemorySession session) => Results.Ok(session.AcdList()));
app.MapGet("/api/acds/{id}/attributes", (string id, GameMemorySession session) =>
{
    if (!uint.TryParse(id.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? id[2..] : id,
            NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var acdId))
        return Results.BadRequest(new { message = "ACD ID must be hexadecimal." });
    var attributes = session.ReadAttributes(acdId);
    return attributes is null ? Results.NotFound(new { message = "ACD attributes are not currently readable." }) : Results.Ok(attributes);
});
app.MapGet("/api/acds/{id}/raw", (string id, GameMemorySession session) =>
{
    if (!uint.TryParse(id.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? id[2..] : id,
            NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var acdId))
        return Results.BadRequest(new { message = "ACD ID must be hexadecimal." });
    var raw = session.ReadRaw(acdId);
    return raw is null ? Results.NotFound(new { message = "ACD is not currently readable." }) : Results.Ok(raw);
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
