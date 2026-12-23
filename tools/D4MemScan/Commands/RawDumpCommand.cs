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

            ExportAcd(process, acds, offsets, outputRoot);
            ExportRActors(process, actors, offsets, outputRoot);
            ExportMaps(process, acds, outputRoot);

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

    private static void ExportAcd(
        IMemoryReader process,
        AcdReader acds,
        GameBuildOffsets offsets,
        string directory)
    {
        using var writer = NewCsv(
            directory,
            "ACD.csv",
            "ACD_ID,RActor_ID,Actor_SNO,SlotAddress,AttributesAddress," +
            "PositionX,PositionY,PositionZ,RawRead,RawSlotHex");

        int count = 0;
        int rawFailures = 0;

        foreach (var acd in acds.All())
        {
            int length = offsets.Acd!.Fields.RecordBytes;
            var raw = new byte[length];

            bool ok = process.TryRead(
                acd.SlotAddress,
                raw,
                raw.Length);

            if (!ok)
                rawFailures++;

            WriteRow(writer,
                Hex(acd.Id),
                Hex(acd.RActorId),
                acd.ActorSno.ToString(CultureInfo.InvariantCulture),
                HexAddress(acd.SlotAddress),
                HexAddress(acd.AttributesAddress),
                F(acd.Position.X),
                F(acd.Position.Y),
                F(acd.Position.Z),
                ok.ToString(),
                ok ? Convert.ToHexString(raw) : "");

            count++;
        }

        Console.WriteLine($"ACD.csv: {count} rows, raw failures: {rawFailures}");
    }

    private static void ExportRActors(
        IMemoryReader process,
        IReadOnlyList<RActorRecord> actors,
        GameBuildOffsets offsets,
        string directory)
    {
        using var writer = NewCsv(
            directory,
            "RActor.csv",
            "RActor_ID,ACD_ID,Actor_SNO,SlotAddress," +
            "PositionX,PositionY,PositionZ," +
            "RotationX,RotationY,RotationZ,RotationW," +
            "World_ID,Scene_ID,Placement,PreviousState," +
            "IsPlaced,RawRead,RawSlotHex");

        int rawFailures = 0;

        foreach (var actor in actors)
        {
            int length = offsets.ActorFields.RecordBytes;
            var raw = new byte[length];

            bool ok = process.TryRead(
                actor.SlotAddress,
                raw,
                raw.Length);

            if (!ok)
                rawFailures++;

            WriteRow(writer,
                Hex(actor.Id),
                Hex(actor.AcdId),
                actor.ActorSno.ToString(CultureInfo.InvariantCulture),
                HexAddress(actor.SlotAddress),
                F(actor.Position.X),
                F(actor.Position.Y),
                F(actor.Position.Z),
                F(actor.Rotation.X),
                F(actor.Rotation.Y),
                F(actor.Rotation.Z),
                F(actor.Rotation.W),
                Hex(actor.WorldId),
                Hex(actor.SceneId),
                actor.Placement.ToString(CultureInfo.InvariantCulture),
                Hex(actor.PreviousState),
                actor.IsPlaced.ToString(),
                ok.ToString(),
                ok ? Convert.ToHexString(raw) : "");
        }

        Console.WriteLine(
            $"RActor.csv: {actors.Count} rows, raw failures: {rawFailures}");
    }

    private static void ExportMaps(
        IMemoryReader process,
        AcdReader acds,
        string directory)
    {
        using var mapWriter = NewCsv(
            directory,
            "AttributeMaps.csv",
            "ACD_ID,Map,ContainerAddress,HeaderAddress," +
            "HeaderRead,BucketCount,BucketAddress,EntryCount," +
            "HeaderRawHex,BucketArrayRead,TraversedNodes,TraversalStatus");

        using var bucketWriter = NewCsv(
            directory,
            "BucketLinks.csv",
            "ACD_ID,Map,BucketIndex,LinkAddress,NodeAddress,ReadStatus");

        using var nodeWriter = NewCsv(
            directory,
            "AttributeNodes.csv",
            "ACD_ID,Map,BucketIndex,NodeAddress,LinkAddress," +
            "AttributeID,Parameter,NextLink,Kind,RawValue," +
            "NodeRead,NodeRawHex,TraversalStatus");

        foreach (var acd in acds.All())
        {
            for (int mapIndex = 0; mapIndex < MapOffsets.Length; mapIndex++)
            {
                ExportOneMap(
                    process,
                    acd,
                    mapIndex,
                    MapOffsets[mapIndex],
                    mapWriter,
                    bucketWriter,
                    nodeWriter);
            }
        }

        Console.WriteLine("AttributeMaps.csv 已写入。");
        Console.WriteLine("BucketLinks.csv 已写入。");
        Console.WriteLine("AttributeNodes.csv 已写入。");
    }

    private static void ExportOneMap(
        IMemoryReader process,
        AcdRecord acd,
        int mapIndex,
        int mapOffset,
        StreamWriter mapWriter,
        StreamWriter bucketWriter,
        StreamWriter nodeWriter)
    {
        long headerAddress = acd.AttributesAddress + mapOffset;

        var header = new byte[MapHeaderBytes];

        bool headerOk =
            IsAddress(acd.AttributesAddress) &&
            process.TryRead(headerAddress, header, header.Length);

        if (!headerOk)
        {
            WriteRow(mapWriter,
                Hex(acd.Id), mapIndex.ToString(),
                HexAddress(acd.AttributesAddress),
                HexAddress(headerAddress),
                "false", "", "", "", "", "false", "0",
                "HEADER_UNREADABLE");

            return;
        }

        long bucketCount =
            BinaryPrimitives.ReadInt64LittleEndian(header);

        long bucketAddress =
            BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(8));

        long entryCount =
            BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(16));

        if (bucketCount < 0 ||
            bucketCount > MaxBuckets ||
            entryCount < 0 ||
            entryCount > 1000000)
        {
            WriteRow(mapWriter,
                Hex(acd.Id), mapIndex.ToString(),
                HexAddress(acd.AttributesAddress),
                HexAddress(headerAddress),
                "true",
                bucketCount.ToString(),
                HexAddress(bucketAddress),
                entryCount.ToString(),
                Convert.ToHexString(header),
                "false",
                "0",
                "INVALID_HEADER_VALUES");

            return;
        }

        if (bucketCount == 0)
        {
            WriteRow(mapWriter,
                Hex(acd.Id), mapIndex.ToString(),
                HexAddress(acd.AttributesAddress),
                HexAddress(headerAddress),
                "true", "0",
                HexAddress(bucketAddress),
                entryCount.ToString(),
                Convert.ToHexString(header),
                "true", "0", "EMPTY");

            return;
        }

        int bucketBytesLength = checked((int)(bucketCount * 8));
        var bucketBytes = new byte[bucketBytesLength];

        bool bulkRead =
            IsAddress(bucketAddress) &&
            process.TryRead(
                bucketAddress,
                bucketBytes,
                bucketBytes.Length);

        int traversed = 0;
        string traversalStatus = "OK";

        var visited = new HashSet<long>();

        for (int bucketIndex = 0;
             bucketIndex < bucketCount;
             bucketIndex++)
        {
            long linkAddress = bucketAddress + bucketIndex * 8L;
            long link = 0;

            bool bucketRead;

            if (bulkRead)
            {
                link = BinaryPrimitives.ReadInt64LittleEndian(
                    bucketBytes.AsSpan(bucketIndex * 8, 8));

                bucketRead = true;
            }
            else
            {
                var one = new byte[8];

                bucketRead =
                    IsAddress(linkAddress) &&
                    process.TryRead(linkAddress, one, 8);

                if (bucketRead)
                    link = BinaryPrimitives.ReadInt64LittleEndian(one);
            }

            long nodeAddress = link == 0 ? 0 : link - 8;

            WriteRow(bucketWriter,
                Hex(acd.Id),
                mapIndex.ToString(),
                bucketIndex.ToString(),
                HexAddress(linkAddress),
                HexAddress(nodeAddress),
                bucketRead ? (link == 0 ? "EMPTY" : "READ_OK") : "UNREADABLE");

            if (!bucketRead)
            {
                traversalStatus = "BUCKET_READ_FAILURE";
                continue;
            }

            if (link == 0)
                continue;

            while (link != 0)
            {
                if (traversed >= MaxNodesPerMap)
                {
                    traversalStatus = "NODE_LIMIT_REACHED";
                    break;
                }

                nodeAddress = link - 8;

                if (!IsAddress(nodeAddress))
                {
                    traversalStatus = "INVALID_NODE_ADDRESS";
                    WriteNodeStatus(
                        nodeWriter, acd.Id, mapIndex,
                        bucketIndex, nodeAddress, link,
                        "INVALID_ADDRESS");
                    break;
                }

                if (!visited.Add(nodeAddress))
                {
                    traversalStatus = "CYCLE_OR_DUPLICATE";
                    WriteNodeStatus(
                        nodeWriter, acd.Id, mapIndex,
                        bucketIndex, nodeAddress, link,
                        "CYCLE_OR_DUPLICATE");
                    break;
                }

                var node = new byte[NodeBytes];

                if (!process.TryRead(nodeAddress, node, node.Length))
                {
                    traversalStatus = "NODE_READ_FAILURE";
                    WriteNodeStatus(
                        nodeWriter, acd.Id, mapIndex,
                        bucketIndex, nodeAddress, link,
                        "UNREADABLE");
                    break;
                }

                uint attributeId =
                    BinaryPrimitives.ReadUInt32LittleEndian(node);

                int parameter =
                    BinaryPrimitives.ReadInt32LittleEndian(node.AsSpan(4));

                long nextLink =
                    BinaryPrimitives.ReadInt64LittleEndian(node.AsSpan(8));

                uint kind =
                    BinaryPrimitives.ReadUInt32LittleEndian(node.AsSpan(0x10));

                uint rawValue =
                    BinaryPrimitives.ReadUInt32LittleEndian(node.AsSpan(0x14));

                WriteRow(nodeWriter,
                    Hex(acd.Id),
                    mapIndex.ToString(),
                    bucketIndex.ToString(),
                    HexAddress(nodeAddress),
                    HexAddress(link),
                    Hex(attributeId),
                    parameter.ToString(CultureInfo.InvariantCulture),
                    HexAddress(nextLink),
                    Hex(kind),
                    Hex(rawValue),
                    "true",
                    Convert.ToHexString(node),
                    "OK");

                traversed++;
                link = nextLink;
            }

            if (traversalStatus == "NODE_LIMIT_REACHED")
                break;
        }

        WriteRow(mapWriter,
            Hex(acd.Id),
            mapIndex.ToString(),
            HexAddress(acd.AttributesAddress),
            HexAddress(headerAddress),
            "true",
            bucketCount.ToString(CultureInfo.InvariantCulture),
            HexAddress(bucketAddress),
            entryCount.ToString(CultureInfo.InvariantCulture),
            Convert.ToHexString(header),
            bulkRead ? "true" : "false",
            traversed.ToString(CultureInfo.InvariantCulture),
            traversalStatus);
    }

    private static void WriteNodeStatus(
        StreamWriter writer,
        uint acdId,
        int map,
        int bucket,
        long nodeAddress,
        long link,
        string status)
    {
        WriteRow(writer,
            Hex(acdId),
            map.ToString(),
            bucket.ToString(),
            HexAddress(nodeAddress),
            HexAddress(link),
            "", "", "", "", "",
            "false", "",
            status);
    }

    private static StreamWriter NewCsv(
        string directory,
        string fileName,
        string header)
    {
        var writer = new StreamWriter(
            Path.Combine(directory, fileName),
            false,
            new System.Text.UTF8Encoding(true));

        writer.WriteLine(header);
        return writer;
    }

    private static void WriteRow(
        StreamWriter writer,
        params string[] values)
    {
        writer.WriteLine(string.Join(",", values.Select(Csv)));
    }

    private static string Csv(string value)
    {
        if (value.Contains('"') ||
            value.Contains(',') ||
            value.Contains('\r') ||
            value.Contains('\n'))
        {
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        return value;
    }

    private static string Hex(uint value) =>
        "0x" + value.ToString("X8", CultureInfo.InvariantCulture);

    private static string Hex(long value) =>
        "0x" + value.ToString("X", CultureInfo.InvariantCulture);

    private static string HexAddress(long value) =>
        value == 0 ? "0x0" : "0x" + value.ToString("X", CultureInfo.InvariantCulture);

    private static string F(float value) =>
        value.ToString("R", CultureInfo.InvariantCulture);

    private static bool IsAddress(long address) =>
        address >= 0x10000 &&
        address <= 0x00007FFFFFFFFFFF;
}
