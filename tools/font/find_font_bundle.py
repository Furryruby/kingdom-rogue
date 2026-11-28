"""Scan a folder of Unity bundles for ones holding a Font object; prints object counts so the smallest font-only bundle can be used as a template."""
import os
import sys

import UnityPy

root = sys.argv[1]
found = 0
for name in sorted(os.listdir(root)):
    path = os.path.join(root, name)
    if not name.endswith(".bundle") or os.path.getsize(path) > 40 * 1024 * 1024:
        continue
    try:
        env = UnityPy.load(path)
    except Exception:
        continue
    types = {}
    for obj in env.objects:
        types[obj.type.name] = types.get(obj.type.name, 0) + 1
    if "Font" in types:
        print(os.path.getsize(path), name, types, flush=True)
        found += 1
        if found >= 15:
            break
