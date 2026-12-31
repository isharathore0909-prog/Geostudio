# -*- coding: utf-8 -*-
"""
Centralized GeoStudio managed engine, GDAL, PROJ, PDAL, AI, and GRASS environment discovery.
Single source of truth for Python-side environment configuration without requiring QGIS.
"""

import json
import os
import shutil
import sys
from pathlib import Path


def get_geostudio_root() -> Path:
    """Return %LOCALAPPDATA%\\GeoStudio (or platform equivalent)."""
    local_app = os.environ.get("LOCALAPPDATA") or os.path.join(os.path.expanduser("~"), "AppData", "Local")
    return Path(local_app) / "GeoStudio"


def get_env_root(pack_name: str) -> Path:
    """Return the managed micromamba environment directory for a pack."""
    return get_geostudio_root() / "env" / pack_name


def get_core_environment() -> Path | None:
    """Return the managed core Python environment prefix if present."""
    env_dir = get_env_root("core")
    return env_dir if (env_dir / "python.exe").is_file() else None


def get_lidar_environment() -> Path | None:
    """Return the managed LiDAR (PDAL) environment prefix if present."""
    env_dir = get_env_root("lidar")
    if (env_dir / "Library" / "bin" / "pdal.exe").is_file() or (env_dir / "python.exe").is_file():
        return env_dir
    return None


def get_ai_environment() -> Path | None:
    """Return the managed AI (PyTorch) Python executable path if present."""
    py = get_env_root("ai") / "python.exe"
    return py if py.is_file() else None


def get_grass_root() -> Path | None:
    """Return the standalone GRASS GIS 8.4 directory if present."""
    candidates: list[Path] = []
    env_grass = os.environ.get("GEO_GRASS_ROOT")
    if env_grass:
        candidates.append(Path(env_grass))

    candidates.append(get_geostudio_root() / "grass84")

    # Also check bundled Python\grass84 relative to PythonEngine
    here = Path(__file__).resolve()
    for parent in here.parents:
        cand = parent / "Python" / "grass84"
        if cand.is_dir():
            candidates.append(cand)
            break

    for root in candidates:
        if root.is_dir() and (root / "bin" / "r.watershed.exe").is_file():
            return root
    return None


def _prepend_env_path(env: dict, directory: Path) -> None:
    if not directory.is_dir():
        return
    d_str = str(directory)
    cur = env.get("PATH", "")
    parts = cur.split(os.pathsep) if cur else []
    if d_str not in parts:
        env["PATH"] = d_str + (os.pathsep + cur if cur else "")


def _find_maxrev_fallback() -> tuple[Path | None, Path | None]:
    """Locate C# MaxRev.Gdal PROJ/GDAL data directories as a validated fallback."""
    search = Path(__file__).resolve().parent
    for _ in range(7):
        proj_dir = search / "runtimes" / "win-x64" / "native" / "maxrev.gdal.core.libshared"
        gdal_dir = search / "runtimes" / "any" / "native" / "gdal-data"
        if (proj_dir / "proj.db").is_file() or gdal_dir.is_dir():
            return (proj_dir if (proj_dir / "proj.db").is_file() else None, gdal_dir if gdal_dir.is_dir() else None)
        if search.parent == search:
            break
        search = search.parent
    return None, None


def configure_gdal_environment(add_dll_dirs: bool = True) -> str | None:
    """
    Configure PATH, DLL directories, PROJ_DATA/PROJ_LIB, and GDAL_DATA
    using the active managed Python/conda environment (or validated fallbacks).
    """
    # 1. Active Python prefix (e.g. %LOCALAPPDATA%\GeoStudio\env\core or custom venv)
    prefixes: list[Path] = [Path(sys.prefix)]
    core_env = get_core_environment()
    if core_env and core_env not in prefixes:
        prefixes.append(core_env)

    configured_root: str | None = None
    for prefix in prefixes:
        lib_bin = prefix / "Library" / "bin"
        if lib_bin.is_dir():
            if add_dll_dirs and hasattr(os, "add_dll_directory"):
                try:
                    os.add_dll_directory(str(lib_bin))
                except Exception:
                    pass
            _prepend_env_path(os.environ, lib_bin)
            configured_root = configured_root or str(prefix)

        proj_dir = prefix / "Library" / "share" / "proj"
        if proj_dir.is_dir() and (proj_dir / "proj.db").is_file():
            os.environ["PROJ_DATA"] = str(proj_dir)
            os.environ["PROJ_LIB"] = str(proj_dir)
            configured_root = configured_root or str(prefix)

        gdal_dir = prefix / "Library" / "share" / "gdal"
        if gdal_dir.is_dir():
            os.environ["GDAL_DATA"] = str(gdal_dir)
            configured_root = configured_root or str(prefix)

    # 2. Fallback to MaxRev.Gdal data only if PROJ/GDAL env vars are still unset
    if not os.environ.get("PROJ_DATA") or not os.environ.get("GDAL_DATA"):
        maxrev_proj, maxrev_gdal = _find_maxrev_fallback()
        if maxrev_proj and not os.environ.get("PROJ_DATA"):
            os.environ["PROJ_DATA"] = str(maxrev_proj)
            os.environ["PROJ_LIB"] = str(maxrev_proj)
        if maxrev_gdal and not os.environ.get("GDAL_DATA"):
            os.environ["GDAL_DATA"] = str(maxrev_gdal)

    return configured_root


def configure_grass_environment(grass_root: Path | None = None) -> dict[str, str]:
    """Return environment variables for running standalone GRASS GIS 8.4."""
    root = grass_root or get_grass_root()
    if root is None:
        return {}

    addon_base = Path(os.environ.get("APPDATA", os.path.expanduser("~"))) / "GRASS8" / "addons"
    env_vars: dict[str, str] = {
        "GISBASE": str(root),
        "GRASS_ADDON_BASE": str(addon_base),
        "GRASS_PYTHON": sys.executable,
    }

    proj_dir = root / "proj"
    if proj_dir.is_dir():
        env_vars["PROJ_DATA"] = str(proj_dir)
        env_vars["PROJ_LIB"] = str(proj_dir)

    gdal_dir = root / "gdal_data"
    if gdal_dir.is_dir():
        env_vars["GDAL_DATA"] = str(gdal_dir)

    return env_vars


def find_pdal_executable() -> str | None:
    """Locate pdal.exe in the managed LiDAR environment or on PATH."""
    lidar_env = get_lidar_environment()
    if lidar_env:
        cand = lidar_env / "Library" / "bin" / "pdal.exe"
        if cand.is_file():
            return str(cand)

    found = shutil.which("pdal")
    if found:
        return found

    return None


def get_lidar_subprocess_env(base_env: dict | None = None) -> dict:
    """Return a clean subprocess environment for PDAL using env\\lidar\\Library."""
    env = (base_env or os.environ).copy()
    lidar_env = get_lidar_environment()
    if not lidar_env:
        return env

    lib_bin = lidar_env / "Library" / "bin"
    if lib_bin.is_dir():
        _prepend_env_path(env, lib_bin)

    proj_dir = lidar_env / "Library" / "share" / "proj"
    if proj_dir.is_dir():
        env["PROJ_DATA"] = str(proj_dir)
        env["PROJ_LIB"] = str(proj_dir)

    gdal_dir = lidar_env / "Library" / "share" / "gdal"
    if gdal_dir.is_dir():
        env["GDAL_DATA"] = str(gdal_dir)

    return env
