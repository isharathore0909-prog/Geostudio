# -*- coding: utf-8 -*-
"""
Centralized QGIS, GDAL, PROJ, and PDAL environment configuration.
"""

import json
import os
import sys
import shutil


def _load_qgis_roots() -> tuple[str, ...]:
    fallback = (
        r"C:\Program Files\QGIS 3.40.14",
        r"C:\OSGeo4W",
    )
    search = os.path.dirname(os.path.abspath(__file__))
    for _ in range(6):
        cand = os.path.join(search, "Config", "paths.json")
        if os.path.isfile(cand):
            try:
                with open(cand, "r", encoding="utf-8") as f:
                    data = json.load(f)
                roots = data.get("qgis", {}).get("roots")
                if isinstance(roots, list) and roots:
                    return tuple(roots)
            except Exception:
                pass
            break
        parent = os.path.dirname(search)
        if parent == search:
            break
        search = parent
    return fallback


DEFAULT_QGIS_ROOTS = _load_qgis_roots()


def find_qgis_root() -> str | None:
    """Return the first existing QGIS installation root directory."""
    env_root = os.environ.get("QGIS_PREFIX_PATH") or os.environ.get("OSGEO4W_ROOT")
    if env_root and os.path.isdir(env_root):
        return env_root
    for root in DEFAULT_QGIS_ROOTS:
        if os.path.isdir(root):
            return root
    return None


def configure_proj_gdal_env(add_qgis_plugins: bool = True) -> str | None:
    """
    Configure PATH, DLL directories, PROJ_LIB/PROJ_DATA, GDAL_DATA, and optional QGIS plugins path.
    Returns the detected QGIS root directory (or None).
    """
    qgis_root = find_qgis_root()
    if not qgis_root:
        return None

    for sub in ("bin", os.path.join("apps", "qgis-ltr", "bin")):
        bin_dir = os.path.join(qgis_root, sub)
        if os.path.isdir(bin_dir):
            if hasattr(os, "add_dll_directory"):
                try:
                    os.add_dll_directory(bin_dir)
                except Exception:
                    pass
            cur_path = os.environ.get("PATH", "")
            if bin_dir not in cur_path:
                os.environ["PATH"] = bin_dir + os.pathsep + cur_path

    for sub in (
        os.path.join("share", "proj"),
        os.path.join("apps", "proj", "share", "proj"),
    ):
        proj_dir = os.path.join(qgis_root, sub)
        if os.path.isdir(proj_dir):
            os.environ["PROJ_LIB"] = proj_dir
            os.environ["PROJ_DATA"] = proj_dir
            break

    gdal_dir = os.path.join(qgis_root, "share", "gdal")
    if os.path.isdir(gdal_dir):
        os.environ["GDAL_DATA"] = gdal_dir

    if add_qgis_plugins:
        plugins_dir = os.path.join(qgis_root, "apps", "qgis-ltr", "python", "plugins")
        if os.path.isdir(plugins_dir) and plugins_dir not in sys.path:
            sys.path.insert(1, plugins_dir)

    return qgis_root


def get_qgis_subprocess_env(base_env: dict | None = None) -> dict:
    """Return an environment dict with QGIS bin and PROJ/GDAL paths prepended."""
    env = (base_env or os.environ).copy()
    qgis_root = find_qgis_root()
    if not qgis_root:
        return env

    extra_bins = [
        os.path.join(qgis_root, "bin"),
        os.path.join(qgis_root, "apps", "qgis-ltr", "bin"),
    ]
    existing_bins = [b for b in extra_bins if os.path.isdir(b)]
    if existing_bins:
        env["PATH"] = os.pathsep.join(existing_bins) + os.pathsep + env.get("PATH", "")

    for sub in (
        os.path.join("share", "proj"),
        os.path.join("apps", "proj", "share", "proj"),
    ):
        proj_dir = os.path.join(qgis_root, sub)
        if os.path.isdir(proj_dir):
            env["PROJ_LIB"] = proj_dir
            env["PROJ_DATA"] = proj_dir
            break

    gdal_dir = os.path.join(qgis_root, "share", "gdal")
    if os.path.isdir(gdal_dir):
        env["GDAL_DATA"] = gdal_dir

    return env


def find_pdal_executable() -> str | None:
    """Locate pdal.exe on PATH or inside the QGIS installation."""
    found = shutil.which("pdal")
    if found:
        return found
    qgis_root = find_qgis_root()
    if qgis_root:
        cand = os.path.join(qgis_root, "bin", "pdal.exe")
        if os.path.isfile(cand):
            return cand
    return None
