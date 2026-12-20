"""Read nominal Swift type names and field labels from the local PE, without running it."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import struct


def inventory(path, section=".sw5tymd"):
    data = path.read_bytes()
    if data[:2] != b"MZ":
        raise ValueError("Expected a PE image")
    pe = struct.unpack_from("<I", data, 60)[0]
    if data[pe:pe+4] != b"PE\0\0":
        raise ValueError("Missing PE signature")
    count = struct.unpack_from("<H", data, pe + 6)[0]
    table = pe + 24 + struct.unpack_from("<H", data, pe + 20)[0]
    sections = {}
    for i in range(count):
        name, size, rva, raw_size, offset = struct.unpack_from("<8sIIII", data, table + 40*i)
        sections[name.rstrip(b"\0").decode()] = (rva, min(size, raw_size), offset)

    def offset_of(address):
        for rva, size, offset in sections.values():
            if rva <= address < rva + size:
                return offset + address - rva
        raise ValueError("Address outside initialized sections")

    def rel(address):
        delta = struct.unpack_from("<i", data, offset_of(address))[0]
        return address + delta if delta else 0

    def name_at(address):
        pos = offset_of(rel(address))
        end = data.index(b"\0", pos, pos + 512)
        return data[pos:end].decode("utf-8")

    start, size, _ = sections[section]
    rows, skipped = [], 0
    for ptr in range(start, start + size - 3, 4):
        address = rel(ptr)
        if not address:
            continue
        try:
            kind = data[offset_of(address)] & 31
            if kind not in (16, 17, 18):
                raise ValueError("Not a direct nominal descriptor")
            name = name_at(address + 8)
            owner = rel(address + 4)
            module = "unknown"
            parents = []
            for _ in range(16):
                if not owner or owner & 1:
                    break
                if data[offset_of(owner)] & 31 == 0:
                    module = name_at(owner + 8)
                    break
                if data[offset_of(owner)] & 31 in (16, 17, 18):
                    try:
                        parents.insert(0, name_at(owner + 8))
                    except (ValueError, struct.error, IndexError):
                        pass
                owner = rel(owner + 4)
            desc = rel(address + 16)
            fields = []
            if desc:
                stride, total = struct.unpack_from("<HI", data, offset_of(desc + 10))
                if stride < 12 or total > 4096:
                    raise ValueError("Unsupported field layout")
                fields = [name_at(desc + 24 + stride*j) for j in range(total)]
            rows.append(dict(module=module, name=name, parents=parents, fields=fields))
        except (ValueError, struct.error, IndexError):
            skipped += 1
    return dict(section=section, sha256=hashlib.sha256(data).hexdigest(), skipped=skipped, count=len(rows),
                modules=dict(Counter(r["module"] for r in rows)), types=rows)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("image", type=Path)
    parser.add_argument("--table", choices=[".sw5tymd", ".sw5tym2"], default=".sw5tymd")
    args = parser.parse_args()
    print(json.dumps(inventory(args.image, args.table), ensure_ascii=True, indent=2))
