# -*- coding: utf-8 -*-
"""
GeoStudio Python Pipeline - Shared Utilities & Environment Bootstrap
Configures PythonEngine/PROJ/GDAL paths and standardizes IPC progress/result/option helpers.
"""

import os
import sys
import json
import base64

from project_paths import DUPLICACY_APP_DIR, FALLBACK_PYTHON_ENGINE_DIR

# Priority 1: Use the local PythonEngine in the current project
CURRENT_DIR = os.path.dirname(os.path.abspath(__file__))
_search = CURRENT_DIR
PYTHON_ENGINE_DIR = None
for _ in range(6):
    _cand = os.path.join(_search, "PythonEngine")
    if os.path.isdir(_cand) and os.path.isfile(os.path.join(_cand, "main.py")):
        PYTHON_ENGINE_DIR = _cand
        break
    _search = os.path.dirname(_search)

if not PYTHON_ENGINE_DIR or not os.path.exists(PYTHON_ENGINE_DIR):
    PYTHON_ENGINE_DIR = FALLBACK_PYTHON_ENGINE_DIR

if os.path.exists(PYTHON_ENGINE_DIR) and PYTHON_ENGINE_DIR not in sys.path:
    sys.path.insert(0, PYTHON_ENGINE_DIR)

# Priority 2: Duplicacy fallback
APP_DIR = DUPLICACY_APP_DIR
if os.path.exists(APP_DIR) and APP_DIR not in sys.path:
    sys.path.insert(2, APP_DIR)

try:
    from core.shared.geo_env import configure_gdal_environment
    configure_gdal_environment(add_dll_dirs=True)
except Exception:
    pass


def report_progress(percent: int, message: str = ""):
    """Emits IPC progress indicator to host .NET process."""
    print(f"PROGRESS:{percent}:{message}", flush=True)


def report_result(success: bool, data: dict, error_msg: str = ""):
    """Emits serialized JSON result payload to host .NET process."""
    payload = {"status": "ok" if success else "error", "data": data, "error": error_msg}
    print("RESULT:" + json.dumps(payload), flush=True)


def parse_json_param(raw_param: str | None, default: dict | None = None) -> dict:
    """Parse a JSON or 'b64:'-prefixed base64 JSON parameter string into a dict."""
    fallback = {} if default is None else dict(default)
    if not raw_param:
        return fallback
    try:
        text = raw_param.strip()
        if text.startswith("b64:"):
            text = base64.b64decode(text[4:]).decode("utf-8")
        parsed = json.loads(text)
        return parsed if isinstance(parsed, dict) else fallback
    except Exception:
        return fallback
