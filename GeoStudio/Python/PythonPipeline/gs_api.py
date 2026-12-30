# -*- coding: utf-8 -*-
"""
GeoStudio Python Console SDK (`gs`)
Provides an easy-to-use, batteries-included API for interacting with GeoStudio
layers, map view, and 100+ built-in geospatial algorithms.
"""

import os
import sys
import json
import types
from typing import Any, Callable, Dict, List, Optional


class LayerProxy:
    """Lightweight handle to a layer currently loaded in GeoStudio."""

    def __init__(self, info: Dict[str, Any], emit_action: Callable[[Dict[str, Any]], None]):
        self._info = dict(info)
        self._emit = emit_action

    @property
    def id(self) -> str:
        return str(self._info.get("id", ""))

    @property
    def name(self) -> str:
        return str(self._info.get("name", ""))

    @property
    def path(self) -> str:
        return str(self._info.get("path", ""))

    @property
    def type(self) -> str:
        return str(self._info.get("type", ""))

    @property
    def crs(self) -> str:
        return str(self._info.get("crs", "EPSG:4326"))

    @property
    def bounds(self) -> Optional[List[float]]:
        return self._info.get("bounds")

    @property
    def feature_count(self) -> int:
        return int(self._info.get("featureCount", 0))

    @property
    def fields(self) -> List[str]:
        return list(self._info.get("fields") or [])

    @property
    def visible(self) -> bool:
        return bool(self._info.get("visible", True))

    def zoom(self) -> None:
        """Zoom the map canvas to this layer's extent."""
        self._emit({"action": "zoomTo", "layerId": self.id})

    def show(self) -> None:
        """Make this layer visible on the map."""
        self._info["visible"] = True
        self._emit({"action": "setLayerVisible", "layerId": self.id, "visible": True})

    def hide(self) -> None:
        """Hide this layer on the map."""
        self._info["visible"] = False
        self._emit({"action": "setLayerVisible", "layerId": self.id, "visible": False})

    def remove(self) -> None:
        """Remove this layer from GeoStudio."""
        self._emit({"action": "removeLayer", "layerId": self.id})

    def to_dict(self) -> Dict[str, Any]:
        return dict(self._info)

    def __fspath__(self) -> str:
        return self.path

    def __str__(self) -> str:
        return self.path or self.name

    def __repr__(self) -> str:
        extra = f", {self.feature_count} features" if self.type == "Vector" and self.feature_count else ""
        return f"<Layer '{self.name}' ({self.type}{extra})>"


class GeoStudioAPI:
    """Main `gs` object exposed inside the GeoStudio Python Console."""

    def __init__(self, emit_event: Callable[[Dict[str, Any]], None]):
        self._emit_event = emit_event
        self._raw_layers: List[Dict[str, Any]] = []

    def _update_layers(self, layers_data: List[Dict[str, Any]]) -> None:
        self._raw_layers = list(layers_data or [])

    def _emit_ui(self, payload: Dict[str, Any]) -> None:
        self._emit_event({"type": "ui_action", "payload": payload})

    @property
    def layers(self) -> List[LayerProxy]:
        """All layers currently loaded in GeoStudio (top to bottom)."""
        return [LayerProxy(item, self._emit_ui) for item in self._raw_layers]

    @property
    def active(self) -> Optional[LayerProxy]:
        """The top/active layer in GeoStudio, or None if no layers are loaded."""
        if not self._raw_layers:
            return None
        return LayerProxy(self._raw_layers[0], self._emit_ui)

    def layer(self, name_or_index: Any) -> Optional[LayerProxy]:
        """Find a loaded layer by index (0-based) or name (case-insensitive, exact then partial match)."""
        all_layers = self.layers
        if isinstance(name_or_index, int):
            if 0 <= name_or_index < len(all_layers):
                return all_layers[name_or_index]
            raise IndexError(f"Layer index {name_or_index} out of range (0..{len(all_layers) - 1}).")

        query = str(name_or_index).strip().lower()
        for lyr in all_layers:
            if lyr.name.lower() == query or lyr.id.lower() == query:
                return lyr
        for lyr in all_layers:
            if query in lyr.name.lower():
                return lyr
        return None

    def add(self, path: Any, name: Optional[str] = None) -> None:
        """Load a raster, vector, or LiDAR file onto the GeoStudio map."""
        file_path = os.fspath(path)
        if not os.path.exists(file_path):
            raise FileNotFoundError(f"File not found: {file_path}")
        self._emit_ui({"action": "addLayer", "path": os.path.abspath(file_path), "name": name})

    def remove(self, layer_or_name: Any) -> None:
        """Remove a layer from GeoStudio."""
        lyr = layer_or_name if isinstance(layer_or_name, LayerProxy) else self.layer(layer_or_name)
        if lyr is None:
            raise ValueError(f"Layer not found: {layer_or_name}")
        lyr.remove()

    def zoom(self, layer_or_name: Any = None) -> None:
        """Zoom to a specific layer, or zoom to full extent if omitted."""
        if layer_or_name is None:
            self._emit_ui({"action": "zoomFull"})
            return
        lyr = layer_or_name if isinstance(layer_or_name, LayerProxy) else self.layer(layer_or_name)
        if lyr is None:
            raise ValueError(f"Layer not found: {layer_or_name}")
        lyr.zoom()

    def show(self, layer_or_name: Any) -> None:
        """Show a layer on the map."""
        lyr = layer_or_name if isinstance(layer_or_name, LayerProxy) else self.layer(layer_or_name)
        if lyr is None:
            raise ValueError(f"Layer not found: {layer_or_name}")
        lyr.show()

    def hide(self, layer_or_name: Any) -> None:
        """Hide a layer on the map."""
        lyr = layer_or_name if isinstance(layer_or_name, LayerProxy) else self.layer(layer_or_name)
        if lyr is None:
            raise ValueError(f"Layer not found: {layer_or_name}")
        lyr.hide()

    def status(self, message: str) -> None:
        """Update the GeoStudio status bar text."""
        self._emit_ui({"action": "setStatus", "message": str(message)})

    @property
    def tasks(self) -> List[str]:
        """List all available GeoStudio pipeline algorithm task names."""
        import pipeline_bridge
        return sorted(pipeline_bridge.TASK_MODULE_MAP.keys())

    def run(
        self,
        task: str,
        input: Any = None,
        output: Any = None,
        mode: Optional[str] = None,
        param1: Any = None,
        param2: Any = None,
        auto_add: bool = True,
        **kwargs: Any,
    ) -> Dict[str, Any]:
        """
        Run a GeoStudio pipeline algorithm directly in-process.

        Examples:
            gs.run("terrain", input=gs.active, output="slope.tif", mode="slope")
            gs.run("vector_geoprocessing", input=gs.layer("roads"), output="buf.geojson", mode="buffer", distance=50)
        """
        import common
        import pipeline_bridge

        allowed, owner_id, err_msg = pipeline_bridge._check_plugin_task_allowed(task)
        if not allowed:
            raise RuntimeError(err_msg)

        runner = pipeline_bridge._get_task_runner(task, owner_id=owner_id)
        if runner is None:
            available = ", ".join(self.tasks[:12]) + ", ..."
            raise ValueError(f"Unknown task '{task}'. Available tasks: {available}")

        input_path = os.fspath(input) if input is not None else None
        output_path = os.fspath(output) if output is not None else None

        if kwargs and param1 is None:
            param1 = json.dumps(kwargs)
        elif isinstance(param1, dict):
            param1 = json.dumps(param1)
        if isinstance(param2, dict):
            param2 = json.dumps(param2)

        args = types.SimpleNamespace(
            task=task,
            input=input_path,
            output=output_path,
            mode=mode,
            param1=param1,
            param2=param2,
        )

        captured: Dict[str, Any] = {"ok": True, "data": {}, "error": ""}

        orig_progress = common.report_progress
        orig_result = common.report_result

        def _on_progress(percent: int, message: str = "") -> None:
            self._emit_event({"type": "progress", "percent": int(percent), "message": str(message)})

        def _on_result(success: bool, data: dict, error_msg: str = "") -> None:
            captured["ok"] = bool(success)
            captured["data"] = data or {}
            captured["error"] = str(error_msg or "")

        common.report_progress = _on_progress
        common.report_result = _on_result
        try:
            runner(args)
        finally:
            common.report_progress = orig_progress
            common.report_result = orig_result
            self._emit_event({"type": "progress", "percent": 100, "message": ""})

        if not captured["ok"]:
            raise RuntimeError(captured["error"] or f"Task '{task}' failed.")

        if auto_add and output_path and os.path.exists(output_path):
            self.add(output_path)

        return captured["data"]

    def help(self) -> None:
        """Print a quick-reference guide for the GeoStudio Python Console."""
        guide = (
            "GeoStudio Python Console (`gs`) Quick Reference:\n"
            "  gs.layers                  -> List all loaded layers\n"
            "  gs.active                  -> Get the top/active layer\n"
            "  gs.layer('name')           -> Find a layer by name or index\n"
            "  gs.add('path/to/file')     -> Load raster, vector, or LiDAR onto map\n"
            "  gs.zoom('name')            -> Zoom map to layer (or full extent)\n"
            "  gs.show('name') / gs.hide('name')\n"
            "  gs.tasks                   -> List 30+ built-in pipeline tasks\n"
            "  gs.run('task', input=..., output=..., mode=..., **params)\n"
            "  gs.status('Ready')         -> Update GeoStudio status bar\n"
        )
        print(guide)

    def __repr__(self) -> str:
        return f"<GeoStudioAPI: {len(self._raw_layers)} layer(s) loaded. Type gs.help() for commands.>"
