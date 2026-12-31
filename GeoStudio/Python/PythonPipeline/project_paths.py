# -*- coding: utf-8 -*-
"""
Centralized global path and URL loader for GeoStudio Python modules.
Reads from Config/paths.json with built-in defaults as fallback.
"""

import json
import os

_DEFAULTS = {
    "externalTools": {
        "globalMapperExe": r"C:\Program Files\GlobalMapper23.0_64bit\global_mapper.exe",
        "whiteboxCandidates": [
            r"%LOCALAPPDATA%\Programs\Python\Python311\Lib\site-packages\whitebox\whitebox_tools.exe",
            r"~\AppData\Local\Programs\Python\Python311\Lib\site-packages\whitebox\whitebox_tools.exe",
        ],
    },
    "python": {
        "duplicacyAppDir": r"D:\DUPLICACY\GeoStudio\app",
        "fallbackEngineDir": r"D:\GEO MAP\GeoStudio\PythonEngine",
    },
}


def _find_paths_json() -> str | None:
    search = os.path.dirname(os.path.abspath(__file__))
    for _ in range(6):
        cand = os.path.join(search, "Config", "paths.json")
        if os.path.isfile(cand):
            return cand
        parent = os.path.dirname(search)
        if parent == search:
            break
        search = parent
    return None


def _load_config() -> dict:
    cfg = json.loads(json.dumps(_DEFAULTS))
    path = _find_paths_json()
    if not path:
        return cfg
    try:
        with open(path, "r", encoding="utf-8") as f:
            loaded = json.load(f)
        if isinstance(loaded, dict):
            for section, values in loaded.items():
                if isinstance(values, dict) and isinstance(cfg.get(section), dict):
                    cfg[section].update(values)
                else:
                    cfg[section] = values
    except Exception:
        pass
    return cfg


_CFG = _load_config()

GLOBAL_MAPPER_EXE: str = _CFG["externalTools"]["globalMapperExe"]
WHITEBOX_CANDIDATES: tuple[str, ...] = tuple(
    os.path.expandvars(os.path.expanduser(p)) for p in _CFG["externalTools"].get("whiteboxCandidates", _DEFAULTS["externalTools"]["whiteboxCandidates"])
)

FALLBACK_PYTHON_ENGINE_DIR: str = _CFG["python"]["fallbackEngineDir"]
DUPLICACY_APP_DIR: str = _CFG["python"]["duplicacyAppDir"]

# Non-QGIS compatibility aliases for previously-installed plugins in %LOCALAPPDATA%\GeoStudio\Plugins
_LOCAL_APP = os.environ.get("LOCALAPPDATA") or os.path.join(os.path.expanduser("~"), "AppData", "Local")
GRASS_GLOB_PATTERNS: tuple[str, ...] = ()
QGIS_GRASS_DIR: str = os.path.join(_LOCAL_APP, "GeoStudio", "grass84")
QGIS_PROJ_DIR: str = os.environ.get("PROJ_DATA") or os.environ.get("PROJ_LIB") or ""
