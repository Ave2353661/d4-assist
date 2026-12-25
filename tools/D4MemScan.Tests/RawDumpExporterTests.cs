using System.Buffers.Binary;
using System.Numerics;
using D4MemScan.Commands;
using D4Memory.Actors;
using D4Memory.Tests;

namespace D4MemScan.Tests;

public sealed class RawDumpExporterTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "D4MemScan-RawDump-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void ExportAll_WritesRawRecordsAndAttributeNode()
    {
        var memory = new FakeMemoryReader();
        const long acdSlot = 0x10000;
        const long attributes = 0x20000;
        const long bucketArray = 0x30000;
        const long nodeAddress = 0x40000;

        memory.AddRegion(acdSlot, [0xAA, 0xBB, 0xCC, 0xDD]);
        memory.AddRegion(attributes, BuildAttributeRegion(bucketArray));
        memory.AddRegion(bucketArray, BuildBucket(nodeAddress + 8));
        memory.AddRegion(nodeAddress, BuildNode(0x12345678, 7, 0, 1, 0x3F800000));

        var acds = new[]
        {
            new AcdRecord(acdSlot, 0xA1, 0xB2, 1234, new Vector3(1.25f, -2f, 3f), attributes)
        };
        var actors = new[]
        {
            new RActorRecord(0x11000, 0xB2, 0xA1, 1234,
                new Vector3(4f, 5f, 6f), Quaternion.Identity,
                0xC3, 0xD4, 1)
        };
        memory.AddRegion(0x11000, [0x11, 0x22, 0x33, 0x44]);

        RawDumpExporter.ExportAll(memory, acds, actors, 4, 4, _directory);

        var acdLines = File.ReadAllLines(Path.Combine(_directory, "ACD.csv"));
        Assert.Equal(2, acdLines.Length);
        Assert.Equal(
            "ACD_ID,RActor_ID,Actor_SNO,SlotAddress,AttributesAddress,PositionX,PositionY,PositionZ,RawRead,Offset_000",
            acdLines[0]);
        Assert.Contains("0x000000A1", acdLines[1]);
        Assert.EndsWith(",AABBCCDD", acdLines[1]);

        var actorLines = File.ReadAllLines(Path.Combine(_directory, "RActor.csv"));
        Assert.Equal(2, actorLines.Length);
        Assert.Equal(
            "RActor_ID,ACD_ID,Actor_SNO,SlotAddress,PositionX,PositionY,PositionZ,RotationX,RotationY,RotationZ,RotationW,World_ID,Scene_ID,Placement,PreviousState,IsPlaced,RawRead,RawSlotHex",
            actorLines[0]);
        Assert.Contains("11223344", actorLines[1]);

        var nodeLines = File.ReadAllLines(Path.Combine(_directory, "AttributeNodes.csv"));
        Assert.Equal(2, nodeLines.Length);
        Assert.Contains("0x12345678", nodeLines[1]);
        Assert.Contains("0x3F800000", nodeLines[1]);
        Assert.Contains("OK", nodeLines[1]);

        var mapLines = File.ReadAllLines(Path.Combine(_directory, "AttributeMaps.csv"));
        Assert.Equal(5, mapLines.Length);
        Assert.Contains("OK", mapLines[1]);
        Assert.Contains("EMPTY", mapLines[2]);
    }

    [Fact]
    public void ExportAll_Writes680ByteAcdAs170FourByteColumns()
    {
        var memory = new FakeMemoryReader();
        const long acdSlot = 0x10000;
        var raw = Enumerable.Range(0, 680).Select(i => (byte)i).ToArray();
        memory.AddRegion(acdSlot, raw);

        var acd = new AcdRecord(acdSlot, 0xA1, 0xB2, 1234, Vector3.Zero, 0);
        RawDumpExporter.ExportAll(memory, [acd], [], 680, 0, _directory);

        var lines = File.ReadAllLines(Path.Combine(_directory, "ACD.csv"));
        var header = lines[0].Split(',');
        var row = lines[1].Split(',');

        Assert.Equal(179, header.Length); // 9 metadata columns + 170 raw columns
        Assert.Equal(179, row.Length);
        Assert.Equal("Offset_000", header[9]);
        Assert.Equal("Offset_2A4", header[^1]);
        Assert.Equal("00010203", row[9]);
        Assert.Equal("A4A5A6A7", row[^1]);
    }

    [Fact]
    public void ExportAll_ReportsEmptyMaps()
    {
        var memory = new FakeMemoryReader();
        const long attributes = 0x20000;
        memory.AddRegion(attributes, new byte[0x180]);

        var acd = new AcdRecord(0x10000, 1, 2, 3, Vector3.Zero, attributes);
        RawDumpExporter.ExportAll(memory, [acd], [], 0, 0, _directory);

        var maps = File.ReadAllLines(Path.Combine(_directory, "AttributeMaps.csv"));
        Assert.Equal(5, maps.Length);
        Assert.All(maps.Skip(1), line => Assert.Contains("EMPTY", line));
    }

    [Fact]
    public void ExportAll_ReportsInvalidMapHeader()
    {
        var memory = new FakeMemoryReader();
        const long attributes = 0x20000;
        var data = new byte[0x180];
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(0x08), 65537);
        memory.AddRegion(attributes, data);

        var acd = new AcdRecord(0x10000, 1, 2, 3, Vector3.Zero, attributes);
        RawDumpExporter.ExportAll(memory, [acd], [], 0, 0, _directory);

        var maps = File.ReadAllLines(Path.Combine(_directory, "AttributeMaps.csv"));
        Assert.Contains("INVALID_HEADER_VALUES", maps[1]);
    }

    [Fact]
    public void ExportAll_ReportsUnreadableNode()
    {
        var memory = new FakeMemoryReader();
        const long attributes = 0x20000;
        const long bucketArray = 0x30000;
        const long nodeAddress = 0x40000;

        // Header is readable, but the node address intentionally has no mapped region.
        var data = new byte[0x180];
        WriteMapHeader(data, 0x08, 1, bucketArray, 1);
        memory.AddRegion(attributes, data);
        memory.AddRegion(bucketArray, BuildBucket(nodeAddress + 8));

        var acd = new AcdRecord(0x10000, 1, 2, 3, Vector3.Zero, attributes);
        RawDumpExporter.ExportAll(memory, [acd], [], 0, 0, _directory);

        var nodes = File.ReadAllLines(Path.Combine(_directory, "AttributeNodes.csv"));
        Assert.Contains("UNREADABLE", nodes[1]);
        var maps = File.ReadAllLines(Path.Combine(_directory, "AttributeMaps.csv"));
        Assert.Contains("NODE_READ_FAILURE", maps[1]);
    }

    [Fact]
    public void ExportAll_ReportsUnreadableAttributeHeader()
    {
        var memory = new FakeMemoryReader();
        var acd = new AcdRecord(0x10000, 1, 2, 3, Vector3.Zero, 0x8000);

        RawDumpExporter.ExportAll(memory, [acd], [], 0, 0, _directory);

        var maps = File.ReadAllLines(Path.Combine(_directory, "AttributeMaps.csv"));
        Assert.Equal(5, maps.Length);
        Assert.All(maps.Skip(1), line => Assert.Contains("HEADER_UNREADABLE", line));
    }

    [Fact]
    public void ExportAll_ReportsUnreadableBucketArray()
    {
        var memory = new FakeMemoryReader();
        const long attributes = 0x20000;
        var data = new byte[0x180];
        WriteMapHeader(data, 0x08, 1, 0, 1);
        memory.AddRegion(attributes, data);

        var acd = new AcdRecord(0x10000, 1, 2, 3, Vector3.Zero, attributes);
        RawDumpExporter.ExportAll(memory, [acd], [], 0, 0, _directory);

        var maps = File.ReadAllLines(Path.Combine(_directory, "AttributeMaps.csv"));
        Assert.Contains("BUCKET_READ_FAILURE", maps[1]);
        var buckets = File.ReadAllLines(Path.Combine(_directory, "BucketLinks.csv"));
        Assert.Contains("UNREADABLE", buckets[1]);
    }

    [Fact]
    public void ExportAll_DetectsCyclicNodeChain()
    {
        var memory = new FakeMemoryReader();
        const long attributes = 0x20000;
        const long bucketArray = 0x30000;
        const long nodeAddress = 0x40000;
        const long link = nodeAddress + 8;

        memory.AddRegion(attributes, BuildAttributeRegion(bucketArray, entryCount: 2));
        memory.AddRegion(bucketArray, BuildBucket(link));
        memory.AddRegion(nodeAddress, BuildNode(0x1234, 0, link, 0, 42));

        var acd = new AcdRecord(0x10000, 1, 2, 3, Vector3.Zero, attributes);
        RawDumpExporter.ExportAll(memory, [acd], [], 0, 0, _directory);

        var maps = File.ReadAllLines(Path.Combine(_directory, "AttributeMaps.csv"));
        Assert.Contains("CYCLE_OR_DUPLICATE", maps[1]);
        var nodes = File.ReadAllLines(Path.Combine(_directory, "AttributeNodes.csv"));
        Assert.Equal(3, nodes.Length); // one node plus an explicit cycle diagnostic
        Assert.Contains("CYCLE_OR_DUPLICATE", nodes[2]);
    }

    private static byte[] BuildAttributeRegion(
        long bucketArray,
        long entryCount = 1)
    {
        var data = new byte[0x180];
        WriteMapHeader(data, 0x08, 1, bucketArray, entryCount);
        return data;
    }

    private static void WriteMapHeader(byte[] data, int offset, long buckets, long bucketAddress, long entries)
    {
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(offset), buckets);
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(offset + 8), bucketAddress);
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(offset + 16), entries);
    }

    private static byte[] BuildBucket(long link)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, link);
        return bytes;
    }

    private static byte[] BuildNode(uint attributeId, int parameter, long nextLink, uint kind, uint rawValue)
    {
        var bytes = new byte[0x18];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, attributeId);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), parameter);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(8), nextLink);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x10), kind);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x14), rawValue);
        return bytes;
    }
}
