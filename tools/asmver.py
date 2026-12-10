#!/usr/bin/env python3
"""极简 .NET 程序集元数据读取器：从 PE/CLI 头解析 Assembly 表的 Name/Version。

用途：在沙箱内核对 DLL 的真实 AssemblyVersion，验证程序集解析失败
（FileNotFoundException: Could not load ... Version=X）是否由「请求版本 > 实际版本」引起。
仅依赖标准库；表宽按 ECMA-335 §II.22 实现。
"""
import struct
import sys


def u16(b, o):
    return struct.unpack_from('<H', b, o)[0]


def u32(b, o):
    return struct.unpack_from('<I', b, o)[0]


def rva_to_off(sections, rva):
    for va, vsize, raw, rawsize in sections:
        if va <= rva < va + max(vsize, rawsize):
            return raw + (rva - va)
    return None


# 编码索引：(tag 位数, [参与编码的表 id])
CODED = {
    'TypeDefOrRef': (2, [0x02, 0x01, 0x1B]),
    'HasConstant': (2, [0x04, 0x08, 0x17]),
    'HasCustomAttribute': (5, [0x06, 0x04, 0x01, 0x02, 0x08, 0x09, 0x0A, 0x00, 0x0E, 0x17,
                               0x14, 0x11, 0x1A, 0x1B, 0x20, 0x23, 0x26, 0x27, 0x28, 0x2A,
                               0x2C, 0x2B]),
    'HasFieldMarshal': (1, [0x04, 0x08]),
    'HasDeclSecurity': (2, [0x02, 0x06, 0x20]),
    'MemberRefParent': (3, [0x02, 0x01, 0x1A, 0x06, 0x1B]),
    'HasSemantics': (1, [0x14, 0x17]),
    'MethodDefOrRef': (1, [0x06, 0x0A]),
    'MemberForwarded': (1, [0x04, 0x06]),
    'Implementation': (2, [0x26, 0x23, 0x27]),
    'CustomAttributeType': (3, [None, None, 0x06, 0x0A, None]),
    'ResolutionScope': (2, [0x00, 0x1A, 0x23, 0x01]),
    'TypeOrMethodDef': (1, [0x02, 0x06]),
}

# 表 id -> 列描述：'u2'/'u4' 定长；'s'/#Strings、'g'/#GUID、'b'/#Blob 为堆索引；其余为表/编码索引
TABLES = {
    0x00: [('u2',), ('s',), ('g',), ('g',), ('g',)],
    0x01: [('ResolutionScope',), ('s',), ('s',)],
    0x02: [('u4',), ('s',), ('s',), ('TypeDefOrRef',), ('t', 0x04), ('t', 0x06)],
    0x03: [('t', 0x04)],
    0x04: [('u2',), ('s',), ('b',)],
    0x05: [('t', 0x06)],
    0x06: [('u4',), ('u2',), ('u2',), ('s',), ('b',), ('t', 0x08)],
    0x07: [('t', 0x08)],
    0x08: [('u2',), ('u2',), ('s',)],
    0x09: [('t', 0x02), ('TypeDefOrRef',)],
    0x0A: [('MemberRefParent',), ('s',), ('b',)],
    0x0B: [('u2',), ('HasConstant',), ('b',)],
    0x0C: [('HasCustomAttribute',), ('CustomAttributeType',), ('b',)],
    0x0D: [('HasFieldMarshal',), ('b',)],
    0x0E: [('u2',), ('HasDeclSecurity',), ('b',)],
    0x0F: [('u2',), ('u4',), ('t', 0x02)],
    0x10: [('u4',), ('t', 0x04)],
    0x11: [('b',)],
    0x12: [('t', 0x02), ('t', 0x14)],
    0x13: [('t', 0x14)],
    0x14: [('u2',), ('s',), ('TypeDefOrRef',)],
    0x15: [('t', 0x02), ('t', 0x17)],
    0x16: [('t', 0x17)],
    0x17: [('u2',), ('s',), ('b',)],
    0x18: [('u2',), ('t', 0x06), ('HasSemantics',)],
    0x19: [('t', 0x02), ('MethodDefOrRef',), ('MethodDefOrRef',)],
    0x1A: [('s',)],
    0x1B: [('b',)],
    0x1C: [('u2',), ('MemberForwarded',), ('s',), ('t', 0x1A)],
    0x1D: [('u4',), ('t', 0x04)],
    0x1E: [('u4',), ('u4',)],
    0x1F: [('u4',)],
    0x20: [('u4',), ('u2',), ('u2',), ('u2',), ('u2',), ('u4',), ('b',), ('s',), ('s',)],
}


def col_size(col, heap, rc):
    if col[0] in ('u1', 'u2'):
        return int(col[0][1])
    if col[0] == 'u4':
        return 4
    if col[0] == 's':
        return 4 if heap & 0x01 else 2
    if col[0] == 'g':
        return 4 if heap & 0x02 else 2
    if col[0] == 'b':
        return 4 if heap & 0x04 else 2
    if col[0] == 't':
        return 4 if rc.get(col[1], 0) >= 65536 else 2
    bits, tables = CODED[col[0]]
    biggest = max((rc.get(t, 0) for t in tables if t is not None), default=0)
    return 4 if biggest >= (1 << (16 - bits)) else 2


def row_size(t, heap, rc):
    return sum(col_size(c, heap, rc) for c in TABLES[t])


def read_assembly(path):
    b = open(path, 'rb').read()
    pe = u32(b, 0x3C)
    assert b[pe:pe + 4] == b'PE\0\0', 'not a PE file'
    nsec = u16(b, pe + 6)
    optsize = u16(b, pe + 20)
    opt = pe + 24
    dd = opt + (96 if u16(b, opt) == 0x10B else 112)
    cli_rva = u32(b, dd + 14 * 8)
    sec = opt + optsize
    sections = [(u32(b, sec + i * 40 + 12), u32(b, sec + i * 40 + 8),
                 u32(b, sec + i * 40 + 20), u32(b, sec + i * 40 + 16)) for i in range(nsec)]
    cli = rva_to_off(sections, cli_rva)
    md = rva_to_off(sections, u32(b, cli + 8))

    vlen = u32(b, md + 12)
    p = md + 16 + vlen
    p += 2
    nstreams = u16(b, p)
    p += 2
    base = p
    streams = {}
    for _ in range(nstreams):
        off, size = u32(b, p), u32(b, p + 4)
        hp = p + 8
        end = b.index(b'\0', hp)
        streams[b[hp:end].decode()] = (md + off, size)
        p = base + ((end + 1 - base + 3) & ~3)

    strings = streams['#Strings'][0]
    tbl = streams.get('#~', streams.get('#-'))[0]
    heap = b[tbl + 6]
    valid = struct.unpack_from('<Q', b, tbl + 8)[0]
    rc = {}
    p = tbl + 24
    for i in range(64):
        if valid >> i & 1:
            rc[i] = u32(b, p)
            p += 4
    off = p
    for t in range(0x20):
        if t in rc:
            off += rc[t] * row_size(t, heap, rc)

    # 按列宽通用定位 Assembly 表各列（Name 前有 PublicKey blob 索引，不可硬编码偏移）
    coloff, c = {}, off
    for col in TABLES[0x20]:
        coloff[col[0]] = c
        c += col_size(col, heap, rc)
    read_idx = lambda o: u32(b, o) if heap & 1 else u16(b, o)
    nm = b[strings + read_idx(coloff['s']):].split(b'\0', 1)[0].decode()
    ver = struct.unpack_from('<HHHH', b, off + 4)
    return nm, ver


if __name__ == '__main__':
    for path in sys.argv[1:]:
        nm, v = read_assembly(path)
        print(f'{nm} {v[0]}.{v[1]}.{v[2]}.{v[3]}   <- {path}')
