"""Print the Font and AssetBundle objects of a bundle (type tree fields, large arrays summarized)."""
import sys

import UnityPy

env = UnityPy.load(sys.argv[1])


def short(v):
    if isinstance(v, (bytes, bytearray)):
        return f"<{len(v)} bytes>"
    if isinstance(v, list):
        return f"[{len(v)} items] " + (repr(v[:3])[:300] if v else "")
    if isinstance(v, dict):
        return {k: short(x) for k, x in v.items()}
    return v


for f in env.files.values():
    print("file", type(f).__name__, getattr(f, "name", ""))
for obj in env.objects:
    if obj.type.name in ("Font", "AssetBundle"):
        tree = obj.read_typetree()
        print("==", obj.type.name, obj.path_id, obj.assets_file.name, "serialized_type has tree:", obj.serialized_type.node is not None if obj.serialized_type else None)
        for k, v in tree.items():
            print("  ", k, short(v))
cab = next(iter(env.objects)).assets_file
print("externals:", [e.path for e in cab.externals])
print("unity version:", cab.unity_version, "types:", len(cab.types))
