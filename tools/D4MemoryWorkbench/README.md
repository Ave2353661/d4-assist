# ACD Memory Workbench

独立本地浏览器工作台，基于 Ave 仓库中的 `ACD-Memory-Explorer-v3.html`。不集成到 Nephaleme-Sight；后续待数据模型稳定后再讨论共享数据层。

## 当前阶段

- ASP.NET Core 本地 Web Host。
- 自动选择本机回环地址的空闲端口并打开默认浏览器。
- 仅绑定 `127.0.0.1`，不对局域网开放。
- 每 3 秒检测 Diablo IV 进程状态。
- 原版 680B Explorer 原样保留为 `wwwroot/explorer.html`，通过工作台导航访问。
- 当前尚未连接 ACD/RActor 对象池；界面明确显示“适配开发中”，不会把样本数据伪装成实时数据。

## 启动

在 Windows / PowerShell 7 中：

```powershell
Set-Location "C:\NephalemDev\repos\d4-assist"
dotnet run --project ".\tools\D4MemoryWorkbench\D4MemoryWorkbench.csproj"
```

应用启动后会自动打开浏览器。按 Ctrl+C 退出。

## 下一阶段

1. 复用 D4Memory 的只读 ProcessReader。
2. 接入 D4MemScan 当前 Build 的模块定位与偏移发现流程（不复制第二套实现）。
3. 接入 AcdReader / RActorReader，展示对象池快照与关联信息。
4. 对选中 ACD 读取完整原始槽位字节，保留 HEX 并提供可切换解释。
5. 再增加多对象监控、变化事件、快照和实验记录。

## 数据原则

- 原始 HEX 是原始证据，永远不被类型转换覆盖。
- UInt32 / Int32 / Float32 / 指针等是解释视图，不自动等于字段语义。
- 未验证字段保持未知或待验证。
- 游戏进程读取只读，不写入游戏内存。
