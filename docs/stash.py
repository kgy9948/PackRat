#!/usr/bin/env python3
"""Restores a file from PackRat pieces (.stash) without PackRat.   python3 stash.py <piece or folder>... [-o folder]
Needs Python 3.8 and nothing else. The format is described in STASH.md. MIT License, NAMU.LABS"""
import hashlib, os, struct, sys, zlib

HEAD = 1024
EXP, LOG = [0] * 512, [0] * 256
x = 1
for i in range(255):
    EXP[i] = EXP[i + 255] = x; LOG[x] = i; x <<= 1
    if x > 255: x ^= 0x11D
mul = lambda a, b: EXP[LOG[a] + LOG[b]] if a and b else 0
inv = lambda a: EXP[255 - LOG[a]]

def header(h):
    if len(h) < HEAD or h[:8] != b"PACKRAT\x1a" or zlib.crc32(h[:HEAD - 4]) != struct.unpack_from("<I", h, HEAD - 4)[0] or h[8] != 1: return None
    n = struct.unpack_from("<H", h, 88)[0]
    return dict(k=h[10], m=h[11], i=h[12], id=h[16:32], size=struct.unpack_from("<q", h, 32)[0], block=struct.unpack_from("<i", h, 40)[0], sha=h[48:80], time=struct.unpack_from("<q", h, 80)[0], name=h[90:90 + n].decode("utf-8"))

def piece(path):
    with open(path, "rb") as f:
        p = header(f.read(HEAD))
        if not p and os.path.getsize(path) >= 2 * HEAD: f.seek(-HEAD, 2); p = header(f.read(HEAD))   # copy at the end
    if p: p["path"] = path
    return p

def solve(rows, k):   # inverse of a k x k matrix over GF(2^8)
    a = [r[:] + [int(i == j) for j in range(k)] for i, r in enumerate(rows)]
    for c in range(k):
        p = next(r for r in range(c, k) if a[r][c]); a[c], a[p] = a[p], a[c]; v = inv(a[c][c]); a[c] = [mul(x, v) for x in a[c]]
        for r in range(k):
            if r != c and a[r][c]: m = a[r][c]; a[r] = [x ^ mul(m, y) for x, y in zip(a[r], a[c])]
    return [r[k:] for r in a]

def main(args):
    out = "."
    if "-o" in args: i = args.index("-o"); out = args[i + 1]; del args[i:i + 2]
    files = [f for a in args for f in ([os.path.join(a, n) for n in sorted(os.listdir(a))] if os.path.isdir(a) else [a]) if os.path.isfile(f)]
    found = [p for p in map(piece, files) if p]
    if not found: sys.exit("no PackRat pieces")
    first = found[0]; ps = {p["i"]: p for p in found if p["id"] == first["id"]}; k, block, size = first["k"], first["block"], first["size"]
    if len(ps) < k: sys.exit("%d pieces needed, %d found" % (k, len(ps)))
    row = lambda i: [int(i == j) if i < k else inv(i ^ j) for j in range(k)]
    fs = {i: open(p["path"], "rb") for i, p in sorted(ps.items())}; to = os.path.join(out, os.path.basename(first["name"].replace("\\", "/"))); sha = hashlib.sha256(); left = size; cache = {}; tabs = {}
    if os.path.exists(to): sys.exit(to + " already exists")
    with open(to + ".part", "wb") as o:
        for s in range(-(-size // (k * block))):
            good = {}
            for i, f in fs.items():
                f.seek(HEAD + s * (block + 4)); b = f.read(block + 4)
                if len(b) == block + 4 and zlib.crc32(b[:block]) == struct.unpack_from("<I", b, block)[0]: good[i] = b[:block]
                if len(good) == k: break
            if len(good) < k: sys.exit("too much damage near byte %d" % (s * k * block))
            have = tuple(good)
            if have not in cache: cache[have] = solve([row(i) for i in have], k)
            for j in range(k):
                if j in good: d = good[j]
                else:
                    acc = 0
                    for c, i in zip(cache[have][j], have):
                        if c: acc ^= int.from_bytes(good[i].translate(tabs.setdefault(c, bytes(mul(c, v) for v in range(256)))), "little")
                    d = acc.to_bytes(block, "little")
                d = d[:min(left, block)]; left -= len(d); o.write(d); sha.update(d)
    if sha.digest() != first["sha"]: sys.exit("the restored file does not match, see " + to + ".part")
    os.replace(to + ".part", to); os.utime(to, (first["time"],) * 2); print(to)

if __name__ == "__main__": main(sys.argv[1:])
