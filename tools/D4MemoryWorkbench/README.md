# ACD Memory Workbench

独立本地浏览器工作台，基于 Ave 仓库中的 `ACD-Memory-Explorer-v3.html`。不集成到 Nephaleme-Sight；后续待数据模型稳定后再讨论共享数据层。

## 当前已接入

- ASP.NET Core 本地 Web Host，自动选择回环地址的空闲端口并打开默认浏览器。
- 仅绑定 `127.0.0.1`，不对局域网开放。
- 后台检测 Diablo IV 进程，使用 D4Memory 的只读 `ProcessReader`。
- 使用 `ModuleLocator` 对照磁盘 PE 头定位进程中的主模块映像。
- 使用 `BuildOffsetsDiscovery` 按当前进程内存结构发现游戏对象与 ACD 容器，不把旧版本 RVA 当作当前版本地址。
- 接入 `AcdReader` / `RActorReader`，显示当前可读取的 ACD 对象、RActor 关联、坐标与属性容器。
- 选中 ACD 后读取其对象池槽位完整原始字节，提供 DWORD HEX 视图；属性按需读取，展示属性 ID、名称、参数、原始值、格式化值和 Map 索引。\n- 实时字段监控支持最多 20 个 ACD 对象、50 个偏移同时采样，按 500 ms 轮询；每个 DWORD 同时显示 HEX、UInt32、Int32、Float32 视图，并记录变化事件。监控历史可导出为 JSON。
- 原版 `ACD-Memory-Explorer-v3.html` 保留为 `wwwroot/explorer.html`，通过工作台导航访问。
- 内存发现或读取失败时显示具体状态，不使用演示样本冒充实时数据。

## 启动

在 Windows / PowerShell 7 中：

```powershell
Set-Location "C:\NephalemDev\repos\d4-assist"
dotnet run --project ".\tools\D4MemoryWorkbench\D4MemoryWorkbench.csproj"
```

应用启动后会自动打开浏览器。按 Ctrl+C 退出。

## API

- `GET /api/health`：本地服务健康状态。
- `GET /api/status`：游戏进程、模块发现和 ACD/RActor 读取状态。
- `GET /api/acds`：当前 ACD 对象快照。\n- `GET /api/acds/{hex-id}/attributes`：按需读取所选 ACD 的属性容器。
- `GET /api/acds/{hex-id}/attributes`：按需读取指定 ACD 的属性容器。\n- `GET /api/acds/{hex-id}/raw`：指定 ACD 的原始槽位字节和 DWORD 分组。\n- `GET /api/monitor?ids=...&offsets=...`：按十六进制 ID 与偏移采样字段；省略 IDs 时取当前前 20 个 ACD。

## 安全与数据原则

- 服务仅监听本机回环地址。
- `ProcessReader` 只请求查询与读取权限；不写入游戏内存、不注入进程、不启用调试特权。
- 原始 HEX 是原始证据，永远不被类型转换覆盖。
- UInt32 / Int32 / Float32 / 指针等是解释视图，不自动等于字段语义。
- 未验证字段保持未知或待验证。
- 当前对象列表与字段监控均为只读轮询快照；监控事件和最近 200 轮采样可在浏览器端导出。尚未实现自动持久化和实验项目管理。

## 后续工作

1. 增加用户可配置的字段筛选与多 ACD 同时监控。
2. 将变化事件、时间轴和快照保存为独立实验文件。
3. 为字段解释增加明确的证据等级、来源与验证记录。
4. 完成当前分支 CI 构建及 Windows 本机游戏进程联调。
