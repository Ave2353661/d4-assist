#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
将 D2CORE_27类_zhCN_原始JSON 中的 JSON 对象递归导入 CoreTOC_Index.db 的 ChineseNameMap 表。

特点：
- 递归遍历对象和数组；只要对象包含 id/key/name/engName/desc/description 任一字段，就保存该对象。
- 不要求 id 或中文 name 必须存在；缺失字段保存为 NULL。
- JSON 中的 id 先写入 ACD_ID（仅作为候选匹配值，不代表已确认是 ACD_ID）。
- 保存类别、源文件相对路径、JSON Pointer 和对象原始 JSON。
- 每次运行先删除本次源目录中这些 JSON 文件对应的旧记录，再重新导入，避免重复累积。
- 所有文件在一个事务中导入；任一文件出错则整体回滚。
- 不修改 CoreTOC 表。
"""

from __future__ import annotations

import json
import sqlite3
import sys
from pathlib import Path
from typing import Any

JSON_DIR = Path(
    r"C:\Users\54516\Desktop\LightningMod研究记录\Ave\D2CORE_27类_zhCN_原始JSON"
)
DB_PATH = Path(r"C:\d4-assist\data\CoreTOC_Index.db")

# 仅这些字段用于识别“值得入库的资料对象”及映射字段。
# 其他字段仍完整保存在 RawJSON 中。
RECOGNIZED_FIELDS = {
    "id", "key", "name", "engName", "desc", "description"
}


def to_text(value: Any) -> str | None:
    """将 JSON 标量转换为 SQLite TEXT；对象/数组不强行转成字段值。"""
    if value is None:
        return None
    if isinstance(value, (dict, list)):
        return None
    if isinstance(value, bool):
        return "true" if value else "false"
    return str(value)


def json_pointer_token(value: str) -> str:
    """RFC 6901 JSON Pointer 转义。"""
    return value.replace("~", "~0").replace("/", "~1")


def walk_objects(node: Any, pointer: str = ""):
    """递归产出包含任一识别字段的字典对象。"""
    if isinstance(node, dict):
        if any(field in node for field in RECOGNIZED_FIELDS):
            yield pointer, node

        for key, value in node.items():
            child_pointer = pointer + "/" + json_pointer_token(str(key))
            yield from walk_objects(value, child_pointer)

    elif isinstance(node, list):
        for index, value in enumerate(node):
            child_pointer = pointer + "/" + str(index)
            yield from walk_objects(value, child_pointer)


def main() -> int:
    if not JSON_DIR.is_dir():
        print(f"[错误] 找不到 JSON 目录：{JSON_DIR}")
        return 1

    if not DB_PATH.is_file():
        print(f"[错误] 找不到数据库：{DB_PATH}")
        return 1

    files = sorted(JSON_DIR.glob("*.json"))
    if len(files) != 27:
        print(f"[错误] 目录中找到 {len(files)} 个 .json 文件，预期为 27 个。")
        print("为避免导入不完整或错误目录，已停止；请核对目录内容。")
        for path in files:
            print(f"  - {path.name}")
        return 1

    rows_to_insert = []
    source_paths = []

    # 先完整读取和解析所有 JSON；解析失败时尚未触碰数据库。
    for file_path in files:
        relative_path = f"{JSON_DIR.name}/{file_path.name}"
        category = file_path.stem
        source_paths.append(relative_path)

        try:
            with file_path.open("r", encoding="utf-8-sig") as f:
                document = json.load(f)
        except Exception as exc:
            print(f"[错误] JSON 解析失败：{file_path.name}")
            print(f"       {exc}")
            return 1

        for pointer, obj in walk_objects(document):
            # 原始 id 是匹配候选值，先原样转成文本，不在此处判定其语义。
            acd_id = to_text(obj.get("id"))
            key = to_text(obj.get("key"))
            name = to_text(obj.get("name"))
            eng_name = to_text(obj.get("engName"))

            description = obj.get("desc")
            if description is None:
                description = obj.get("description")
            description = to_text(description)

            raw_json = json.dumps(
                obj,
                ensure_ascii=False,
                separators=(",", ":"),
            )

            rows_to_insert.append((
                acd_id,
                category,
                key,
                name,
                eng_name,
                description,
                relative_path,
                pointer,
                "pending",
                raw_json,
            ))

    print(f"JSON 文件数：{len(files)}")
    print(f"待导入对象数：{len(rows_to_insert)}")
    print("正在写入数据库……")

    insert_sql = """
        INSERT INTO ChineseNameMap (
            ACD_ID, Category, "Key", Name, EngName, Description,
            SourcePath, JsonPointer, MatchStatus, RawJSON
        )
        VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
    """

    try:
        with sqlite3.connect(DB_PATH) as conn:
            conn.execute("BEGIN")
            # 仅清理这 27 个源文件对应的旧导入记录，不触碰其他来源记录。
            conn.executemany(
                "DELETE FROM ChineseNameMap WHERE SourcePath = ?",
                [(source_path,) for source_path in source_paths],
            )
            conn.executemany(insert_sql, rows_to_insert)

            total = conn.execute(
                "SELECT COUNT(*) FROM ChineseNameMap"
            ).fetchone()[0]

            imported = conn.execute(
                "SELECT COUNT(*) FROM ChineseNameMap WHERE SourcePath IN ({})".format(
                    ",".join("?" for _ in source_paths)
                ),
                source_paths,
            ).fetchone()[0]

            conn.commit()

    except sqlite3.Error as exc:
        print("[错误] 数据库写入失败，事务已回滚。")
        print(exc)
        return 1

    print()
    print("[完成] 27 个 JSON 文件已导入。")
    print(f"本次导入记录：{imported}")
    print(f"ChineseNameMap 当前总记录：{total}")
    print("CoreTOC 表未被修改。")
    print("注意：ACD_ID 字段目前只是保存 JSON 的 id 候选值，尚未对所有类别作语义确认。")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
