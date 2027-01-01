# -*- coding: utf-8 -*-
"""
Centralized global path and URL loader for GeoStudio Python modules.
Reads from Config/paths.json with built-in defaults as fallback.
"""

import json
import os

_DEFAULTS = {}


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

# Compatibility exports for installed plugins (e.g. geostudio.hydrology_recharge)
QGIS_PROJ_DIR = str(_CFG.get("qgis", {}).get("proj_dir", ""))
QGIS_GRASS_DIR = str(_CFG.get("qgis", {}).get("grass_dir", ""))
GRASS_GLOB_PATTERNS = list(_CFG.get("qgis", {}).get("grass_glob_patterns", []))
