import argparse
import json
import struct
import sys
from pathlib import Path
from collections import Counter, defaultdict
from datetime import datetime, timezone


DEFAULT_DAT = (
    r"C:\Users\54516\Desktop\LightningMod研究记录"
    r"\虚拟资源\base\StringList-Text-zhCN.dat"
)
DEFAULT_OUT = r"C:\d4-assist\stringlist_fullscan"

EXPECTED_MAGIC = 0x44CF00F5
INDEX_START = 8
INDEX_ENTRY_SIZE = 8
RECORD_SIZE = 40
MIN_TABLE_HEADER_SIZE = 32


class ParseError(Exception):
    pass


class TableParseError(ParseError):
    def __init__(self, stage, category, message):
        super().__init__(message)
        self.stage = stage
        self.category = category


def align_up(value, alignment=8):
    return (value + alignment - 1) & ~(alignment - 1)


def read_u32(data, offset):
    if offset < 0 or offset + 4 > len(data):
        raise ParseError(f"uint32 越界: offset={offset}")
    return struct.unpack_from("<I", data, offset)[0]


def decode_string(table_data, offset, length, label):
    if length <= 0:
        raise ParseError(f"{label}: 字符串长度无效: {length}")

    end = offset + length
    if offset < 0 or end > len(table_data):
        raise ParseError(
            f"{label}: 字符串越界: offset={offset}, "
            f"length={length}, table_size={len(table_data)}"
        )

    raw = table_data[offset:end].rstrip(b"\x00")

    try:
        return raw.decode("utf-8", errors="strict")
    except UnicodeDecodeError as exc:
        raise ParseError(f"{label}: UTF-8 解码失败: {exc}") from exc


def build_table_index(file_handle, file_size):
    file_handle.seek(0)
    header = file_handle.read(INDEX_START)

    if len(header) != INDEX_START:
        raise ParseError("DAT 文件头不完整")

    magic, count = struct.unpack("<II", header)

    if magic != EXPECTED_MAGIC:
        raise ParseError(f"Magic 不匹配: 0x{magic:08X}")

    index_size = count * INDEX_ENTRY_SIZE
    index_end = INDEX_START + index_size

    if index_end > file_size:
        raise ParseError(
            f"一级索引越界: index_end={index_end}, file_size={file_size}"
        )

    file_handle.seek(INDEX_START)
    index_data = file_handle.read(index_size)

    if len(index_data) != index_size:
        raise ParseError("一级索引读取不完整")

    entries = []
    previous_key = -1
    cursor = index_end

    for i in range(count):
        offset = i * INDEX_ENTRY_SIZE
        key, size = struct.unpack_from("<II", index_data, offset)

        if key <= previous_key:
            raise ParseError(
                f"一级索引 Key 顺序异常: index={i}, key=0x{key:08X}"
            )
        previous_key = key

        body_start = align_up(cursor, 8)
        body_end = body_start + size

        if body_end > file_size:
            raise ParseError(
                f"表正文越界: key=0x{key:08X}, "
                f"start={body_start}, size={size}"
            )

        entries.append({
            "key": key,
            "size": size,
            "body_start": body_start,
            "body_end": body_end,
            "index": i,
        })
        cursor = body_end

    return entries, {
        "magic": f"0x{magic:08X}",
        "index_count": count,
        "index_start": INDEX_START,
        "index_end": index_end,
        "calculated_final_end": cursor,
        "file_size": file_size,
        "file_tail_bytes": file_size - cursor,
    }


def parse_table(file_handle, entry):
    key = entry["key"]
    size = entry["size"]
    body_start = entry["body_start"]

    file_handle.seek(body_start)
    table_data = file_handle.read(size)

    if len(table_data) != size:
        raise TableParseError(
            "table_read", "read_error",
            f"表正文读取不完整: expected={size}, actual={len(table_data)}"
        )

    if size < MIN_TABLE_HEADER_SIZE:
        raise TableParseError(
            "table_header", "incompatible_header",
            f"表大小 {size} 小于最小表头长度 {MIN_TABLE_HEADER_SIZE}"
        )

    try:
        header_size = read_u32(table_data, 0x10)
        directory_size = read_u32(table_data, 0x14)
    except ParseError as exc:
        raise TableParseError(
            "table_header", "invalid_header", str(exc)
        ) from exc

    if header_size < MIN_TABLE_HEADER_SIZE:
        raise TableParseError(
            "table_header", "incompatible_header",
            f"header_size 异常: {header_size}"
        )

    if header_size > size:
        raise TableParseError(
            "table_header", "incompatible_header",
            f"header_size 超出表边界: {header_size}, table_size={size}"
        )

    if directory_size % RECORD_SIZE != 0:
        raise TableParseError(
            "table_directory", "incompatible_record_size",
            f"directory_size={directory_size} 不能被 {RECORD_SIZE} 整除"
        )

    directory_end = header_size + directory_size

    if directory_end > size:
        raise TableParseError(
            "table_directory", "directory_out_of_bounds",
            f"记录目录超出表边界: directory_end={directory_end}, "
            f"table_size={size}"
        )

    record_count = directory_size // RECORD_SIZE
    string_area_start = directory_end

    records = []
    record_failures = 0
    max_referenced_end = directory_end

    for i in range(record_count):
        record_offset = header_size + i * RECORD_SIZE

        try:
            en_offset = read_u32(table_data, record_offset + 0x08)
            en_length = read_u32(table_data, record_offset + 0x0C)
            zh_offset = read_u32(table_data, record_offset + 0x18)
            zh_length = read_u32(table_data, record_offset + 0x1C)
            extra_id = read_u32(table_data, record_offset + 0x20)

            for label, offset, length in (
                ("EN", en_offset, en_length),
                ("ZH", zh_offset, zh_length),
            ):
                if offset < string_area_start:
                    raise ParseError(
                        f"{label} 引用落入表头/记录目录: offset={offset}"
                    )
                if offset + length > size:
                    raise ParseError(
                        f"{label} 引用超出表边界: "
                        f"offset={offset}, length={length}"
                    )

            en_text = decode_string(
                table_data, en_offset, en_length, "EN"
            )
            zh_text = decode_string(
                table_data, zh_offset, zh_length, "ZH"
            )

            max_referenced_end = max(
                max_referenced_end,
                en_offset + en_length,
                zh_offset + zh_length,
            )

            records.append({
                "record_index": i,
                "english": en_text,
                "chinese": zh_text,
                "extra_id32": f"0x{extra_id:08X}",
                "en_offset": en_offset,
                "en_length": en_length,
                "zh_offset": zh_offset,
                "zh_length": zh_length,
                "valid": True,
                "error": None,
            })

        except ParseError as exc:
            record_failures += 1
            records.append({
                "record_index": i,
                "english": None,
                "chinese": None,
                "valid": False,
                "error": str(exc),
            })

    return {
        "table_key": f"0x{key:08X}",
        "index": entry["index"],
        "body_start": body_start,
        "table_size": size,
        "header_size": header_size,
        "directory_size": directory_size,
        "record_size": RECORD_SIZE,
        "record_count": record_count,
        "string_area_start": string_area_start,
        "valid": record_count - record_failures,
        "failed": record_failures,
        "max_referenced_end": max_referenced_end,
        "remaining": size - max_referenced_end,
        "records": records,
    }


def write_jsonl(handle, obj):
    handle.write(json.dumps(obj, ensure_ascii=False) + "\n")


def main():
    parser = argparse.ArgumentParser(
        description="Diablo IV StringList DAT 全量表扫描器"
    )
    parser.add_argument("--dat", default=DEFAULT_DAT, help="DAT 文件路径")
    parser.add_argument("--out", default=DEFAULT_OUT, help="输出目录")
    parser.add_argument(
        "--progress", type=int, default=1000,
        help="每扫描多少张表显示一次进度，默认 1000"
    )
    args = parser.parse_args()

    dat_path = Path(args.dat)
    out_dir = Path(args.out)

    if not dat_path.is_file():
        print(f"DAT 文件不存在: {dat_path}")
        return 2

    if args.progress <= 0:
        print("--progress 必须大于 0")
        return 2

    out_dir.mkdir(parents=True, exist_ok=True)

    success_path = out_dir / "success.jsonl"
    failed_path = out_dir / "failed.jsonl"
    summary_path = out_dir / "summary.json"
    structures_path = out_dir / "structures.json"

    file_size = dat_path.stat().st_size

    print(f"DAT: {dat_path}")
    print(f"File size: {file_size:,} bytes")
    print(f"Output: {out_dir}")
    print("正在读取一级索引...")

    try:
        with dat_path.open("rb") as source:
            entries, index_info = build_table_index(source, file_size)

            print(f"一级索引读取完成: {len(entries):,} 张表")
            print("开始全量扫描...")

            table_stats = Counter()
            record_stats = Counter()
            structure_stats = defaultdict(Counter)
            failure_stats = Counter()
            category_stats = Counter()

            started_at = datetime.now(timezone.utc).isoformat()

            with (
                success_path.open("w", encoding="utf-8", newline="\n") as success_file,
                failed_path.open("w", encoding="utf-8", newline="\n") as failed_file,
            ):
                for position, entry in enumerate(entries, 1):
                    key = entry["key"]

                    try:
                        result = parse_table(source, entry)

                        table_stats["structurally_parsed"] += 1
                        record_stats["total"] += result["record_count"]
                        record_stats["valid"] += result["valid"]
                        record_stats["failed"] += result["failed"]

                        # 每张结构上可解析的表写一行，包含全部记录。
                        write_jsonl(success_file, result)

                        # 记录级失败同时写入失败日志。
                        for record in result["records"]:
                            if not record["valid"]:
                                category_stats["record_error"] += 1
                                failure_stats[record["error"]] += 1

                                write_jsonl(failed_file, {
                                    "failure_type": "record",
                                    "stage": "record",
                                    "category": "record_error",
                                    "table_key": result["table_key"],
                                    "index": entry["index"],
                                    "body_start": entry["body_start"],
                                    "table_size": entry["size"],
                                    "record_index": record["record_index"],
                                    "error": record["error"],
                                })

                        # 结构特征分组：不按记录数划分，避免每张表成为独立组。
                        signature = (
                            f"header_size={result['header_size']};"
                            f"record_size={RECORD_SIZE};"
                            f"directory_mod={result['directory_size'] % RECORD_SIZE};"
                            f"trailing_bytes={result['table_size'] - result['string_area_start']}"
                        )
                        structure_stats[signature]["tables"] += 1
                        structure_stats[signature]["records"] += result["record_count"]
                        structure_stats[signature]["record_failures"] += result["failed"]

                    except TableParseError as exc:
                        table_stats["incompatible_or_unreadable"] += 1
                        category_stats[exc.category] += 1
                        failure_stats[f"{exc.category}: {exc}"] += 1

                        write_jsonl(failed_file, {
                            "failure_type": "table",
                            "stage": exc.stage,
                            "category": exc.category,
                            "table_key": f"0x{key:08X}",
                            "index": entry["index"],
                            "body_start": entry["body_start"],
                            "table_size": entry["size"],
                            "error": str(exc),
                        })

                    except OSError as exc:
                        table_stats["incompatible_or_unreadable"] += 1
                        category_stats["io_error"] += 1
                        failure_stats[f"io_error: {exc}"] += 1

                        write_jsonl(failed_file, {
                            "failure_type": "table",
                            "stage": "table_read",
                            "category": "io_error",
                            "table_key": f"0x{key:08X}",
                            "index": entry["index"],
                            "body_start": entry["body_start"],
                            "table_size": entry["size"],
                            "error": str(exc),
                        })

                    if position % args.progress == 0 or position == len(entries):
                        print(
                            f"[{position:,}/{len(entries):,}] "
                            f"结构成功={table_stats['structurally_parsed']:,} "
                            f"结构失败={table_stats['incompatible_or_unreadable']:,} "
                            f"记录有效={record_stats['valid']:,} "
                            f"记录失败={record_stats['failed']:,}",
                            flush=True,
                        )

            finished_at = datetime.now(timezone.utc).isoformat()

            summary = {
                "dat_path": str(dat_path),
                "file_size": file_size,
                "started_at_utc": started_at,
                "finished_at_utc": finished_at,
                "index": index_info,
                "tables": {
                    "total": len(entries),
                    "structurally_parsed": table_stats["structurally_parsed"],
                    "incompatible_or_unreadable": table_stats["incompatible_or_unreadable"],
                },
                "records": {
                    "total": record_stats["total"],
                    "valid": record_stats["valid"],
                    "failed": record_stats["failed"],
                },
                "failure_categories": dict(category_stats),
                "output_files": {
                    "success": str(success_path),
                    "failed": str(failed_path),
                    "summary": str(summary_path),
                    "structures": str(structures_path),
                },
            }

            structures = {
                "dat_path": str(dat_path),
                "known_layout_groups": [
                    {
                        "signature": signature,
                        **dict(counts),
                    }
                    for signature, counts in sorted(
                        structure_stats.items(),
                        key=lambda item: item[1]["tables"],
                        reverse=True,
                    )
                ],
                "failure_categories": dict(category_stats),
                "failure_reasons": [
                    {"reason": reason, "count": count}
                    for reason, count in failure_stats.most_common()
                ],
            }

            summary_path.write_text(
                json.dumps(summary, ensure_ascii=False, indent=2),
                encoding="utf-8",
            )
            structures_path.write_text(
                json.dumps(structures, ensure_ascii=False, indent=2),
                encoding="utf-8",
            )

            print("\n" + "=" * 68)
            print("FULL SCAN COMPLETE")
            print("=" * 68)
            print(f"Tables:              {len(entries):,}")
            print(f"Structurally parsed:  {table_stats['structurally_parsed']:,}")
            print(f"Table failures:      {table_stats['incompatible_or_unreadable']:,}")
            print(f"Total records:       {record_stats['total']:,}")
            print(f"Valid records:       {record_stats['valid']:,}")
            print(f"Failed records:      {record_stats['failed']:,}")
            print(f"\nOutput directory: {out_dir}")

            return 0

    except (OSError, ParseError) as exc:
        print(f"全局扫描失败: {exc}")
        return 2


if __name__ == "__main__":
    sys.exit(main())