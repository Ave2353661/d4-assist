using System.Buffers.Binary;
using System.Diagnostics;
using D4Memory.Actors;
using D4Memory.Safety;
using D4Memory.Scan;
using D4Memory.SceneRoute;
using D4Memory.Ui;

namespace D4MemoryWorkbench;

public sealed class GameMemorySession : BackgroundService
{
    private readonly object _gate = new();
    private ProcessReader? _reader;
    private AcdReader? _acds;
    private GameBuildOffsets? _offsets;
    private AttributeNameTable? _attributeNames;
    private IReadOnlyList<AcdRecord> _acdSnapshot = [];
    private IReadOnlyList<RActorRecord> _actorSnapshot = [];
    private int? _processId;
    private long _moduleBase;
    private string _state = "waiting";
    private string _message = "等待 Diablo IV 进程。";
    private DateTimeOffset? _lastUpdated;
    private string? _executablePath;

    public object Status()
    {
        lock (_gate)
            return new
            {
                state = _state,
                message = _message,
                processId = _processId,
                executablePath = _executablePath,
                moduleBase = _moduleBase == 0 ? null : $"0x{_moduleBase:X}",
                acdCount = _acdSnapshot.Count,
                ractorCount = _actorSnapshot.Count,
                stride = _acds?.Stride,
                lastUpdated = _lastUpdated,
                readOnly = true
            };
    }

    public object AcdList()
    {
        lock (_gate)
        {
            var actorsByAcd = _actorSnapshot
                .Where(a => a.AcdId != RActorRecord.NoAcd)
                .GroupBy(a => a.AcdId)
                .ToDictionary(g => g.Key, g => g.First());
            return _acdSnapshot.Select(a =>
            {
                var foundActor = actorsByAcd.TryGetValue(a.Id, out var actor);
                var hasActor = foundActor && actor.Id == a.RActorId && actor.ActorSno == a.ActorSno;
                return new
                {
                    id = a.Id,
                    ractorId = a.RActorId,
                    actorSno = a.ActorSno,
                    x = a.Position.X,
                    y = a.Position.Y,
                    z = a.Position.Z,
                    slotAddress = $"0x{a.SlotAddress:X}",
                    attributesAddress = $"0x{a.AttributesAddress:X}",
                    hasRActor = hasActor,
                    ractorMismatch = foundActor && !hasActor,
                    ractorPlacement = hasActor ? actor.Placement : (int?)null,
                    ractorWorldId = hasActor ? actor.WorldId : (uint?)null,
                    ractorSceneId = hasActor ? actor.SceneId : (uint?)null
                };
            }).ToArray();
        }
    }

    public object? ReadAttributes(uint acdId)
    {
        lock (_gate)
        {
            if (_reader is null || _acds is null || _attributeNames is null
                || !_acds.TryGet(acdId, out var record))
                return null;
            return AcdAttributeReader.Read(_reader, record.AttributesAddress)
                .Select(x => new
                {
                    id = x.AttributeId,
                    name = _attributeNames.NameOf(x.AttributeId) ?? $"0x{x.AttributeId:X}",
                    parameter = x.Parameter,
                    kind = x.Kind,
                    rawValue = $"0x{x.RawValue:X8}",
                    value = x.FormattedValue,
                    map = x.Map
                }).ToArray();
        }
    }

    public object Monitor(IReadOnlyList<uint> requestedIds, IReadOnlyList<int> offsets)
    {
        lock (_gate)
        {
            if (_reader is null || _acds is null)
                return new { state = _state, sampledAt = DateTimeOffset.Now, rows = Array.Empty<object>() };

            var ids = requestedIds.Count == 0
                ? _acdSnapshot.Take(20).Select(a => a.Id).ToArray()
                : requestedIds.Distinct().Take(20).ToArray();
            var rows = new List<object>();
            foreach (uint id in ids)
            {
                if (!_acds.TryGet(id, out var record)) continue;
                int length = checked((int)_acds.Stride);
                if (length is < 4 or > 4096) continue;
                var bytes = new byte[length];
                if (!_reader.TryRead(record.SlotAddress, bytes, bytes.Length)) continue;
                foreach (int offset in offsets)
                {
                    if (offset < 0 || offset > length - sizeof(uint)) continue;
                    uint raw = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, sizeof(uint)));
                    rows.Add(new
                    {
                        acdId = id,
                        offset = $"0x{offset:X3}",
                        hex = raw.ToString("X8"),
                        uint32 = raw,
                        int32 = unchecked((int)raw),
                        float32 = BitConverter.UInt32BitsToSingle(raw)
                    });
                }
            }
            return new { state = _state, sampledAt = DateTimeOffset.Now, rows };
        }
    }

    public object? ReadRaw(uint acdId)
    {
        lock (_gate)
        {
            if (_reader is null || _acds is null || !_acds.TryGet(acdId, out var record))
                return null;

            var length = checked((int)_acds.Stride);
            if (length is < 1 or > 4096) return null;
            var bytes = new byte[length];
            if (!_reader.TryRead(record.SlotAddress, bytes, bytes.Length)) return null;
            var words = Enumerable.Range(0, (bytes.Length + 3) / 4).Select(i =>
            {
                int offset = i * 4;
                int count = Math.Min(4, bytes.Length - offset);
                return new
                {
                    offset = $"0x{offset:X3}",
                    hex = Convert.ToHexString(bytes.AsSpan(offset, count)),
                    value = count == 4
                        ? BitConverter.ToUInt32(bytes, offset).ToString("X8")
                        : null
                };
            }).ToArray();
            return new
            {
                id = record.Id,
                slotAddress = $"0x{record.SlotAddress:X}",
                stride = length,
                hex = Convert.ToHexString(bytes),
                words
            };
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { RefreshSession(); }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    _state = "error";
                    _message = ex.Message;
                    _lastUpdated = DateTimeOffset.Now;
                }
            }
            await Task.Delay(1000, stoppingToken);
        }
    }

    private void RefreshSession()
    {
        var processes = Process.GetProcessesByName("Diablo IV");
        Process? selected = processes.OrderBy(p => p.Id).FirstOrDefault();
        foreach (var p in processes)
            if (!ReferenceEquals(p, selected)) p.Dispose();

        if (selected is null)
        {
            Reset("waiting", "未发现 Diablo IV 进程。");
            return;
        }

        using (selected)
        {
            if (_processId != selected.Id || _reader is null)
            {
                Detach();
                lock (_gate)
                {
                    _state = "discovering";
                    _message = "已发现游戏进程，正在定位模块并发现当前版本的内存结构。";
                    _processId = selected.Id;
                    try { _executablePath = selected.MainModule?.FileName; }
                    catch { _executablePath = null; }
                }
                if (string.IsNullOrWhiteSpace(_executablePath))
                    throw new InvalidOperationException("无法读取 Diablo IV.exe 路径，不能安全地校验主模块。");

                var reader = ProcessReader.Open(selected.Id);
                try
                {
                    var imageRegions = reader.ImageRegions();
                    var modules = ModuleLocator.LocateAll(imageRegions, reader, _executablePath);
                    if (modules.Count == 0)
                        throw new InvalidOperationException("未能通过磁盘 PE 头与进程映像匹配主模块。");

                    GameBuildOffsets? foundOffsets = null;
                    MainModule foundModule = default;
                    string discoveryReport = "";
                    foreach (var module in modules)
                    {
                        var candidate = BuildOffsetsDiscovery.Discover(
                            reader,
                            imageRegions,
                            new ModuleRange(module.Base, module.SizeOfImage),
                            out var report,
                            search: true);
                        discoveryReport = report;
                        if (candidate?.Acd is not null
                            && AcdReader.TryOpen(reader, module.Base, candidate, out var candidateAcds))
                        {
                            foundOffsets = candidate;
                            foundModule = module;
                            _acds = candidateAcds;
                            break;
                        }
                    }

                    if (foundOffsets is null || _acds is null)
                        throw new InvalidOperationException("当前进程中未能建立 ACD 对象池读取路线。" + discoveryReport);

                    _reader = reader;
                    _offsets = foundOffsets;
                    _moduleBase = foundModule.Base;
                    _attributeNames = new AttributeNameTable(reader, foundModule.Base, foundOffsets.Acd!);
                    lock (_gate)
                    {
                        _state = "connected";
                        _message = "已建立只读 ACD 读取路线。";
                    }
                }
                catch
                {
                    reader.Dispose();
                    throw;
                }
            }

            lock (_gate)
            {
                if (_reader is null || _acds is null || _offsets is null) return;
                _acds.Refresh();
                _acdSnapshot = _acds.All().ToArray();
                _actorSnapshot = RActorReader.TryRead(_reader, _moduleBase, _offsets, out var actors)
                    ? actors
                    : [];
                _state = "connected";
                _message = "ACD 对象池读取正常；原始记录按当前池步长读取。";
                _lastUpdated = DateTimeOffset.Now;
            }
        }
    }

    private void Reset(string state, string message)
    {
        Detach();
        lock (_gate)
        {
            _state = state;
            _message = message;
            _processId = null;
            _executablePath = null;
            _acdSnapshot = [];
            _actorSnapshot = [];
            _lastUpdated = DateTimeOffset.Now;
        }
    }

    private void Detach()
    {
        lock (_gate)
        {
            _reader?.Dispose();
            _reader = null;
            _acds = null;
            _offsets = null;
            _attributeNames = null;
            _moduleBase = 0;
            _acdSnapshot = [];
            _actorSnapshot = [];
        }
    }

    public override void Dispose()
    {
        Detach();
        base.Dispose();
    }
}
