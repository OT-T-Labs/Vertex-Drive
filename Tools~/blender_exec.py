"""Runs a Python file inside an open Blender through the Blender MCP add-on's socket (port 9876):
    python blender_exec.py <script.py> [--set NAME=VALUE ...] [--port 9876]
Each --set becomes a global of the script (NAME = 'VALUE'; true / false and numbers are converted), e.g.
    python blender_exec.py blender_vehicles_import.py --set VD_BODIES=C:/work/bodies.json
Prints Blender's JSON reply (status, stdout). The .blend is not saved."""
import sys, json, socket

args = sys.argv[1:]
if not args:
    raise SystemExit(__doc__)
path, sets, port = args[0], {}, 9876
i = 1
while i < len(args):
    if args[i] == "--set" and i + 1 < len(args):
        k, _, v = args[i + 1].partition("=")
        if v.lower() in ("true", "false"):
            v = v.lower() == "true"
        else:
            try:
                v = float(v) if "." in v else int(v)
            except ValueError:
                pass
        sets[k] = v
        i += 2
    elif args[i] == "--port" and i + 1 < len(args):
        port = int(args[i + 1])
        i += 2
    else:
        i += 1
code = "".join("%s = %r\n" % (k, v) for k, v in sets.items()) + open(path, encoding="utf-8").read()
s = socket.create_connection(("127.0.0.1", port), timeout=240)
s.sendall(json.dumps({"type": "execute", "code": code, "strict_json": True}).encode() + b"\0")
buf = b""
while not buf.endswith(b"\0"):
    chunk = s.recv(65536)
    if not chunk:
        break
    buf += chunk
s.close()
print(buf.rstrip(b"\0").decode("utf-8", "replace")[:8000])
