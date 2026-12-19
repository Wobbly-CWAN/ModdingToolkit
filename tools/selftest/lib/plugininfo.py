"""Reads [BepInPlugin(guid, name, version)] attributes out of a plugin DLL without loading it.

Usage: python3 -I plugininfo.py <dll> [guid]
  without guid: prints "guid<TAB>name<TAB>version" for each plugin attribute found (one line each)
  with guid:    prints that plugin's name, or nothing

A custom attribute blob is 01 00, then the constructor's string arguments, each a length-prefixed UTF-8 string, then a
two-byte count of named arguments (00 00). BepInPlugin has three strings; BepInDependency has two (guid, version), so
its blob never parses as three strings ending in a version and 00 00.
"""
import re
import sys

GUID = re.compile(rb"^[A-Za-z0-9_.\-]+$")
VERSION = re.compile(rb"^\d+(\.\d+){0,3}$")


def strings(data, i, n):
    out = []
    for _ in range(n):
        if i >= len(data):
            return None, i
        ln = data[i]
        if ln >= 128 or ln == 0:   # short strings only; a zero length isn't a BepInPlugin argument
            return None, i
        s = data[i + 1:i + 1 + ln]
        if len(s) != ln:
            return None, i
        out.append(s)
        i += 1 + ln
    return out, i


def plugins(data):
    found = []
    i = data.find(b"\x01\x00")
    while i >= 0:
        args, j = strings(data, i + 2, 3)
        if args and GUID.match(args[0]) and VERSION.match(args[2]) and data[j:j + 2] == b"\x00\x00":
            try:
                found.append(tuple(a.decode("utf-8") for a in args))
            except UnicodeDecodeError:
                pass
        i = data.find(b"\x01\x00", i + 1)
    seen = []
    for f in found:
        if f not in seen:
            seen.append(f)
    return seen


def main():
    data = open(sys.argv[1], "rb").read()
    ps = plugins(data)
    if len(sys.argv) > 2:
        for g, n, v in ps:
            if g == sys.argv[2]:
                print(n, end="")
                return
        return
    for p in ps:
        print("\t".join(p))


main()
