# -*- coding: utf-8 -*-
"""
Centralized global path and URL loader for GeoStudio Python modules.
Reads from Config/paths.json with built-in defaults as fallback.
"""

import json
import os

_DEFAULTS = {
    "qgis": {
        "roots": [
            r"C:\Program Files\QGIS 3.40.14",
            r"C:\Program Files\QGIS 3.38",
            r"C:\Program Files\QGIS 3.36",
            r"C:\Program Files\QGIS 3.34",
            r"C:\Program Files\QGIS 3.28",
            r"C:\OSGeo4W",
        ],
        "defaultRoot": r"C:\Program Files\QGIS 3.40.14",
        "shareProjRelative": r"share\proj",
        "shareGdalRelative": r"share\gdal",
        "grassRelative": r"apps\grass\grass84",
        "grassGlobPatterns": [
            r"C:\Program Files\QGIS *\apps\grass\grass*",
            r"C:\OSGeo4W*\apps\grass\grass*",
        ],
    },
    "externalTools": {
        "globalMapperExe": r"C:\Program Files\GlobalMapper23.0_64bit\global_mapper.exe",
        "whiteboxCandidates": [
            r"~\AppData\Local\Programs\Python\Python311\Lib\site-packages\whitebox\whitebox_tools.exe",
            r"C:\Users\pc\AppData\Local\Programs\Python\Python311\Lib\site-packages\whitebox\whitebox_tools.exe",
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

QGIS_ROOTS: tuple[str, ...] = tuple(_CFG["qgis"]["roots"])
QGIS_DEFAULT_ROOT: str = _CFG["qgis"]["defaultRoot"]
QGIS_PROJ_DIR: str = os.path.join(QGIS_DEFAULT_ROOT, _CFG["qgis"].get("shareProjRelative", r"share\proj"))
QGIS_GRASS_DIR: str = os.path.join(QGIS_DEFAULT_ROOT, _CFG["qgis"].get("grassRelative", r"apps\grass\grass84"))
GRASS_GLOB_PATTERNS: tuple[str, ...] = tuple(_CFG["qgis"].get("grassGlobPatterns", _DEFAULTS["qgis"]["grassGlobPatterns"]))

GLOBAL_MAPPER_EXE: str = _CFG["externalTools"]["globalMapperExe"]
WHITEBOX_CANDIDATES: tuple[str, ...] = tuple(
    os.path.expanduser(p) for p in _CFG["externalTools"].get("whiteboxCandidates", _DEFAULTS["externalTools"]["whiteboxCandidates"])
)

FALLBACK_PYTHON_ENGINE_DIR: str = _CFG["python"]["fallbackEngineDir"]
DUPLICACY_APP_DIR: str = _CFG["python"]["duplicacyAppDir"]
