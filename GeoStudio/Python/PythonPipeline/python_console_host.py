# -*- coding: utf-8 -*-
"""
GeoStudio Persistent Python Console Host
Runs an interactive Python session communicating with the .NET host via JSON-lines
over stdin/stdout, keeping variables, imports, and `gs` SDK state alive across runs.
"""

import ast
import io
import json
import os
import rlcompleter
import sys
import traceback

# Ensure PythonPipeline directory is on sys.path
SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
if SCRIPT_DIR not in sys.path:
    sys.path.insert(0, SCRIPT_DIR)

# Bootstrap GeoStudio PythonEngine / GDAL / PROJ environment
import common  # noqa: E402
from gs_api import GeoStudioAPI  # noqa: E402

# Keep raw stdio handles for JSON-line IPC so user print() never corrupts the protocol
_IPC_IN = sys.stdin
_IPC_OUT = sys.stdout


def emit(event: dict) -> None:
    """Write a single JSON-line event to the C# host."""
    try:
        line = json.dumps(event, ensure_ascii=False)
        _IPC_OUT.write(line + "\n")
        _IPC_OUT.flush()
    except Exception:
        pass


class _StreamForwarder(io.TextIOBase):
    """Forwards stdout/stderr writes from user code as JSON-line events."""

    def __init__(self, stream_type: str):
        self._stream_type = stream_type

    def write(self, s: str) -> int:
        if s:
            emit({"type": self._stream_type, "text": s})
        return len(s)

    def flush(self) -> None:
        pass


gs = GeoStudioAPI(emit)


def _make_namespace() -> dict:
    return {
        "__name__": "__main__",
        "__doc__": None,
        "gs": gs,
        "os": os,
        "sys": sys,
        "json": json,
    }


_NAMESPACE = _make_namespace()


def _execute_code(code: str, mode: str = "script") -> None:
    """Execute user Python code in the persistent namespace."""
    if not code or not code.strip():
        return

    old_out, old_err = sys.stdout, sys.stderr
    sys.stdout = _StreamForwarder("stdout")
    sys.stderr = _StreamForwarder("stderr")

    try:
        tree = ast.parse(code, filename="<console>", mode="exec")
        if not tree.body:
            return

        # If the final statement is an expression (e.g. `gs.layers` or `1 + 1`),
        # evaluate it and emit its repr() when in REPL mode (or single-expression script).
        last_node = tree.body[-1]
        should_eval_last = isinstance(last_node, ast.Expr) and (
            mode == "repl" or len(tree.body) == 1
        )

        if should_eval_last:
            prefix_body = tree.body[:-1]
            if prefix_body:
                prefix_mod = ast.Module(body=prefix_body, type_ignores=[])
                exec(compile(prefix_mod, "<console>", "exec"), _NAMESPACE)

            expr = ast.Expression(body=last_node.value)
            val = eval(compile(expr, "<console>", "eval"), _NAMESPACE)
            if val is not None:
                _NAMESPACE["_"] = val
                emit({"type": "result", "text": repr(val)})
        else:
            exec(compile(tree, "<console>", "exec"), _NAMESPACE)
    except SyntaxError:
        traceback.print_exc(file=sys.stderr)
    except Exception:
        traceback.print_exc(file=sys.stderr)
    finally:
        sys.stdout = old_out
        sys.stderr = old_err


def _get_completions(prefix: str, limit: int = 30) -> list:
    """Return autocomplete suggestions for the given prefix."""
    if not prefix:
        return []
    completer = rlcompleter.Completer(_NAMESPACE)
    matches = []
    idx = 0
    while len(matches) < limit:
        match = completer.complete(prefix, idx)
        if match is None:
            break
        if match not in matches:
            matches.append(match)
        idx += 1
    return matches


def main() -> None:
    emit({
        "type": "ready",
        "pythonVersion": sys.version.split()[0],
        "executable": sys.executable,
    })

    for raw_line in _IPC_IN:
        line = raw_line.strip()
        if not line:
            continue

        try:
            cmd = json.loads(line)
        except Exception as ex:
            emit({"type": "stderr", "text": f"[IPC Error] Invalid JSON command: {ex}\n"})
            continue

        action = cmd.get("cmd")
        req_id = cmd.get("id")

        if action == "exec":
            code = cmd.get("code", "")
            mode = cmd.get("mode", "script")
            _execute_code(code, mode=mode)
            emit({"type": "done", "id": req_id})

        elif action == "sync_layers":
            gs._update_layers(cmd.get("layers") or [])

        elif action == "complete":
            prefix = cmd.get("prefix", "")
            items = _get_completions(prefix)
            emit({"type": "completions", "id": req_id, "items": items})

        elif action == "reset":
            layers_backup = list(gs._raw_layers)
            _NAMESPACE.clear()
            _NAMESPACE.update(_make_namespace())
            gs._update_layers(layers_backup)
            emit({"type": "stdout", "text": "Python session reset. Variables cleared.\n"})
            emit({"type": "done", "id": req_id})

        elif action == "exit":
            break


if __name__ == "__main__":
    main()
