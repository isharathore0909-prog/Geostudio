# -*- coding: utf-8 -*-
"""
GeoStudio Python Pipeline - Hydrology & Watershed Modeling Tasks
Executes Garbrecht & Martz depression filling, D8 flow direction routing,
topological flow accumulation, Strahler stream networks, and catchment basin delineation
using WhiteboxTools / QGIS hydrology algorithms.
"""

import os
import sys
import json
import time
import numpy as np

from core.shared.geo_env import configure_gdal_environment, get_grass_root

configure_gdal_environment(add_dll_dirs=True)
_proj_data = os.environ.get("PROJ_DATA") or os.environ.get("PROJ_LIB")
if _proj_data and os.path.isdir(_proj_data):
    try:
        from osgeo import osr
        osr.SetPROJSearchPaths([_proj_data])
    except Exception:
        pass
    try:
        import pyproj
        pyproj.datadir.set_data_dir(_proj_data)
    except Exception:
        pass

from common import report_progress, report_result

HEX_PALETTE = [
    "#3b82f6", "#ef4444", "#10b981", "#f59e0b", "#8b5cf6", "#06b6d4",
    "#ec4899", "#84cc16", "#f97316", "#14b8a6", "#6366f1", "#a855f7",
    "#e11d48", "#059669", "#d97706", "#7c3aed", "#0891b2", "#db2777",
    "#65a30d", "#ea580c", "#0d9488", "#4f46e5", "#9333ea", "#be123c",
    "#047857", "#b45309", "#6d28d9", "#0e7490", "#be185d", "#4d7c0f",
    "#c2410c", "#0f766e", "#4338ca", "#7e22ce", "#9f1239", "#065f46",
    "#92400e", "#5b21b6", "#155e75", "#9d174d", "#3f6212", "#9a3412",
    "#115e59", "#3730a3", "#6b21a8", "#881337", "#064e3b", "#78350f",
    "#4c1d95", "#164e63", "#831843", "#365314", "#7c2d12", "#134e4a",
    "#312e81", "#581c87", "#701a75", "#0284c7", "#22c55e", "#eab308",
    "#e879f9", "#38bdf8", "#4ade80", "#facc15"
]

STREAM_PALETTE = {
    1: "#60a5fa",
    2: "#3b82f6",
    3: "#2563eb",
    4: "#1d4ed8",
    5: "#1e40af",
    6: "#001a99",
    7: "#000066"
}


def task_watershed(args):
    """
    GeoStudio Hydrological Modeling & Drainage Basin Analysis Engine.
    Executes Garbrecht-Martz depression filling, D8 flow direction,
    topological flow accumulation, Strahler stream networks, and
    solid catchment basin delineation matching QGIS and Global Mapper.
    """
    report_progress(5, "Initializing Hydrological Analysis Engine...")
    from osgeo import gdal
    gdal.UseExceptions()

    dem_path = args.input
    if not dem_path or not os.path.exists(dem_path):
        raise FileNotFoundError(f"Input DEM surface not found: {dem_path}")

    mode = (args.mode or "watershed").lower().replace("hydrology:", "")
    if mode not in ("watershed", "stream_network", "flowdir", "flowaccum", "fillsinks"):
        mode = "watershed"

    threshold = 2000
    if args.param1:
        try:
            threshold = int(float(args.param1))
            if threshold <= 0:
                threshold = 2000
        except Exception:
            threshold = 2000

    auto_fill = True
    breach_depressions = False
    smooth_surface = False
    vectorize = True
    output_format = "both"
    min_stream_len = 0.0
    smooth_streams = True
    generate_streams = True
    max_fill_depth = None
    threshold_area_ha = None
    min_basin_area_m2 = None
    engine = "auto"

    if args.param2:
        try:
            opts = json.loads(args.param2)
            if isinstance(opts, dict):
                auto_fill = bool(opts.get("auto_fill", True))
                breach_depressions = bool(opts.get("breach_depressions", False))
                smooth_surface = bool(opts.get("smooth_surface", False))
                vectorize = bool(opts.get("vectorize", True))
                output_format = str(opts.get("format", "both")).lower()
                min_stream_len = float(opts.get("min_stream_len", 0.0))
                smooth_streams = bool(opts.get("smooth_streams", True))
                generate_streams = bool(opts.get("generate_streams", True))
                if opts.get("engine"):
                    engine = str(opts.get("engine")).strip().lower()
                if "max_fill_depth" in opts and opts.get("max_fill_depth") is not None:
                    max_fill_depth = float(opts.get("max_fill_depth"))
                if "threshold_area_ha" in opts and opts.get("threshold_area_ha") is not None:
                    val = float(opts.get("threshold_area_ha"))
                    if val > 0:
                        threshold_area_ha = val
                if "min_basin_area_m2" in opts and opts.get("min_basin_area_m2") is not None:
                    min_basin_area_m2 = float(opts.get("min_basin_area_m2"))
        except Exception:
            pass

    base, ext = os.path.splitext(dem_path)
    out_target = args.output
    if not out_target:
        if mode == "watershed":
            out_target = f"{base}_watershed.geojson" if vectorize else f"{base}_watershed.tif"
        elif mode == "stream_network":
            out_target = f"{base}_streams.tif"
        elif mode == "flowdir":
            out_target = f"{base}_flowdir.tif"
        elif mode == "flowaccum":
            out_target = f"{base}_flowaccum.tif"
        elif mode == "fillsinks":
            out_target = f"{base}_filled.tif"
        else:
            out_target = f"{base}_hydro.tif"

    tif_path = out_target if out_target.lower().endswith(".tif") else f"{base}_{mode}.tif"
    geojson_path = out_target if out_target.lower().endswith(".geojson") else f"{base}_{mode}.geojson"
    streams_path = f"{base}_drainage_network.geojson"

    os.makedirs(os.path.dirname(os.path.abspath(tif_path)), exist_ok=True)

    grass_cfg = _find_grass_install() if engine in ("auto", "grass") else None
    if engine == "grass" and grass_cfg is None:
        raise FileNotFoundError(
            "GRASS GIS 8.4 installation not found. Install the GRASS GIS 8.4 Hydrology pack in Settings -> Engine & Tool Packs or select WhiteboxTools."
        )

    if grass_cfg is not None:
        _execute_grass_hydrology(
            grass_cfg=grass_cfg,
            dem_path=dem_path,
            tif_path=tif_path,
            geojson_path=geojson_path,
            streams_path=streams_path,
            mode=mode,
            threshold=threshold,
            min_stream_len=min_stream_len,
            smooth_streams=smooth_streams,
            generate_streams=generate_streams,
            vectorize=vectorize,
            output_format=output_format,
            auto_fill=auto_fill,
            breach_depressions=breach_depressions,
            smooth_surface=smooth_surface,
            threshold_area_ha=threshold_area_ha,
            min_basin_area_m2=min_basin_area_m2,
        )
        return

    use_wbw = False
    try:
        import whitebox_workflows as wbw
        use_wbw = True
    except ImportError:
        use_wbw = False

    if use_wbw:
        _execute_whitebox_hydrology(
            dem_path=dem_path,
            tif_path=tif_path,
            geojson_path=geojson_path,
            streams_path=streams_path,
            mode=mode,
            threshold=threshold,
            min_stream_len=min_stream_len,
            smooth_streams=smooth_streams,
            generate_streams=generate_streams,
            vectorize=vectorize,
            output_format=output_format,
            auto_fill=auto_fill,
            breach_depressions=breach_depressions,
            smooth_surface=smooth_surface,
            max_fill_depth=max_fill_depth,
            threshold_area_ha=threshold_area_ha,
            min_basin_area_m2=min_basin_area_m2
        )
    else:
        _execute_native_hydrology(
            dem_path=dem_path,
            tif_path=tif_path,
            geojson_path=geojson_path,
            streams_path=streams_path,
            mode=mode,
            threshold=threshold,
            min_stream_len=min_stream_len,
            smooth_streams=smooth_streams,
            generate_streams=generate_streams,
            vectorize=vectorize,
            output_format=output_format,
            auto_fill=auto_fill,
            smooth_surface=smooth_surface
        )


def _compute_cell_metrics(gt, srs_wkt):
    """Return (cell_size_m, cell_area_m2, is_geographic_crs, transformer, inv_transformer, metric_transformer)."""
    from osgeo import osr
    import pyproj

    transformer = None
    inv_transformer = None
    metric_transformer = None
    is_geographic_crs = False
    try:
        proj_dir = os.environ.get("PROJ_DATA") or os.environ.get("PROJ_LIB")
        if proj_dir and os.path.isdir(proj_dir):
            pyproj.datadir.set_data_dir(proj_dir)
        if srs_wkt:
            src_srs = osr.SpatialReference(srs_wkt)
            is_geographic_crs = bool(src_srs.IsGeographic())
            proj_cs = src_srs.GetAuthorityCode(None) or src_srs.GetAttrValue("AUTHORITY", 1)
            crs_input = f"EPSG:{proj_cs}" if proj_cs else srs_wkt
            if not is_geographic_crs:
                transformer = pyproj.Transformer.from_crs(crs_input, "EPSG:4326", always_xy=True)
                inv_transformer = pyproj.Transformer.from_crs("EPSG:4326", crs_input, always_xy=True)
            else:
                metric_transformer = pyproj.Transformer.from_crs(crs_input, "EPSG:6933", always_xy=True)
    except Exception:
        transformer = None
        inv_transformer = None
        metric_transformer = None

    px = abs(float(gt[1])) if gt and len(gt) >= 6 else 1.0
    py = abs(float(gt[5])) if gt and len(gt) >= 6 else 1.0
    if is_geographic_crs:
        lat_center = float(gt[3]) if gt and len(gt) >= 4 else 0.0
        m_lon = 111320.0 * max(0.1, float(np.cos(np.radians(lat_center))))
        m_lat = 110540.0
        dx_m = px * m_lon
        dy_m = py * m_lat
    else:
        dx_m = px
        dy_m = py
    cell_area_m2 = max(1e-6, dx_m * dy_m)
    cell_size_m = max(1e-3, float(np.sqrt(cell_area_m2)))
    return cell_size_m, cell_area_m2, is_geographic_crs, transformer, inv_transformer, metric_transformer


def _compute_downstream_basins(subb_arr: np.ndarray, pntr_arr: np.ndarray, accum_arr: np.ndarray) -> dict:
    """
    Trace WhiteboxTools D8 pointer bits (1=NE,2=E,4=SE,8=S,16=SW,32=W,64=NW,128=N)
    to identify each subbasin's downstream NextBasinId at its highest-accumulation pour point.
    """
    rows, cols = subb_arr.shape
    # (dr, dc) for Whitebox D8 bit values
    d8_offsets = {
        1: (-1, 1),
        2: (0, 1),
        4: (1, 1),
        8: (1, 0),
        16: (1, -1),
        32: (0, -1),
        64: (-1, -1),
        128: (-1, 0),
    }

    best_accum = {}
    next_basin = {}
    valid = subb_arr > 0
    if not np.any(valid):
        return next_basin

    for bit, (dr, dc) in d8_offsets.items():
        r0 = max(0, -dr)
        r1 = min(rows, rows - dr)
        c0 = max(0, -dc)
        c1 = min(cols, cols - dc)
        if r0 >= r1 or c0 >= c1:
            continue

        src_view = subb_arr[r0:r1, c0:c1]
        dst_view = subb_arr[r0 + dr:r1 + dr, c0 + dc:c1 + dc]
        p_view = pntr_arr[r0:r1, c0:c1]
        a_view = accum_arr[r0:r1, c0:c1]

        cross = (p_view == bit) & (src_view > 0) & (dst_view > 0) & (src_view != dst_view)
        if not np.any(cross):
            continue

        s_ids = src_view[cross]
        d_ids = dst_view[cross]
        acc_vals = a_view[cross]

        # Keep highest-accumulation crossing cell per source basin
        order = np.argsort(acc_vals)
        for idx in order:
            sb = int(s_ids[idx])
            db = int(d_ids[idx])
            av = float(acc_vals[idx])
            if sb not in best_accum or av >= best_accum[sb]:
                best_accum[sb] = av
                next_basin[sb] = db

    return next_basin


def _merge_sliver_basins(by_id: dict, next_basin_map: dict, min_area_m2: float, is_geographic_crs: bool, metric_transformer):
    """
    Dissolve micro-catchments smaller than min_area_m2 into their downstream basin
    (or largest shared-boundary neighbor), updating next_basin_map to preserve topology.
    """
    from shapely.ops import unary_union, transform

    if min_area_m2 <= 0 or len(by_id) <= 1:
        return by_id, next_basin_map

    def _area_m2(geom):
        if is_geographic_crs and metric_transformer is not None:
            return float(transform(metric_transformer.transform, geom).area)
        return float(geom.area)

    geom_by_id = {bid: (unary_union(gs) if len(gs) > 1 else gs[0]) for bid, gs in by_id.items()}
    area_by_id = {bid: _area_m2(g) for bid, g in geom_by_id.items()}
    remapped = {}

    def _resolve(bid):
        seen = set()
        cur = bid
        while cur in remapped and cur not in seen:
            seen.add(cur)
            cur = remapped[cur]
        return cur

    # Process smallest basins first so chains merge cleanly downstream
    small_ids = sorted([bid for bid, a in area_by_id.items() if a < min_area_m2], key=lambda b: area_by_id[b])
    for bid in small_ids:
        if bid not in geom_by_id or len(geom_by_id) <= 1:
            continue
        g = geom_by_id[bid]
        target = None

        # Prefer downstream basin if it exists and differs
        nxt = next_basin_map.get(bid)
        if nxt is not None:
            nxt = _resolve(nxt)
            if nxt != bid and nxt in geom_by_id:
                target = nxt

        # Fallback: neighbor with longest shared boundary
        if target is None:
            minx, miny, maxx, maxy = g.bounds
            pad = max((maxx - minx), (maxy - miny), 1e-6) * 0.05
            best_shared = -1.0
            for cand_id, cand_g in geom_by_id.items():
                if cand_id == bid:
                    continue
                cminx, cminy, cmaxx, cmaxy = cand_g.bounds
                if cmaxx < minx - pad or cminx > maxx + pad or cmaxy < miny - pad or cminy > maxy + pad:
                    continue
                try:
                    shared_len = g.boundary.intersection(cand_g.boundary).length
                except Exception:
                    shared_len = 0.0
                if shared_len > best_shared:
                    best_shared = shared_len
                    target = cand_id

        if target is not None and target in geom_by_id:
            try:
                merged = unary_union([geom_by_id[target], g])
                geom_by_id[target] = merged
                area_by_id[target] = _area_m2(merged)
                del geom_by_id[bid]
                del area_by_id[bid]
                remapped[bid] = target
            except Exception:
                pass

    # Update next_basin_map pointers after merges
    updated_next = {}
    for bid in geom_by_id:
        nxt = next_basin_map.get(bid)
        if nxt is not None:
            nxt = _resolve(nxt)
            if nxt != bid and nxt in geom_by_id:
                updated_next[bid] = nxt

    return {bid: [g] for bid, g in geom_by_id.items()}, updated_next


def _compute_basin_stats(
    subb_arr: np.ndarray,
    dem_arr: np.ndarray,
    mask_valid: np.ndarray,
    accum_arr: np.ndarray,
    strahler_arr: np.ndarray,
    cell_size_m: float,
    cell_area_m2: float
) -> dict:
    """Compute vectorized per-basin elevation, relief, slope, Strahler order, and upstream drainage area."""
    stats = {}
    valid = mask_valid & (subb_arr > 0)
    if not np.any(valid):
        return stats

    bids = subb_arr[valid].astype(np.int64)
    elevs = dem_arr[valid].astype(np.float64)
    accums = accum_arr[valid].astype(np.float64)
    orders = strahler_arr[valid].astype(np.int64) if strahler_arr is not None else np.zeros_like(bids)

    # Local terrain slope in degrees
    work_dem = np.where(mask_valid, dem_arr.astype(np.float64), np.nan)
    gy, gx = np.gradient(work_dem, cell_size_m)
    slope_deg = np.degrees(np.arctan(np.hypot(gx, gy)))
    slopes = np.where(np.isnan(slope_deg[valid]), 0.0, slope_deg[valid])

    max_id = int(np.max(bids))
    counts = np.bincount(bids, minlength=max_id + 1)
    sum_elev = np.bincount(bids, weights=elevs, minlength=max_id + 1)
    sum_slope = np.bincount(bids, weights=slopes, minlength=max_id + 1)

    min_elev = np.full(max_id + 1, np.inf, dtype=np.float64)
    max_elev = np.full(max_id + 1, -np.inf, dtype=np.float64)
    max_accum = np.zeros(max_id + 1, dtype=np.float64)
    max_order = np.zeros(max_id + 1, dtype=np.int64)

    np.minimum.at(min_elev, bids, elevs)
    np.maximum.at(max_elev, bids, elevs)
    np.maximum.at(max_accum, bids, accums)
    np.maximum.at(max_order, bids, orders)

    active_ids = np.where(counts > 0)[0]
    for bid in active_ids:
        cnt = float(counts[bid])
        mn = float(min_elev[bid])
        mx = float(max_elev[bid])
        stats[int(bid)] = {
            "MinElev_m": round(mn, 2),
            "MaxElev_m": round(mx, 2),
            "MeanElev_m": round(float(sum_elev[bid]) / cnt, 2),
            "Relief_m": round(max(0.0, mx - mn), 2),
            "MeanSlope_deg": round(float(sum_slope[bid]) / cnt, 1),
            "UpstreamArea_ha": round((float(max_accum[bid]) * cell_area_m2) / 10000.0, 4),
            "StrahlerOrder": int(max_order[bid])
        }
    return stats


def _sample_dem_elev(dem_arr: np.ndarray, mask_valid: np.ndarray, gt, x: float, y: float):
    """Sample elevation at map coordinate (x, y) using GeoTransform."""
    if dem_arr is None or gt is None:
        return None
    px_w = float(gt[1])
    px_h = float(gt[5])
    if abs(px_w) < 1e-12 or abs(px_h) < 1e-12:
        return None
    col = int(round((x - float(gt[0])) / px_w))
    row = int(round((y - float(gt[3])) / px_h))
    rows, cols = dem_arr.shape
    if 0 <= row < rows and 0 <= col < cols and mask_valid[row, col]:
        return float(dem_arr[row, col])
    return None


def _round_geojson_coords(obj, decimals: int = 7):
    """Recursively round GeoJSON coordinate arrays to keep files compact without losing precision."""
    if isinstance(obj, list):
        if obj and isinstance(obj[0], (int, float)):
            return [round(float(v), decimals) for v in obj]
        return [_round_geojson_coords(item, decimals) for item in obj]
    return obj


def _mask_outer_flat_background(dem_path: str, min_pixels: int = 16):
    """Mask outer/NoData-adjacent flat background collars (0.0 or constant border fill) as NoData."""
    from osgeo import gdal
    from scipy import ndimage
    ds = gdal.Open(dem_path, gdal.GA_Update)
    if ds is None:
        return
    try:
        band = ds.GetRasterBand(1)
        arr = band.ReadAsArray().astype(np.float32)
        nd = band.GetNoDataValue()

        valid_mask = (~np.isnan(arr)) & (~np.isinf(arr)) & (np.abs(arr) < 1e20)
        if nd is not None and not np.isnan(nd):
            nd_f = np.float32(nd)
            valid_mask &= ~np.isclose(arr, nd_f, rtol=1e-5, atol=1e-5)

        if not np.any(valid_mask):
            return

        h, w = arr.shape
        edge_mask = np.zeros((h, w), dtype=bool)
        edge_mask[0, :] = True
        edge_mask[-1, :] = True
        edge_mask[:, 0] = True
        edge_mask[:, -1] = True

        # Candidate constant background values: 0.0 plus dominant border value (if >=20% of valid border)
        candidates = [0.0]
        edge_vals = arr[edge_mask & valid_mask]
        if edge_vals.size > 0:
            rounded = np.round(edge_vals.astype(np.float64), 3)
            uniq, cnts = np.unique(rounded, return_counts=True)
            top_idx = int(np.argmax(cnts))
            if cnts[top_idx] >= max(8, int(0.20 * edge_vals.size)):
                top_val = float(uniq[top_idx])
                if abs(top_val) >= 1e-3:
                    candidates.append(top_val)

        border_or_nd = edge_mask.copy()
        if np.any(~valid_mask):
            border_or_nd |= ndimage.binary_dilation(~valid_mask)

        total_bg_mask = np.zeros((h, w), dtype=bool)
        for bg_val in candidates:
            flat_mask = valid_mask & (np.abs(arr - np.float32(bg_val)) < 1e-3)
            if not np.any(flat_mask) or not np.any(valid_mask & (~flat_mask)):
                continue
            labeled, n_comp = ndimage.label(flat_mask)
            if n_comp == 0:
                continue
            touch_ids = np.unique(labeled[border_or_nd & (labeled > 0)])
            if touch_ids.size == 0:
                continue
            counts = np.bincount(labeled.ravel())
            bg_ids = touch_ids[counts[touch_ids] >= min_pixels]
            if bg_ids.size > 0:
                total_bg_mask |= np.isin(labeled, bg_ids)

        if not np.any(total_bg_mask):
            return

        if nd is not None and not np.isnan(nd) and abs(float(nd)) < 1e20:
            out_nd = float(nd)
        else:
            remain = valid_mask & (~total_bg_mask)
            min_valid = float(np.min(arr[remain])) if np.any(remain) else 0.0
            out_nd = -9999.0 if min_valid > -9999.0 else (min_valid - 1000.0)
            band.SetNoDataValue(out_nd)

        arr[total_bg_mask] = np.float32(out_nd)
        band.WriteArray(arr)
        band.FlushCache()
    finally:
        ds = None


def _execute_whitebox_hydrology(
    dem_path: str,
    tif_path: str,
    geojson_path: str,
    streams_path: str,
    mode: str,
    threshold: int,
    min_stream_len: float,
    smooth_streams: bool,
    generate_streams: bool,
    vectorize: bool,
    output_format: str,
    auto_fill: bool = True,
    breach_depressions: bool = False,
    smooth_surface: bool = False,
    max_fill_depth: float = None,
    threshold_area_ha: float = None,
    min_basin_area_m2: float = None
):
    import whitebox_workflows as wbw
    from osgeo import gdal, osr, ogr
    from shapely.geometry import Polygon, mapping
    from shapely.ops import unary_union, transform
    from shapely import wkt as shp_wkt

    report_progress(10, f"Analyzing DEM elevation surface: {os.path.basename(dem_path)}...")

    tmp_dir = os.path.dirname(dem_path)
    pid = os.getpid()
    tmp_dem = os.path.join(tmp_dir, f"_wb_{pid}_dem.tif")
    tmp_breach = os.path.join(tmp_dir, f"_wb_{pid}_breach.tif")
    tmp_fill = os.path.join(tmp_dir, f"_wb_{pid}_fill.tif")
    tmp_pntr = os.path.join(tmp_dir, f"_wb_{pid}_pntr.tif")
    tmp_accum = os.path.join(tmp_dir, f"_wb_{pid}_accum.tif")
    tmp_streams = os.path.join(tmp_dir, f"_wb_{pid}_streams.tif")
    tmp_streams_pruned = os.path.join(tmp_dir, f"_wb_{pid}_streams_pruned.tif")
    tmp_strahler = os.path.join(tmp_dir, f"_wb_{pid}_strahler.tif")
    tmp_basins = os.path.join(tmp_dir, f"_wb_{pid}_basins.tif")
    tmp_full_basins = os.path.join(tmp_dir, f"_wb_{pid}_full_basins.tif")
    raw_streams_geo = os.path.join(tmp_dir, f"_wb_{pid}_raw_streams.geojson")
    raw_basins_geo = os.path.join(tmp_dir, f"_wb_{pid}_raw_basins.geojson")

    temp_files = [
        tmp_dem, tmp_breach, tmp_fill, tmp_pntr, tmp_accum,
        tmp_streams, tmp_streams_pruned, tmp_strahler, tmp_basins, tmp_full_basins,
        raw_streams_geo, raw_basins_geo
    ]

    try:
        ds_dem = gdal.Open(dem_path)
        gt = ds_dem.GetGeoTransform()
        srs_wkt = ds_dem.GetProjection()
        if not srs_wkt:
            ds_dem = None
            raise ValueError("DEM has no CRS. Assign the correct one before running.")

        cell_size_m, cell_area_m2, is_geographic_crs, transformer, inv_transformer, metric_transformer = _compute_cell_metrics(gt, srs_wkt)

        # Step 1: Ensure uncompressed Float32 TIFF for Whitebox & mask outer 0.0 collars
        report_progress(15, "Reading DEM terrain surface...")
        gdal.Translate(tmp_dem, ds_dem, outputType=gdal.GDT_Float32, creationOptions=["COMPRESS=NONE"])
        ds_dem = None
        _mask_outer_flat_background(tmp_dem)

        if smooth_surface:
            report_progress(20, "Smoothing DEM surface...")
            from scipy import ndimage
            sm_ds = gdal.Open(tmp_dem, gdal.GA_Update)
            sm_band = sm_ds.GetRasterBand(1)
            sm_arr = sm_band.ReadAsArray().astype(np.float32)
            sm_nd = sm_band.GetNoDataValue()
            valid_mask = (sm_arr != sm_nd) & (~np.isnan(sm_arr)) if sm_nd is not None else (~np.isnan(sm_arr))
            if np.any(valid_mask):
                fill_val = float(np.mean(sm_arr[valid_mask]))
                work = np.where(valid_mask, sm_arr, fill_val)
                smoothed = ndimage.gaussian_filter(work, sigma=0.8)
                sm_arr[valid_mask] = smoothed[valid_mask]
                sm_band.WriteArray(sm_arr)
                sm_band.FlushCache()
            sm_ds = None

        # Step 2: Hydrologic Conditioning (Least-Cost Breaching + Garbrecht & Martz Flat Resolution)
        if auto_fill:
            src_for_fill = tmp_dem
            if breach_depressions:
                breach_dist = int(max(30, min(300, round(15.0 / cell_size_m))))
                report_progress(23, f"Breaching micro-depressions (max {breach_dist} cells)...")
                try:
                    wbw.run_tool("breach_depressions_least_cost", {
                        "dem": tmp_dem,
                        "output": tmp_breach,
                        "max_dist": breach_dist,
                        "fill_deps": True,
                        "minimize_dist": True
                    })
                    if os.path.exists(tmp_breach):
                        src_for_fill = tmp_breach
                except Exception as ex:
                    print(f"Warning: least-cost breaching skipped ({ex}), falling back to fill_depressions.", file=sys.stderr)

            report_progress(28, "Resolving remaining depressions & flats (Wang & Liu)...")
            try:
                wbw.run_tool("fill_depressions_wang_and_liu", {
                    "dem": src_for_fill,
                    "output": tmp_fill,
                    "fix_flats": True
                })
            except Exception:
                wbw.run_tool("fill_depressions", {
                    "dem": src_for_fill,
                    "output": tmp_fill,
                    "fix_flats": True,
                    "flat_resolution": "natural"
                })
            if max_fill_depth is not None and max_fill_depth > 0:
                from scipy import ndimage
                dem_ds_chk = gdal.Open(tmp_dem)
                fill_ds_chk = gdal.Open(tmp_fill, gdal.GA_Update)
                dem_arr_chk = dem_ds_chk.GetRasterBand(1).ReadAsArray().astype(np.float32)
                fill_band_chk = fill_ds_chk.GetRasterBand(1)
                fill_arr_chk = fill_band_chk.ReadAsArray().astype(np.float32)
                dem_nd_chk = dem_ds_chk.GetRasterBand(1).GetNoDataValue()
                valid_chk = (dem_arr_chk != dem_nd_chk) & (~np.isnan(dem_arr_chk)) if dem_nd_chk is not None else (~np.isnan(dem_arr_chk))
                diff_chk = np.where(valid_chk, fill_arr_chk - dem_arr_chk, 0.0)
                labeled_chk, n_comp_chk = ndimage.label(diff_chk > 1e-6)
                if n_comp_chk > 0:
                    max_depths = ndimage.maximum(diff_chk, labels=labeled_chk, index=np.arange(1, n_comp_chk + 1))
                    too_deep_ids = np.where(max_depths > max_fill_depth)[0] + 1
                    if too_deep_ids.size > 0:
                        restore_mask = np.isin(labeled_chk, too_deep_ids)
                        fill_arr_chk[restore_mask] = dem_arr_chk[restore_mask]
                        fill_band_chk.WriteArray(fill_arr_chk)
                        fill_band_chk.FlushCache()
                dem_ds_chk = None
                fill_ds_chk = None
        else:
            import shutil
            shutil.copyfile(tmp_dem, tmp_fill)

        if mode == "fillsinks":
            gdal.Translate(tif_path, tmp_fill, creationOptions=["COMPRESS=LZW", "TILED=YES"])
            report_progress(100, "Depression filling complete.")
            report_result(True, {"output_file": tif_path, "mode": mode})
            return

        # Step 3: D8 Pointer & Flow Accumulation
        report_progress(40, "Calculating D8 flow direction pointer...")
        wbw.run_tool("d8_pointer", {"dem": tmp_fill, "output": tmp_pntr})

        if mode == "flowdir":
            gdal.Translate(tif_path, tmp_pntr, creationOptions=["COMPRESS=LZW", "TILED=YES"])
            report_progress(100, "Flow direction complete.")
            report_result(True, {"output_file": tif_path, "mode": mode})
            return

        report_progress(55, "Calculating topological flow accumulation...")
        wbw.run_tool("d8_flow_accum", {"input": tmp_fill, "output": tmp_accum, "out_type": "cells"})

        if mode == "flowaccum":
            gdal.Translate(tif_path, tmp_accum, creationOptions=["COMPRESS=LZW", "TILED=YES"])
            report_progress(100, "Flow accumulation complete.")
            report_result(True, {"output_file": tif_path, "mode": mode})
            return

        # Step 4: Extract Streams, Prune Short Spurs, & Hierarchical Strahler Orders
        if threshold_area_ha is not None and threshold_area_ha > 0:
            eff_threshold = max(20.0, (threshold_area_ha * 10000.0) / cell_area_m2)
            thresh_desc = f"{threshold_area_ha:g} ha ({int(eff_threshold):,} cells)"
        else:
            eff_threshold = float(threshold)
            thresh_desc = f"{int(eff_threshold):,} cells"

        report_progress(65, f"Extracting stream network (Threshold: {thresh_desc})...")
        wbw.run_tool("extract_streams", {
            "flow_accum": tmp_accum,
            "output": tmp_streams,
            "threshold": eff_threshold
        })

        active_streams = tmp_streams
        if min_stream_len > 0:
            eff_min_len = (min_stream_len / 111139.0) if is_geographic_crs else float(min_stream_len)
            try:
                report_progress(70, f"Pruning stream spurs shorter than {min_stream_len:g} m...")
                wbw.run_tool("remove_short_streams", {
                    "d8_pntr": tmp_pntr,
                    "streams_raster": tmp_streams,
                    "output": tmp_streams_pruned,
                    "min_length": eff_min_len,
                    "zero_background": True
                })
                if os.path.exists(tmp_streams_pruned):
                    pruned_ds = gdal.Open(tmp_streams_pruned)
                    pruned_arr = pruned_ds.GetRasterBand(1).ReadAsArray()
                    pruned_nd = pruned_ds.GetRasterBand(1).GetNoDataValue()
                    pruned_ds = None
                    has_streams = np.any((pruned_arr > 0) & (pruned_arr != pruned_nd)) if pruned_nd is not None else np.any(pruned_arr > 0)
                    if has_streams:
                        active_streams = tmp_streams_pruned
            except Exception as ex:
                print(f"Warning: remove_short_streams skipped ({ex}).", file=sys.stderr)

        wbw.run_tool("strahler_stream_order", {
            "d8_pntr": tmp_pntr,
            "streams": active_streams,
            "output": tmp_strahler
        })

        # Step 5: Delineate Catchment Basins from Pruned Stream Network + Edge Basins
        report_progress(75, "Delineating catchment basins...")
        wbw.run_tool("subbasins", {
            "d8_pntr": tmp_pntr,
            "streams": active_streams,
            "output": tmp_basins
        })

        try:
            wbw.run_tool("basins", {
                "d8_pntr": tmp_pntr,
                "output": tmp_full_basins
            })
        except Exception as ex:
            print(f"Warning: full edge basins skipped ({ex}).", file=sys.stderr)

        # Step 5b: Mask DEM NoData pixels, fill edge-draining catchments, & compute topology/stats
        next_basin_map = {}
        basin_stats = {}
        dem_arr = None
        mask_valid = None
        try:
            subb_ds = gdal.Open(tmp_basins, gdal.GA_Update)
            band = subb_ds.GetRasterBand(1)
            subb_arr = band.ReadAsArray().astype(np.int32)
            nodata_val = band.GetNoDataValue()

            dem_chk_ds = gdal.Open(tmp_dem)
            dem_arr = dem_chk_ds.GetRasterBand(1).ReadAsArray()
            dem_nodata = dem_chk_ds.GetRasterBand(1).GetNoDataValue()
            dem_chk_ds = None

            mask_valid = (dem_arr != dem_nodata) & (~np.isnan(dem_arr)) if dem_nodata is not None else (~np.isnan(dem_arr))
            if nodata_val is not None:
                subb_arr[subb_arr == nodata_val] = 0
            subb_arr[~mask_valid] = 0

            # Fill uncovered valid edge-draining pixels using full basins (offset to avoid ID collisions)
            if os.path.exists(tmp_full_basins):
                fb_ds = gdal.Open(tmp_full_basins)
                fb_band = fb_ds.GetRasterBand(1)
                fb_arr = fb_band.ReadAsArray().astype(np.int32)
                fb_nd = fb_band.GetNoDataValue()
                fb_ds = None
                fb_valid = (fb_arr > 0) & (fb_arr != fb_nd) if fb_nd is not None else (fb_arr > 0)
                uncovered = mask_valid & (subb_arr <= 0) & fb_valid
                if np.any(uncovered):
                    max_sub_id = int(np.max(subb_arr)) if np.any(subb_arr > 0) else 0
                    subb_arr[uncovered] = fb_arr[uncovered] + max_sub_id

            band.WriteArray(subb_arr)
            band.SetNoDataValue(0)
            band.FlushCache()
            subb_ds = None

            if mode == "watershed":
                pntr_ds = gdal.Open(tmp_pntr)
                accum_ds = gdal.Open(tmp_accum)
                pntr_arr = pntr_ds.GetRasterBand(1).ReadAsArray()
                accum_arr = accum_ds.GetRasterBand(1).ReadAsArray()
                pntr_ds = None
                accum_ds = None

                strahler_arr = None
                if os.path.exists(tmp_strahler):
                    st_ds = gdal.Open(tmp_strahler)
                    strahler_arr = st_ds.GetRasterBand(1).ReadAsArray()
                    st_ds = None

                next_basin_map = _compute_downstream_basins(subb_arr, pntr_arr, accum_arr)
                basin_stats = _compute_basin_stats(
                    subb_arr, dem_arr, mask_valid, accum_arr, strahler_arr, cell_size_m, cell_area_m2
                )
        except Exception as e:
            print(f"Warning: basin NoData masking / topology encountered: {e}", file=sys.stderr)

        # Save raster output if requested
        if output_format in ("raster", "both"):
            gdal.Translate(tif_path, tmp_basins if mode == "watershed" else tmp_strahler, creationOptions=["COMPRESS=LZW", "TILED=YES"])

        # Step 6: Vectorize Streams to Lines (masking out any NoData/background pixels first)
        stream_count = 0
        if generate_streams or mode == "stream_network":
            report_progress(82, "Vectorizing dendritic stream network...")
            if mask_valid is not None and os.path.exists(tmp_strahler):
                try:
                    st_upd = gdal.Open(tmp_strahler, gdal.GA_Update)
                    if st_upd is not None:
                        st_band = st_upd.GetRasterBand(1)
                        st_data = st_band.ReadAsArray()
                        st_data[~mask_valid] = 0
                        st_band.WriteArray(st_data)
                        st_band.FlushCache()
                        st_upd = None
                except Exception:
                    pass
            wbw.run_tool("raster_streams_to_vector", {
                "d8_pntr": tmp_pntr,
                "streams_raster": tmp_strahler,
                "output": raw_streams_geo
            })

            if os.path.exists(raw_streams_geo):
                with open(raw_streams_geo, "r", encoding="utf-8") as f:
                    s_raw = json.load(f)

                s_out_features = []
                for feat in s_raw.get("features", []):
                    geom = feat.get("geometry")
                    if not geom or geom.get("type") != "LineString":
                        continue
                    coords = feat.get("geometry", {}).get("coordinates", [])
                    if mask_valid is not None and len(coords) >= 2:
                        mh, mw = mask_valid.shape
                        inv_det = (gt[1] * gt[5] - gt[2] * gt[4])
                        if abs(inv_det) > 1e-18:
                            kept = []
                            for pt in coords:
                                dx = pt[0] - gt[0]
                                dy = pt[1] - gt[3]
                                c_idx = int(round((gt[5] * dx - gt[2] * dy) / inv_det))
                                r_idx = int(round((-gt[4] * dx + gt[1] * dy) / inv_det))
                                if 0 <= r_idx < mh and 0 <= c_idx < mw and mask_valid[r_idx, c_idx]:
                                    kept.append(pt)
                            coords = kept
                    if len(coords) < 2:
                        continue

                    # Check if coordinates are already in WGS84 degrees or need UTM reprojection
                    p_sample = coords[0]
                    is_already_wgs = abs(p_sample[0]) <= 180.0 and abs(p_sample[1]) <= 90.0

                    # Calculate reach length in meters
                    length_m = 0.0
                    if is_already_wgs:
                        lat_rad = np.radians(p_sample[1])
                        m_lon = 111320.0 * np.cos(lat_rad)
                        m_lat = 110540.0
                        for j in range(1, len(coords)):
                            p0 = coords[j - 1]
                            p1 = coords[j]
                            dx = (p1[0] - p0[0]) * m_lon
                            dy = (p1[1] - p0[1]) * m_lat
                            length_m += float(np.hypot(dx, dy))
                        wgs_coords = [[round(p[0], 7), round(p[1], 7)] for p in coords]
                    else:
                        for j in range(1, len(coords)):
                            p0 = coords[j - 1]
                            p1 = coords[j]
                            length_m += float(np.hypot(p1[0] - p0[0], p1[1] - p0[1]))

                        if transformer:
                            try:
                                xs = [p[0] for p in coords]
                                ys = [p[1] for p in coords]
                                txs, tys = transformer.transform(xs, ys)
                                wgs_coords = [[round(txs[k], 7), round(tys[k], 7)] for k in range(len(txs))]
                            except Exception:
                                wgs_coords = coords
                        else:
                            wgs_coords = coords

                    if min_stream_len > 0 and length_m < min_stream_len:
                        continue

                    if smooth_streams and len(wgs_coords) >= 3:
                        sm_coords = [wgs_coords[0]]
                        for j in range(len(wgs_coords) - 1):
                            p0 = wgs_coords[j]
                            p1 = wgs_coords[j + 1]
                            if j > 0:
                                sm_coords.append([round(0.75 * p0[0] + 0.25 * p1[0], 7), round(0.75 * p0[1] + 0.25 * p1[1], 7)])
                            if j < len(wgs_coords) - 2:
                                sm_coords.append([round(0.25 * p0[0] + 0.75 * p1[0], 7), round(0.25 * p0[1] + 0.75 * p1[1], 7)])
                        sm_coords.append(wgs_coords[-1])
                        wgs_coords = sm_coords

                    s_props = feat.get("properties") or {}
                    order = int(s_props.get("STRM_VAL") or s_props.get("ORDER") or s_props.get("VALUE") or 1)
                    stroke_color = STREAM_PALETTE.get(order, "#001a99")
                    stroke_width = round(2.2 + min(4.0, (order - 1) * 0.8), 1)

                    sx0, sy0 = coords[0][0], coords[0][1]
                    sx1, sy1 = coords[-1][0], coords[-1][1]
                    if is_already_wgs and not is_geographic_crs and inv_transformer is not None:
                        try:
                            sx0, sy0 = inv_transformer.transform(sx0, sy0)
                            sx1, sy1 = inv_transformer.transform(sx1, sy1)
                        except Exception:
                            pass
                    start_elev = _sample_dem_elev(dem_arr, mask_valid, gt, sx0, sy0)
                    end_elev = _sample_dem_elev(dem_arr, mask_valid, gt, sx1, sy1)
                    slope_pct = None
                    if start_elev is not None and end_elev is not None and length_m > 0.1:
                        slope_pct = round(abs(start_elev - end_elev) / length_m * 100.0, 2)

                    s_out_features.append({
                        "type": "Feature",
                        "geometry": {
                            "type": "LineString",
                            "coordinates": wgs_coords
                        },
                        "properties": {
                            "StreamId": len(s_out_features) + 1,
                            "Order": order,
                            "Length_m": round(length_m, 1),
                            "StartElev_m": round(start_elev, 2) if start_elev is not None else None,
                            "EndElev_m": round(end_elev, 2) if end_elev is not None else None,
                            "Slope_pct": slope_pct,
                            "color": stroke_color,
                            "strokeColor": stroke_color,
                            "strokeWidth": stroke_width
                        }
                    })

                target_stream_file = streams_path if mode == "watershed" else geojson_path
                with open(target_stream_file, "w", encoding="utf-8") as f:
                    json.dump({"type": "FeatureCollection", "features": s_out_features}, f)

                stream_count = len(s_out_features)

        # Step 7: Vectorize Catchment Basins to Solid Polygons via GDAL Polygonize
        num_basins = 0
        total_area_ha = 0.0
        if mode == "watershed" and (vectorize or output_format in ("vector", "both")):
            report_progress(90, "Vectorizing catchment basins into solid polygons...")
            try:
                subb_ds = gdal.Open(tmp_basins)
                band = subb_ds.GetRasterBand(1)

                drv = ogr.GetDriverByName("MEM") or ogr.GetDriverByName("Memory")
                out_ds = drv.CreateDataSource("mem")
                srs = osr.SpatialReference()
                if srs_wkt:
                    srs.ImportFromWkt(srs_wkt)
                layer = out_ds.CreateLayer("basins", srs, ogr.wkbPolygon)
                fd = ogr.FieldDefn("BasinId", ogr.OFTInteger)
                layer.CreateField(fd)
                gdal.Polygonize(band, band, layer, 0, ["8CONNECTED=8"], callback=None)
                subb_ds = None

                # Group polygons by BasinId
                by_id = {}
                for f in layer:
                    bid = f.GetField("BasinId")
                    if bid is None or bid <= 0:
                        continue
                    geom = f.GetGeometryRef()
                    if geom and not geom.IsEmpty():
                        wkt_geom = geom.ExportToWkt()
                        try:
                            sp = shp_wkt.loads(wkt_geom)
                            if not sp.is_empty:
                                if bid not in by_id:
                                    by_id[bid] = []
                                by_id[bid].append(sp)
                        except Exception:
                            pass

                # Dissolve micro-sliver basins (< min_basin_area_m2) into downstream/neighbor basins
                eff_min_basin = min_basin_area_m2
                if eff_min_basin is None:
                    if threshold_area_ha is not None and threshold_area_ha > 0:
                        eff_min_basin = max(25.0, 0.02 * eff_threshold * cell_area_m2)
                    else:
                        eff_min_basin = 0.0
                if eff_min_basin > 0:
                    report_progress(94, f"Merging sliver catchments (< {eff_min_basin:.0f} m2)...")
                    by_id, next_basin_map = _merge_sliver_basins(
                        by_id, next_basin_map, eff_min_basin, is_geographic_crs, metric_transformer
                    )

                simplify_tol = (cell_size_m / 111139.0) * 0.5 if is_geographic_crs else cell_size_m * 0.5
                b_out_features = []
                for bid, geoms in by_id.items():
                    try:
                        u = unary_union(geoms) if len(geoms) > 1 else geoms[0]
                        if simplify_tol > 0:
                            u_simp = u.simplify(simplify_tol, preserve_topology=True)
                            if not u_simp.is_empty:
                                u = u_simp

                        if is_geographic_crs and metric_transformer is not None:
                            u_metric = transform(metric_transformer.transform, u)
                            area_m2 = float(u_metric.area)
                            perim_m = float(u_metric.length)
                        else:
                            area_m2 = float(u.area)
                            perim_m = float(u.length)
                        if area_m2 <= 0.0:
                            continue

                        if transformer and not is_geographic_crs:
                            try:
                                u_wgs = transform(transformer.transform, u)
                            except Exception:
                                u_wgs = u
                        else:
                            u_wgs = u

                        b_idx = len(b_out_features)
                        hex_color = HEX_PALETTE[b_idx % len(HEX_PALETTE)]
                        next_bid = next_basin_map.get(int(bid))
                        b_stat = basin_stats.get(int(bid), {})
                        compactness = round(perim_m / (2.0 * float(np.sqrt(np.pi * area_m2))), 3) if area_m2 > 0 else None
                        geom_dict = mapping(u_wgs)
                        if "coordinates" in geom_dict:
                            geom_dict["coordinates"] = _round_geojson_coords(geom_dict["coordinates"], 7)

                        b_out_features.append({
                            "type": "Feature",
                            "geometry": geom_dict,
                            "properties": {
                                "BasinId": int(bid),
                                "StreamId": int(bid),
                                "NextBasinId": int(next_bid) if next_bid is not None else None,
                                "StrahlerOrder": b_stat.get("StrahlerOrder", 0),
                                "Name": f"Catchment #{int(bid)}",
                                "Area_ha": round(area_m2 / 10000.0, 3),
                                "Area_km2": round(area_m2 / 1e6, 4),
                                "Area_m2": round(area_m2, 1),
                                "UpstreamArea_ha": b_stat.get("UpstreamArea_ha"),
                                "Perimeter_m": round(perim_m, 1),
                                "Compactness": compactness,
                                "MinElev_m": b_stat.get("MinElev_m"),
                                "MaxElev_m": b_stat.get("MaxElev_m"),
                                "MeanElev_m": b_stat.get("MeanElev_m"),
                                "Relief_m": b_stat.get("Relief_m"),
                                "MeanSlope_deg": b_stat.get("MeanSlope_deg"),
                                "color": hex_color,
                                "fillColor": hex_color,
                                "strokeColor": "#0f172a",
                                "strokeWidth": 1.2,
                                "opacity": 1.0,
                                "fillOpacity": 1.0
                            }
                        })
                        total_area_ha += (area_m2 / 10000.0)
                    except Exception as ex:
                        continue

                with open(geojson_path, "w", encoding="utf-8") as f:
                    json.dump({"type": "FeatureCollection", "features": b_out_features}, f)

                num_basins = len(b_out_features)
            except Exception as e:
                print(f"ERROR in catchment basin vectorization: {e}", file=sys.stderr)
                raise

        primary_out = geojson_path if (vectorize and output_format != "raster" and os.path.exists(geojson_path)) else tif_path

        report_progress(100, f"Watershed delineation complete: {num_basins} catchments ({total_area_ha:,.1f} ha, {stream_count} streams)")
        report_result(True, {
            "output_file": primary_out,
            "raster_file": tif_path if os.path.exists(tif_path) else None,
            "vector_file": geojson_path if os.path.exists(geojson_path) else None,
            "streams_file": streams_path if (os.path.exists(streams_path) and generate_streams) else None,
            "mode": mode,
            "threshold": threshold,
            "num_basins": num_basins,
            "total_area_ha": round(total_area_ha, 2),
            "feature_count": num_basins
        })

    finally:
        for p in temp_files:
            if os.path.exists(p):
                try:
                    os.remove(p)
                except Exception:
                    pass


def _execute_native_hydrology(
    dem_path: str,
    tif_path: str,
    geojson_path: str,
    streams_path: str,
    mode: str,
    threshold: int,
    min_stream_len: float,
    smooth_streams: bool,
    generate_streams: bool,
    vectorize: bool,
    output_format: str,
    auto_fill: bool,
    smooth_surface: bool
):
    from core.hydrology.hydrology_engine import HydrologyEngine
    report_progress(10, f"Analyzing DEM elevation surface: {os.path.basename(dem_path)}...")

    def _hydro_prog(pct, msg):
        scaled = int(10 + (pct / 100.0) * 65.0)
        report_progress(min(75, scaled), msg)

    algo_id = f"hydrology:{mode}"
    params = {
        "threshold": threshold,
        "auto_fill_sinks": auto_fill,
        "smooth_surface": smooth_surface,
        "min_stream_len": min_stream_len,
        "smooth_streams": smooth_streams,
        "streams_geojson_path": streams_path if (generate_streams and (mode in ("watershed", "stream_network"))) else None
    }

    success = HydrologyEngine.execute_hydrology_algorithm(
        input_raster_path=dem_path,
        output_raster_path=tif_path,
        algo_id=algo_id,
        params=params,
        progress_callback=_hydro_prog
    )

    if not success or not os.path.exists(tif_path):
        raise RuntimeError("Hydrology analysis computation failed.")

    report_progress(100, "Watershed analysis complete.")
    report_result(True, {
        "output_file": geojson_path if os.path.exists(geojson_path) else tif_path,
        "raster_file": tif_path if os.path.exists(tif_path) else None,
        "vector_file": geojson_path if os.path.exists(geojson_path) else None,
        "streams_file": streams_path if os.path.exists(streams_path) else None,
        "mode": mode,
        "threshold": threshold
    })


def _find_grass_install():
    """Locate a usable GRASS GIS 8.4 installation (bundled or QGIS/OSGeo4W) and return path config dict or None."""
    import glob

    candidates = []
    env_root = os.environ.get("GEO_GRASS_ROOT")
    if env_root:
        candidates.append(env_root)

    managed_grass = get_grass_root()
    if managed_grass is not None:
        candidates.append(str(managed_grass))

    here = os.path.dirname(os.path.abspath(__file__))
    candidates.append(os.path.abspath(os.path.join(here, "..", "..", "grass84")))
    for pattern in (r"C:\Program Files\GRASS GIS*", r"C:\OSGeo4W*\apps\grass\grass*"):
        candidates.extend(sorted(glob.glob(pattern), reverse=True))

    for root in candidates:
        if not root or not os.path.isdir(root):
            continue
        rw_exe = os.path.join(root, "bin", "r.watershed.exe")
        gs_py = os.path.join(root, "etc", "python", "grass", "script", "__init__.py")
        if not (os.path.isfile(rw_exe) and os.path.isfile(gs_py)):
            continue

        # Locate companion OSGeo4W/QGIS bin, proj, and gdal_data directories
        osgeo_root = os.path.abspath(os.path.join(root, "..", "..", ".."))
        osgeo_bin = os.path.join(root, "osgeo_bin")
        if not os.path.isdir(osgeo_bin):
            osgeo_bin = os.path.join(osgeo_root, "bin")

        proj_dir = os.path.join(root, "proj")
        if not os.path.isdir(proj_dir):
            proj_dir = os.path.join(osgeo_root, "share", "proj")

        gdal_data = os.path.join(root, "gdal_data")
        if not os.path.isdir(gdal_data):
            gdal_data = os.path.join(osgeo_root, "apps", "gdal", "share", "gdal")

        addon_base = os.path.join(os.environ.get("APPDATA", os.path.expanduser("~")), "GRASS8", "addons")
        has_stream_order = (
            os.path.isfile(os.path.join(root, "bin", "r.stream.order.exe"))
            or os.path.isfile(os.path.join(addon_base, "bin", "r.stream.order.exe"))
        )

        return {
            "gisbase": root,
            "osgeo_bin": osgeo_bin if os.path.isdir(osgeo_bin) else "",
            "proj_dir": proj_dir if os.path.isdir(proj_dir) else "",
            "gdal_data": gdal_data if os.path.isdir(gdal_data) else "",
            "addon_base": addon_base,
            "has_stream_order": has_stream_order,
        }
    return None


def _grass_fdir_to_esri(fdir_arr: np.ndarray) -> np.ndarray:
    """Convert GRASS r.watershed drainage direction (1..8 CCW from East) to ESRI D8 codes (1..128)."""
    # GRASS: 1=NE, 2=N, 3=NW, 4=W, 5=SW, 6=S, 7=SE, 8=E
    # ESRI:  1=E,  2=SE, 4=S, 8=SW, 16=W, 32=NW, 64=N, 128=NE
    lut = np.array([0, 128, 64, 32, 16, 8, 4, 2, 1], dtype=np.int32)
    abs_dir = np.abs(np.rint(fdir_arr).astype(np.int32))
    abs_dir = np.where((abs_dir >= 1) & (abs_dir <= 8), abs_dir, 0)
    return lut[abs_dir]


def _compute_strahler_from_stream_features(raw_features: list, dem_arr, mask_valid, gt, is_already_wgs, is_geographic_crs, inv_transformer) -> dict:
    """
    Compute Strahler stream order from r.stream.extract LineString features using endpoint
    upstream->downstream topology. Returns a mapping {feature_index: strahler_order}.
    """
    if not raw_features:
        return {}

    def _pt_key(pt):
        return (round(float(pt[0]), 6), round(float(pt[1]), 6))

    def _elev_at(pt):
        x, y = float(pt[0]), float(pt[1])
        if is_already_wgs and not is_geographic_crs and inv_transformer is not None:
            try:
                x, y = inv_transformer.transform(x, y)
            except Exception:
                pass
        return _sample_dem_elev(dem_arr, mask_valid, gt, x, y)

    edges = []  # (idx, up_node, down_node)
    downstream_of = {}
    upstream_of = {}

    for idx, feat in enumerate(raw_features):
        geom = feat.get("geometry") or {}
        if geom.get("type") != "LineString":
            continue
        coords = geom.get("coordinates") or []
        if len(coords) < 2:
            continue
        p0, p1 = coords[0], coords[-1]
        e0, e1 = _elev_at(p0), _elev_at(p1)
        # r.stream.extract typically writes upstream -> downstream; flip only if clearly uphill
        if e0 is not None and e1 is not None and e0 < e1 - 0.05:
            up, dn = _pt_key(p1), _pt_key(p0)
        else:
            up, dn = _pt_key(p0), _pt_key(p1)
        edges.append((idx, up, dn))
        downstream_of.setdefault(up, []).append((idx, dn))
        upstream_of.setdefault(dn, []).append((idx, up))

    # Iterative Strahler propagation from headwaters (edges whose up_node has no incoming edges)
    order_by_idx = {}
    in_deg = {idx: len(upstream_of.get(up, [])) for idx, up, _ in edges}
    edge_map = {idx: (up, dn) for idx, up, dn in edges}
    queue = [idx for idx, deg in in_deg.items() if deg == 0]
    visited = set()

    while queue:
        idx = queue.pop(0)
        if idx in visited:
            continue
        visited.add(idx)
        up, dn = edge_map[idx]
        incoming = [order_by_idx[u_idx] for u_idx, _ in upstream_of.get(up, []) if u_idx in order_by_idx]
        if not incoming:
            order_by_idx[idx] = 1
        else:
            mx = max(incoming)
            cnt = sum(1 for o in incoming if o == mx)
            order_by_idx[idx] = mx + 1 if cnt >= 2 else mx

        for d_idx, _ in downstream_of.get(dn, []):
            in_deg[d_idx] -= 1
            if in_deg[d_idx] <= 0 and d_idx not in visited:
                queue.append(d_idx)

    for idx, _, _ in edges:
        order_by_idx.setdefault(idx, 1)
    return order_by_idx


def _execute_grass_hydrology(
    grass_cfg: dict,
    dem_path: str,
    tif_path: str,
    geojson_path: str,
    streams_path: str,
    mode: str,
    threshold: int,
    min_stream_len: float,
    smooth_streams: bool,
    generate_streams: bool,
    vectorize: bool,
    output_format: str,
    auto_fill: bool,
    breach_depressions: bool,
    smooth_surface: bool,
    threshold_area_ha: float = None,
    min_basin_area_m2: float = None,
):
    """Execute watershed & stream network delineation using GRASS GIS 8.4 via grass.script."""
    import shutil
    import tempfile
    from osgeo import gdal, ogr, osr
    from shapely.geometry import shape, mapping
    from shapely.ops import unary_union, transform

    gdal.UseExceptions()
    report_progress(8, "Initializing GRASS GIS 8.4 hydrological engine...")

    tmp_dir = tempfile.mkdtemp(prefix="geostudio_grass_")
    proj_dir = os.path.join(tmp_dir, "project")
    work_dem = os.path.join(tmp_dir, "dem_work.tif")

    # Translate to Float32 and mask outer flat/0.0 background collars before GRASS import
    gdal.Translate(work_dem, dem_path, outputType=gdal.GDT_Float32, creationOptions=["COMPRESS=NONE"])
    _mask_outer_flat_background(work_dem)

    ds = gdal.Open(work_dem)
    gt = ds.GetGeoTransform()
    srs_wkt = ds.GetProjection()
    dem_band = ds.GetRasterBand(1)
    dem_arr = dem_band.ReadAsArray().astype(np.float64)
    dem_nd = dem_band.GetNoDataValue()
    ds = None

    mask_valid = (~np.isnan(dem_arr)) & (np.abs(dem_arr) < 1e20)
    if dem_nd is not None and not np.isnan(dem_nd):
        mask_valid &= ~np.isclose(dem_arr, float(dem_nd), rtol=1e-5, atol=1e-5)

    cell_size_m, cell_area_m2, is_geographic_crs, transformer, inv_transformer, metric_transformer = _compute_cell_metrics(gt, srs_wkt)

    if threshold_area_ha is not None and threshold_area_ha > 0:
        eff_threshold = max(20, int(round((threshold_area_ha * 10000.0) / cell_area_m2)))
        thresh_desc = f"{threshold_area_ha:g} ha ({eff_threshold:,} cells)"
    else:
        eff_threshold = max(1, int(threshold))
        thresh_desc = f"{eff_threshold:,} cells"

    tmp_basins_tif = os.path.join(tmp_dir, "basins.tif")
    tmp_accum_tif = os.path.join(tmp_dir, "accum.tif")
    tmp_fdir_tif = os.path.join(tmp_dir, "fdir.tif")
    tmp_strahler_tif = os.path.join(tmp_dir, "strahler.tif")
    tmp_filled_tif = os.path.join(tmp_dir, "filled.tif")
    raw_streams_geo = os.path.join(tmp_dir, "streams_raw.geojson")

    # Configure GRASS environment in-process
    gisbase = grass_cfg["gisbase"]
    grass_py_dir = os.path.join(gisbase, "etc", "python")
    if grass_py_dir not in sys.path:
        sys.path.insert(0, grass_py_dir)

    path_parts = [
        os.path.join(gisbase, "bin"),
        os.path.join(gisbase, "lib"),
        os.path.join(grass_cfg["addon_base"], "bin"),
        grass_cfg["osgeo_bin"],
    ]
    os.environ["GISBASE"] = gisbase
    os.environ["GRASS_ADDON_BASE"] = grass_cfg["addon_base"]
    os.environ["GRASS_PYTHON"] = sys.executable
    os.environ["PATH"] = ";".join([p for p in path_parts if p]) + ";" + os.environ.get("PATH", "")
    if grass_cfg["proj_dir"]:
        os.environ["PROJ_LIB"] = grass_cfg["proj_dir"]
        os.environ["PROJ_DATA"] = grass_cfg["proj_dir"]
    if grass_cfg["gdal_data"]:
        os.environ["GDAL_DATA"] = grass_cfg["gdal_data"]
    if not os.environ.get("APPDATA"):
        os.environ["APPDATA"] = tmp_dir

    try:
        # Prepare working DEM (apply optional Gaussian smoothing before GRASS import)
        if smooth_surface:
            report_progress(15, "Applying Gaussian noise reduction to DEM...")
            from scipy import ndimage
            sm_arr = dem_arr.copy()
            fill_val = float(np.nanmedian(dem_arr[mask_valid])) if np.any(mask_valid) else 0.0
            sm_arr[~mask_valid] = fill_val
            sm_arr = ndimage.gaussian_filter(sm_arr, sigma=1.0)
            sm_arr[~mask_valid] = -9999.0
            drv = gdal.GetDriverByName("GTiff")
            out_ds = drv.Create(work_dem, dem_arr.shape[1], dem_arr.shape[0], 1, gdal.GDT_Float32)
            out_ds.SetGeoTransform(gt)
            if srs_wkt:
                out_ds.SetProjection(srs_wkt)
            out_ds.GetRasterBand(1).WriteArray(sm_arr.astype(np.float32))
            out_ds.GetRasterBand(1).SetNoDataValue(-9999.0)
            out_ds.FlushCache()
            out_ds = None
        else:
            pass

        import grass.script as gs

        report_progress(22, "Creating temporary GRASS project...")
        # Bootstrap GISRC for create_project() using a writable temp copy of demolocation
        demo_src = os.path.join(gisbase, "demolocation")
        demo_loc = os.path.join(tmp_dir, "demolocation")
        if os.path.isdir(demo_src):
            shutil.copytree(demo_src, demo_loc)
            with gs.setup.init(demo_loc):
                try:
                    gs.create_project(proj_dir, filename=work_dem)
                except Exception:
                    epsg_code = None
                    if srs_wkt:
                        srs_obj = osr.SpatialReference(srs_wkt)
                        epsg_code = srs_obj.GetAuthorityCode(None)
                    if epsg_code:
                        gs.create_project(proj_dir, epsg=str(epsg_code))
                    else:
                        gs.create_project(proj_dir, datum="WGS84")
        else:
            gs.create_project(proj_dir, filename=work_dem)

        with gs.setup.init(proj_dir):
            gs.run_command("r.in.gdal", input=work_dem, output="dem", flags="o", overwrite=True, quiet=True)
            gs.run_command("g.region", raster="dem", quiet=True)

            if mode == "fillsinks":
                report_progress(45, "Filling sinks with GRASS r.fill.dir...")
                fill_dir_exe = os.path.join(gisbase, "bin", "r.fill.dir.exe")
                if os.path.isfile(fill_dir_exe):
                    gs.run_command("r.fill.dir", input="dem", output="filled", direction="fdir_fill", overwrite=True, quiet=True)
                    gs.run_command("r.out.gdal", input="filled", output=tmp_filled_tif, format="GTiff", createopt="COMPRESS=LZW", overwrite=True, quiet=True)
                    gdal.Translate(tif_path, tmp_filled_tif, creationOptions=["COMPRESS=LZW", "TILED=YES"])
                else:
                    gdal.Translate(tif_path, work_dem, creationOptions=["COMPRESS=LZW", "TILED=YES"])
                report_progress(100, "Depression filling complete.")
                report_result(True, {"output_file": tif_path, "mode": mode, "engine": "grass"})
                return

            # Run r.watershed with Single Flow Direction (-s) for crisp, non-dispersed channels.
            # Using r.watershed's own stream= output ensures streams are continuous through
            # micro-pits and depressions (whereas r.stream.extract on unfilled DEM breaks at pits).
            report_progress(40, f"Running GRASS r.watershed (threshold: {thresh_desc})...")
            ws_kwargs = dict(
                elevation="dem",
                accumulation="accum",
                drainage="fdir",
                basin="basins",
                stream="streams_ras",
                threshold=eff_threshold,
                flags="s",
                overwrite=True,
                quiet=True,
            )
            gs.run_command("r.watershed", **ws_kwargs)

            gs.run_command("r.out.gdal", input="fdir", output=tmp_fdir_tif, format="GTiff", flags="c", createopt="COMPRESS=LZW", overwrite=True, quiet=True)
            gs.run_command("r.out.gdal", input="accum", output=tmp_accum_tif, format="GTiff", flags="c", createopt="COMPRESS=LZW", overwrite=True, quiet=True)

            if mode == "flowdir":
                fdir_ds = gdal.Open(tmp_fdir_tif)
                fdir_raw = fdir_ds.GetRasterBand(1).ReadAsArray()
                esri_fdir = _grass_fdir_to_esri(fdir_raw)
                fdir_ds = None
                drv = gdal.GetDriverByName("GTiff")
                out_f = drv.Create(tif_path, esri_fdir.shape[1], esri_fdir.shape[0], 1, gdal.GDT_Int16, options=["COMPRESS=LZW", "TILED=YES"])
                out_f.SetGeoTransform(gt)
                if srs_wkt:
                    out_f.SetProjection(srs_wkt)
                out_f.GetRasterBand(1).WriteArray(esri_fdir.astype(np.int16))
                out_f.GetRasterBand(1).SetNoDataValue(0)
                out_f.FlushCache()
                out_f = None
                report_progress(100, "Flow direction complete.")
                report_result(True, {"output_file": tif_path, "mode": mode, "engine": "grass"})
                return

            if mode == "flowaccum":
                acc_ds = gdal.Open(tmp_accum_tif)
                acc_raw = np.abs(acc_ds.GetRasterBand(1).ReadAsArray().astype(np.float32))
                acc_ds = None
                acc_raw[~mask_valid] = -9999.0
                drv = gdal.GetDriverByName("GTiff")
                out_a = drv.Create(tif_path, acc_raw.shape[1], acc_raw.shape[0], 1, gdal.GDT_Float32, options=["COMPRESS=LZW", "TILED=YES"])
                out_a.SetGeoTransform(gt)
                if srs_wkt:
                    out_a.SetProjection(srs_wkt)
                out_a.GetRasterBand(1).WriteArray(acc_raw)
                out_a.GetRasterBand(1).SetNoDataValue(-9999.0)
                out_a.FlushCache()
                out_a = None
                report_progress(100, "Flow accumulation complete.")
                report_result(True, {"output_file": tif_path, "mode": mode, "engine": "grass"})
                return

            report_progress(62, "Vectorizing continuous stream network (r.thin + r.to.vect)...")
            used_stream_order_addon = False
            if grass_cfg.get("has_stream_order"):
                try:
                    report_progress(70, "Computing Strahler order via r.stream.order...")
                    gs.run_command(
                        "r.stream.order",
                        stream_rast="streams_ras",
                        direction="fdir",
                        elevation="dem",
                        accumulation="accum",
                        strahler="strahler",
                        stream_vect="streams_ord_vec",
                        overwrite=True,
                        quiet=True,
                    )
                    gs.run_command("r.out.gdal", input="strahler", output=tmp_strahler_tif, format="GTiff", flags="c", createopt="COMPRESS=LZW", overwrite=True, quiet=True)
                    gs.run_command("v.out.ogr", input="streams_ord_vec", output=raw_streams_geo, format="GeoJSON", overwrite=True, quiet=True)
                    used_stream_order_addon = True
                except Exception:
                    used_stream_order_addon = False

            if not used_stream_order_addon:
                gs.run_command("r.thin", input="streams_ras", output="streams_thin", overwrite=True, quiet=True)
                gs.run_command("r.to.vect", input="streams_thin", output="streams_vec_raw", type="line", overwrite=True, quiet=True)
                v_build_exe = os.path.join(gisbase, "bin", "v.build.polylines.exe")
                if os.path.isfile(v_build_exe):
                    gs.run_command("v.build.polylines", input="streams_vec_raw", output="streams_vec", cats="first", overwrite=True, quiet=True)
                else:
                    gs.run_command("g.copy", vector="streams_vec_raw,streams_vec", overwrite=True, quiet=True)
                gs.run_command("r.out.gdal", input="streams_ras", output=tmp_strahler_tif, format="GTiff", flags="c", createopt="COMPRESS=LZW", overwrite=True, quiet=True)
                gs.run_command("v.out.ogr", input="streams_vec", output=raw_streams_geo, format="GeoJSON", overwrite=True, quiet=True)

            gs.run_command("r.out.gdal", input="basins", output=tmp_basins_tif, format="GTiff", createopt="COMPRESS=LZW", overwrite=True, quiet=True)

        # Post-processing outside GRASS session
        report_progress(80, "Computing basin topology & stream metrics...")
        b_ds = gdal.Open(tmp_basins_tif)
        subb_arr = b_ds.GetRasterBand(1).ReadAsArray().astype(np.int32)
        b_nd = b_ds.GetRasterBand(1).GetNoDataValue()
        b_ds = None
        if b_nd is not None:
            subb_arr = np.where((subb_arr == b_nd) | (~mask_valid), 0, subb_arr)
        else:
            subb_arr = np.where(~mask_valid, 0, subb_arr)

        # Filter out 1-2 pixel micro-slivers / edge artifacts when no explicit min_basin_area_m2 is given
        eff_min_basin_m2 = min_basin_area_m2
        if eff_min_basin_m2 is None:
            eff_min_basin_m2 = max(cell_area_m2 * 25.0, (eff_threshold * cell_area_m2) * 0.15)
        if eff_min_basin_m2 > 0:
            min_cells = max(1, int(round(eff_min_basin_m2 / cell_area_m2)))
            u_ids, u_cnts = np.unique(subb_arr[subb_arr > 0], return_counts=True)
            small_ids = u_ids[u_cnts < min_cells]
            if small_ids.size > 0:
                subb_arr[np.isin(subb_arr, small_ids)] = 0

        # Rewrite cleaned basins GeoTIFF if needed for polygonization / raster output
        drv = gdal.GetDriverByName("GTiff")
        clean_b_ds = drv.Create(tmp_basins_tif, subb_arr.shape[1], subb_arr.shape[0], 1, gdal.GDT_Int32, options=["COMPRESS=LZW", "TILED=YES"])
        clean_b_ds.SetGeoTransform(gt)
        if srs_wkt:
            clean_b_ds.SetProjection(srs_wkt)
        clean_b_ds.GetRasterBand(1).WriteArray(subb_arr)
        clean_b_ds.GetRasterBand(1).SetNoDataValue(0)
        clean_b_ds.FlushCache()
        clean_b_ds = None

        f_ds = gdal.Open(tmp_fdir_tif)
        pntr_arr = _grass_fdir_to_esri(f_ds.GetRasterBand(1).ReadAsArray())
        f_ds = None

        a_ds = gdal.Open(tmp_accum_tif)
        accum_arr = np.abs(a_ds.GetRasterBand(1).ReadAsArray().astype(np.float64))
        a_ds = None

        s_ds = gdal.Open(tmp_strahler_tif)
        strahler_arr = s_ds.GetRasterBand(1).ReadAsArray().astype(np.int32)
        s_nd = s_ds.GetRasterBand(1).GetNoDataValue()
        s_ds = None
        if s_nd is not None:
            strahler_arr = np.where(strahler_arr == s_nd, 0, strahler_arr)

        next_basin_map = _compute_downstream_basins(subb_arr, pntr_arr, accum_arr)
        basin_stats = _compute_basin_stats(subb_arr, dem_arr, mask_valid, accum_arr, strahler_arr, cell_size_m, cell_area_m2)

        if output_format in ("raster", "both"):
            gdal.Translate(tif_path, tmp_basins_tif if mode == "watershed" else tmp_strahler_tif, creationOptions=["COMPRESS=LZW", "TILED=YES"])

        # Format stream network GeoJSON
        stream_count = 0
        if (generate_streams or mode == "stream_network") and os.path.exists(raw_streams_geo):
            report_progress(85, "Vectorizing dendritic stream network...")
            with open(raw_streams_geo, "r", encoding="utf-8") as f:
                s_raw = json.load(f)

            raw_feats = s_raw.get("features", [])
            sample_pt = None
            for ft in raw_feats:
                gm = ft.get("geometry") or {}
                if gm.get("type") == "LineString":
                    c = gm.get("coordinates") or []
                    if c:
                        sample_pt = c[0]
                        break
            is_already_wgs = bool(sample_pt and abs(sample_pt[0]) <= 180.0 and abs(sample_pt[1]) <= 90.0)

            py_orders = {}
            if not used_stream_order_addon:
                py_orders = _compute_strahler_from_stream_features(
                    raw_feats, dem_arr, mask_valid, gt, is_already_wgs, is_geographic_crs, inv_transformer
                )

            s_out_features = []
            for idx, feat in enumerate(raw_feats):
                geom = feat.get("geometry")
                if not geom or geom.get("type") != "LineString":
                    continue
                coords = geom.get("coordinates", [])
                if len(coords) < 2:
                    continue

                p_sample = coords[0]
                feat_wgs = abs(p_sample[0]) <= 180.0 and abs(p_sample[1]) <= 90.0

                if mask_valid is not None:
                    mh, mw = mask_valid.shape
                    inv_det = (gt[1] * gt[5] - gt[2] * gt[4])
                    if abs(inv_det) > 1e-18:
                        kept = []
                        for pt in coords:
                            px, py = pt[0], pt[1]
                            if feat_wgs and not is_geographic_crs and inv_transformer is not None:
                                try:
                                    px, py = inv_transformer.transform(px, py)
                                except Exception:
                                    pass
                            dx = px - gt[0]
                            dy = py - gt[3]
                            c_idx = int(round((gt[5] * dx - gt[2] * dy) / inv_det))
                            r_idx = int(round((-gt[4] * dx + gt[1] * dy) / inv_det))
                            if 0 <= r_idx < mh and 0 <= c_idx < mw and mask_valid[r_idx, c_idx]:
                                kept.append(pt)
                        coords = kept
                        if len(coords) < 2:
                            continue
                length_m = 0.0
                if feat_wgs:
                    lat_rad = np.radians(p_sample[1])
                    m_lon = 111320.0 * np.cos(lat_rad)
                    m_lat = 110540.0
                    for j in range(1, len(coords)):
                        p0, p1 = coords[j - 1], coords[j]
                        length_m += float(np.hypot((p1[0] - p0[0]) * m_lon, (p1[1] - p0[1]) * m_lat))
                    wgs_coords = [[round(p[0], 7), round(p[1], 7)] for p in coords]
                else:
                    for j in range(1, len(coords)):
                        p0, p1 = coords[j - 1], coords[j]
                        length_m += float(np.hypot(p1[0] - p0[0], p1[1] - p0[1]))
                    if transformer:
                        try:
                            txs, tys = transformer.transform([p[0] for p in coords], [p[1] for p in coords])
                            wgs_coords = [[round(txs[k], 7), round(tys[k], 7)] for k in range(len(txs))]
                        except Exception:
                            wgs_coords = coords
                    else:
                        wgs_coords = coords

                if min_stream_len > 0 and length_m < min_stream_len:
                    continue

                if smooth_streams and len(wgs_coords) >= 3:
                    sm_coords = [wgs_coords[0]]
                    for j in range(len(wgs_coords) - 1):
                        p0, p1 = wgs_coords[j], wgs_coords[j + 1]
                        if j > 0:
                            sm_coords.append([round(0.75 * p0[0] + 0.25 * p1[0], 7), round(0.75 * p0[1] + 0.25 * p1[1], 7)])
                        if j < len(wgs_coords) - 2:
                            sm_coords.append([round(0.25 * p0[0] + 0.75 * p1[0], 7), round(0.25 * p0[1] + 0.75 * p1[1], 7)])
                    sm_coords.append(wgs_coords[-1])
                    wgs_coords = sm_coords

                s_props = feat.get("properties") or {}
                if used_stream_order_addon:
                    order = int(s_props.get("strahler") or s_props.get("STRAHLER") or s_props.get("order") or 1)
                else:
                    order = int(py_orders.get(idx, 1))
                stroke_color = STREAM_PALETTE.get(order, "#001a99")
                stroke_width = round(2.2 + min(4.0, (order - 1) * 0.8), 1)

                sx0, sy0 = coords[0][0], coords[0][1]
                sx1, sy1 = coords[-1][0], coords[-1][1]
                if feat_wgs and not is_geographic_crs and inv_transformer is not None:
                    try:
                        sx0, sy0 = inv_transformer.transform(sx0, sy0)
                        sx1, sy1 = inv_transformer.transform(sx1, sy1)
                    except Exception:
                        pass
                start_elev = _sample_dem_elev(dem_arr, mask_valid, gt, sx0, sy0)
                end_elev = _sample_dem_elev(dem_arr, mask_valid, gt, sx1, sy1)
                slope_pct = round(abs(start_elev - end_elev) / length_m * 100.0, 2) if (start_elev is not None and end_elev is not None and length_m > 0.1) else None

                s_out_features.append({
                    "type": "Feature",
                    "geometry": {"type": "LineString", "coordinates": wgs_coords},
                    "properties": {
                        "StreamId": len(s_out_features) + 1,
                        "Order": order,
                        "Length_m": round(length_m, 1),
                        "StartElev_m": round(start_elev, 2) if start_elev is not None else None,
                        "EndElev_m": round(end_elev, 2) if end_elev is not None else None,
                        "Slope_pct": slope_pct,
                        "color": stroke_color,
                        "strokeColor": stroke_color,
                        "strokeWidth": stroke_width,
                    },
                })

            target_stream_file = streams_path if mode == "watershed" else geojson_path
            with open(target_stream_file, "w", encoding="utf-8") as f:
                json.dump({"type": "FeatureCollection", "features": s_out_features}, f)
            stream_count = len(s_out_features)

        # Vectorize catchment basins
        num_basins = 0
        total_area_ha = 0.0
        if mode == "watershed" and (vectorize or output_format in ("vector", "both")):
            report_progress(92, "Vectorizing catchment basins into solid polygons...")
            subb_ds = gdal.Open(tmp_basins_tif)
            band = subb_ds.GetRasterBand(1)
            mem_drv = ogr.GetDriverByName("MEM") or ogr.GetDriverByName("Memory")
            mem_ds = mem_drv.CreateDataSource("mem")
            srs = osr.SpatialReference()
            if srs_wkt:
                srs.ImportFromWkt(srs_wkt)
            layer = mem_ds.CreateLayer("basins", srs, ogr.wkbPolygon)
            layer.CreateField(ogr.FieldDefn("BasinId", ogr.OFTInteger))
            gdal.Polygonize(band, band, layer, 0, ["8CONNECTED=8"], callback=None)
            subb_ds = None

            by_id = {}
            for f in layer:
                bid = f.GetField("BasinId")
                if bid is None or bid <= 0:
                    continue
                g = f.GetGeometryRef()
                if g is None:
                    continue
                try:
                    sg = shape(json.loads(g.ExportToJson()))
                    if not sg.is_valid:
                        sg = sg.buffer(0)
                    if not sg.is_empty:
                        by_id.setdefault(bid, []).append(sg)
                except Exception:
                    continue
            mem_ds = None

            b_out_features = []
            for bid, geoms in sorted(by_id.items()):
                try:
                    u = unary_union(geoms) if len(geoms) > 1 else geoms[0]
                    if u.is_empty:
                        continue
                    # Simplify pixel-staircase boundaries to keep high-res drone GeoJSONs compact for WebGL rendering
                    simp_tol = (cell_size_m * 0.5) if not is_geographic_crs else (abs(float(gt[1])) * 0.5)
                    if simp_tol > 0:
                        u_simp = u.simplify(simp_tol, preserve_topology=True)
                        if not u_simp.is_empty:
                            u = u_simp
                    if is_geographic_crs and metric_transformer is not None:
                        u_metric = transform(metric_transformer.transform, u)
                        area_m2, perim_m = float(u_metric.area), float(u_metric.length)
                    else:
                        area_m2, perim_m = float(u.area), float(u.length)
                    if area_m2 <= 0.0:
                        continue

                    if transformer and not is_geographic_crs:
                        try:
                            u_wgs = transform(transformer.transform, u)
                        except Exception:
                            u_wgs = u
                    else:
                        u_wgs = u

                    b_idx = len(b_out_features)
                    hex_color = HEX_PALETTE[b_idx % len(HEX_PALETTE)]
                    next_bid = next_basin_map.get(int(bid))
                    b_stat = basin_stats.get(int(bid), {})
                    compactness = round(perim_m / (2.0 * float(np.sqrt(np.pi * area_m2))), 3) if area_m2 > 0 else None
                    geom_dict = mapping(u_wgs)
                    if "coordinates" in geom_dict:
                        geom_dict["coordinates"] = _round_geojson_coords(geom_dict["coordinates"], 7)

                    b_out_features.append({
                        "type": "Feature",
                        "geometry": geom_dict,
                        "properties": {
                            "BasinId": int(bid),
                            "StreamId": int(bid),
                            "NextBasinId": int(next_bid) if next_bid is not None else None,
                            "StrahlerOrder": b_stat.get("StrahlerOrder", 0),
                            "Name": f"Catchment #{int(bid)}",
                            "Area_ha": round(area_m2 / 10000.0, 3),
                            "Area_km2": round(area_m2 / 1e6, 4),
                            "Area_m2": round(area_m2, 1),
                            "UpstreamArea_ha": b_stat.get("UpstreamArea_ha"),
                            "Perimeter_m": round(perim_m, 1),
                            "Compactness": compactness,
                            "MinElev_m": b_stat.get("MinElev_m"),
                            "MaxElev_m": b_stat.get("MaxElev_m"),
                            "MeanElev_m": b_stat.get("MeanElev_m"),
                            "Relief_m": b_stat.get("Relief_m"),
                            "MeanSlope_deg": b_stat.get("MeanSlope_deg"),
                            "color": hex_color,
                            "fillColor": hex_color,
                            "strokeColor": "#0f172a",
                            "strokeWidth": 1.2,
                            "opacity": 1.0,
                            "fillOpacity": 1.0,
                        },
                    })
                    total_area_ha += area_m2 / 10000.0
                except Exception:
                    continue

            with open(geojson_path, "w", encoding="utf-8") as f:
                json.dump({"type": "FeatureCollection", "features": b_out_features}, f)
            num_basins = len(b_out_features)

        primary_out = geojson_path if (vectorize and output_format != "raster" and os.path.exists(geojson_path)) else tif_path
        report_progress(100, f"GRASS watershed delineation complete: {num_basins} catchments ({total_area_ha:,.1f} ha, {stream_count} streams)")
        report_result(True, {
            "output_file": primary_out,
            "raster_file": tif_path if os.path.exists(tif_path) else None,
            "vector_file": geojson_path if os.path.exists(geojson_path) else None,
            "streams_file": streams_path if (os.path.exists(streams_path) and generate_streams) else None,
            "mode": mode,
            "threshold": threshold,
            "num_basins": num_basins,
            "total_area_ha": round(total_area_ha, 2),
            "feature_count": num_basins,
            "engine": "grass",
        })
    finally:
        shutil.rmtree(tmp_dir, ignore_errors=True)
