# -*- coding: utf-8 -*-
"""
Windows-safe hidden subprocess helpers (prevents console window flashes).
"""

import os
import subprocess


def hidden_startupinfo():
    """Return (startupinfo, creationflags) to suppress console windows on Windows."""
    if os.name != "nt":
        return None, 0
    si = subprocess.STARTUPINFO()
    si.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    si.wShowWindow = subprocess.SW_HIDE
    return si, getattr(subprocess, "CREATE_NO_WINDOW", 0x08000000)


def run_hidden_subprocess(cmd, **kwargs) -> subprocess.CompletedProcess:
    """Run subprocess.run with hidden console window on Windows."""
    si, flags = hidden_startupinfo()
    if si is not None:
        kwargs.setdefault("startupinfo", si)
        kwargs.setdefault("creationflags", flags)
    return subprocess.run(cmd, **kwargs)


def popen_hidden_subprocess(cmd, **kwargs) -> subprocess.Popen:
    """Run subprocess.Popen with hidden console window on Windows."""
    si, flags = hidden_startupinfo()
    if si is not None:
        kwargs.setdefault("startupinfo", si)
        kwargs.setdefault("creationflags", flags)
    return subprocess.Popen(cmd, **kwargs)
