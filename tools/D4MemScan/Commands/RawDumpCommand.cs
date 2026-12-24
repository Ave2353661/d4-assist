using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using D4Data.Readers;
using D4Memory.Actors;
using D4Memory.SceneRoute;
using D4MemScan.Scan;
using D4Memory.Safety;
using D4Memory.Scan;

namespace D4MemScan.Commands;

internal static class RawDumpCommand
{
    private static readonly int[] MapOffsets = [0x08, 0x38, 0xD8, 0x108];

    private const int MapHeaderBytes = 0x18;
    private const int NodeBytes = 0x18;
    private const int MaxBuckets = 65536;
    private const int MaxNodesPerMap = 200000;

    public static int Run(string[] args)
    {
        var reader = new ArgReader(args);

        var (store, schema, install) = GameData.Open(reader);

        using (store)
        {
            string exePath = Path.Combine(
                install,
                GameData.MainModuleFileName);

            var (worldSno, worldName) =
                WorldResolver.Resolve(store, schema, install);

            Console.WriteLine($"World: {worldName} -> SNO {worldSno}");

            using var process = ProcessReader.OpenDiabloIv();

            if (!PlayerRecordLocator.TryLocateLive(
                    process,
                    store,
                    schema,
                    exePath,
                    worldSno,
                    out var playerModule,
                    out var player))
            {
                Console.Error.WriteLine("无法定位玩家记录。");
                return 1;
            }

            var (discovered, module) =
                Offsets.DiscoverAny(process, exePath);

            if (discovered is not { Acd: not null } offsets)
            {
                Console.Error.WriteLine("没有找到当前 Build 的 ACD 地址。");
                return 1;
            }

            if (!RActorReader.TryRead(
                    process,
                    module.Base,
                    offsets,
                    out var actors))
            {
                Console.Error.WriteLine("RActor 对象池读取失败。");
                return 1;
            }

            if (!AcdReader.TryOpen(
                    process,
                    module.Base,
                    offsets,
                    out var acds))
            {
                Console.Error.WriteLine("ACD 对象池读取失败。");
                return 1;
            }

            string outputRoot = reader.Get("--out")
                ?? Path.Combine(
                    @"C:\d4-assist\exports",
                    "D4RawMemory_" + DateTime.Now.ToString(
                        "yyyyMMdd_HHmmss",
                        CultureInfo.InvariantCulture));

            outputRoot = Path.GetFullPath(outputRoot);
            Directory.CreateDirectory(outputRoot);

            Console.WriteLine();
            Console.WriteLine($"Build module: 0x{module.Base:X}");
            Console.WriteLine($"Player module: 0x{playerModule.Base:X}");
            Console.WriteLine($"ACD count: {acds.All().Count()}");
            Console.WriteLine($"RActor count: {actors.Count}");
            Console.WriteLine($"Output: {outputRoot}");
            Console.WriteLine();

            RawDumpExporter.ExportAll(
                process,
                acds.All().ToArray(),
                actors,
                offsets.Acd!.Fields.RecordBytes,
                offsets.ActorFields.RecordBytes,
                outputRoot);

            File.WriteAllText(
                Path.Combine(outputRoot, "ScanSummary.txt"),
                string.Join(Environment.NewLine,
                [
                    "Diablo IV raw memory scan",
                    $"Time: {DateTime.Now:O}",
                    $"ModuleBase: 0x{module.Base:X}",
                    $"Build: {offsets}",
                    $"ACD count: {acds.All().Count()}",
                    $"RActor count: {actors.Count}",
                    $"Player position: {player.Position}",
                    $"ACD slot bytes: {offsets.Acd.Fields.RecordBytes}",
                    $"RActor slot bytes: {offsets.ActorFields.RecordBytes}",
                    "Map offsets: " + string.Join(", ", MapOffsets.Select(x => $"0x{x:X}"))
                ]),
                System.Text.Encoding.UTF8);

            Console.WriteLine();
            Console.WriteLine("采集完成。");
            Console.WriteLine($"输出目录：{outputRoot}");

            return 0;
        }
    }

}
