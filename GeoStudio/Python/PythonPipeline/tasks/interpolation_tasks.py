# -*- coding: utf-8 -*-
"""
GeoStudio Python Pipeline - Spatial Interpolation & Kriging Tasks
Supports CSV, Excel (XLSX), and Vector point inputs (SHP, GPKG, GeoJSON, GeoParquet).
Raster/TIFF inputs are explicitly excluded.

Methods:
- Ordinary Kriging (local k-NN moving neighborhood + variogram auto-fit)
- Universal Kriging (linear spatial drift + variogram auto-fit)
- Simple Kriging (stationary mean + variogram auto-fit)
- IDW (Inverse Distance Weighting)
- Spline (RBFInterpolator: thin_plate_spline / cubic / multiquadric)
- Natural Neighbor (Delaunay linear interpolation)

Outputs:
- Interpolated GeoTIFF surface
- Optional Prediction Variance GeoTIFF (Kriging)
- Optional Contour Lines (GeoJSON / GPKG / SHP)
- Optional Cross-Validation points table (CSV / GPKG)
- Leave-One-Out / K-Fold Cross-Validation metrics (RMSE, MAE, R2)
"""

import os
import math
import json
import numpy as np

from common import report_progress, report_result, parse_json_param


RASTER_EXTENSIONS = {".tif", ".tiff", ".dem", ".vrt", ".img", ".ecw", ".jp2"}


def _utm_epsg_from_lonlat(lon: float, lat: float) -> int:
    zone = int(math.floor((lon + 180.0) / 6.0)) + 1
    zone = max(1, min(60, zone))
    return (32600 + zone) if lat >= 0 else (32700 + zone)


def _load_points(input_path: str, opts: dict):
    """Load point coordinates (x, y), values (z), and CRS from CSV, XLSX, or Vector."""
    ext = os.path.splitext(input_path)[1].lower()
    if ext in RASTER_EXTENSIONS:
        raise ValueError(
            f"Unsupported input format '{ext}'. Spatial Interpolation only accepts "
            "CSV, Excel (XLSX), or Vector point files (SHP, GPKG, GeoJSON, GeoParquet), not TIFF/raster files."
        )

    x_field = opts.get("x_field") or ""
    y_field = opts.get("y_field") or ""
    z_field = opts.get("z_field") or ""
    input_crs = opts.get("input_crs") or "EPSG:4326"
    sheet_name = opts.get("sheet_name") or 0

    if not z_field:
        raise ValueError("A numeric value (Z) attribute field must be specified.")

    if ext in {".csv", ".txt"}:
        import pandas as pd
        df = pd.read_csv(input_path)
        if not x_field or not y_field:
            raise ValueError("X and Y coordinate column names are required for CSV input.")
        for col in (x_field, y_field, z_field):
            if col not in df.columns:
                raise ValueError(f"Column '{col}' not found in CSV. Available: {list(df.columns)}")
        x = pd.to_numeric(df[x_field], errors="coerce").to_numpy(dtype=np.float64)
        y = pd.to_numeric(df[y_field], errors="coerce").to_numpy(dtype=np.float64)
        z = pd.to_numeric(df[z_field], errors="coerce").to_numpy(dtype=np.float64)
        crs_str = input_crs

    elif ext in {".xlsx", ".xls"}:
        import pandas as pd
        df = pd.read_excel(input_path, sheet_name=sheet_name)
        if not x_field or not y_field:
            raise ValueError("X and Y coordinate column names are required for Excel input.")
        for col in (x_field, y_field, z_field):
            if col not in df.columns:
                raise ValueError(f"Column '{col}' not found in Excel sheet. Available: {list(df.columns)}")
        x = pd.to_numeric(df[x_field], errors="coerce").to_numpy(dtype=np.float64)
        y = pd.to_numeric(df[y_field], errors="coerce").to_numpy(dtype=np.float64)
        z = pd.to_numeric(df[z_field], errors="coerce").to_numpy(dtype=np.float64)
        crs_str = input_crs

    else:
        import geopandas as gpd
        import pandas as pd

        if ext in {".parquet", ".geoparquet"}:
            gdf = gpd.read_parquet(input_path)
        else:
            gdf = gpd.read_file(input_path)

        if gdf.empty:
            raise ValueError("Input vector dataset contains no features.")
        if z_field not in gdf.columns:
            raise ValueError(f"Attribute field '{z_field}' not found. Available: {list(gdf.columns)}")

        geom = gdf.geometry
        valid_geom = geom.notna() & ~geom.is_empty
        gdf = gdf[valid_geom].copy()
        if gdf.empty:
            raise ValueError("Input vector dataset has no valid geometries.")

        # Use point coordinates directly or centroids for non-point geometries
        pts = gdf.geometry.apply(lambda g: g if g.geom_type == "Point" else g.centroid)
        x = pts.x.to_numpy(dtype=np.float64)
        y = pts.y.to_numpy(dtype=np.float64)
        z = pd.to_numeric(gdf[z_field], errors="coerce").to_numpy(dtype=np.float64)
        crs_str = gdf.crs.to_wkt() if gdf.crs is not None else input_crs

    mask = np.isfinite(x) & np.isfinite(y) & np.isfinite(z)
    x, y, z = x[mask], y[mask], z[mask]
    if len(x) < 3:
        raise ValueError(f"At least 3 valid numeric points are required for interpolation (found {len(x)}).")

    return x, y, z, crs_str


def _reproject_points_to_metric(x: np.ndarray, y: np.ndarray, src_crs_str: str, target_crs_str: str | None = None):
    """Reproject points into a projected metric CRS (auto-UTM if source is geographic)."""
    from osgeo import osr

    src_srs = osr.SpatialReference()
    if src_crs_str.upper().startswith("EPSG:"):
        src_srs.ImportFromEPSG(int(src_crs_str.split(":")[1]))
    else:
        src_srs.SetFromUserInput(src_crs_str)
    src_srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)

    dst_srs = osr.SpatialReference()
    if target_crs_str:
        if target_crs_str.upper().startswith("EPSG:"):
            dst_srs.ImportFromEPSG(int(target_crs_str.split(":")[1]))
        else:
            dst_srs.SetFromUserInput(target_crs_str)
        dst_srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
    elif src_srs.IsGeographic():
        # Transform centroid to WGS84 to pick UTM zone reliably
        wgs84 = osr.SpatialReference()
        wgs84.ImportFromEPSG(4326)
        wgs84.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
        ct_wgs = osr.CoordinateTransformation(src_srs, wgs84)
        cx, cy, _ = ct_wgs.TransformPoint(float(np.mean(x)), float(np.mean(y)))
        utm_epsg = _utm_epsg_from_lonlat(cx, cy)
        dst_srs.ImportFromEPSG(utm_epsg)
        dst_srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
    else:
        dst_srs = src_srs.Clone()
        dst_srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)

    if src_srs.IsSame(dst_srs):
        return x, y, dst_srs

    ct = osr.CoordinateTransformation(src_srs, dst_srs)
    coords = ct.TransformPoints(np.column_stack([x, y]).tolist())
    xr = np.array([c[0] for c in coords], dtype=np.float64)
    yr = np.array([c[1] for c in coords], dtype=np.float64)
    return xr, yr, dst_srs


def _deduplicate_points(x: np.ndarray, y: np.ndarray, z: np.ndarray, tol: float = 1e-4):
    """Average coincident points within tolerance to avoid singular Kriging matrices."""
    if len(x) <= 1:
        return x, y, z
    qx = np.round(x / tol).astype(np.int64)
    qy = np.round(y / tol).astype(np.int64)
    buckets = {}
    for i in range(len(x)):
        key = (int(qx[i]), int(qy[i]))
        if key not in buckets:
            buckets[key] = [x[i], y[i], z[i], 1]
        else:
            b = buckets[key]
            b[0] += x[i]
            b[1] += y[i]
            b[2] += z[i]
            b[3] += 1
    out_x = np.array([b[0] / b[3] for b in buckets.values()], dtype=np.float64)
    out_y = np.array([b[1] / b[3] for b in buckets.values()], dtype=np.float64)
    out_z = np.array([b[2] / b[3] for b in buckets.values()], dtype=np.float64)
    return out_x, out_y, out_z


# ---------------------------------------------------------------------------
# Variogram Models & Fitting
# ---------------------------------------------------------------------------

def _semivariance(h: np.ndarray, model: str, nugget: float, sill: float, vrange: float) -> np.ndarray:
    """Evaluate semivariogram gamma(h). Here 'sill' is total sill (nugget + partial_sill)."""
    h = np.asarray(h, dtype=np.float64)
    psill = max(1e-12, sill - nugget)
    r = max(1e-9, vrange)
    gamma = np.zeros_like(h, dtype=np.float64)
    pos = h > 0

    if model == "spherical":
        hr = np.minimum(h[pos] / r, 1.0)
        gamma[pos] = nugget + psill * (1.5 * hr - 0.5 * hr ** 3)
    elif model == "exponential":
        gamma[pos] = nugget + psill * (1.0 - np.exp(-3.0 * h[pos] / r))
    elif model == "gaussian":
        gamma[pos] = nugget + psill * (1.0 - np.exp(-3.0 * (h[pos] / r) ** 2))
    elif model == "linear":
        slope = psill / r
        gamma[pos] = nugget + slope * h[pos]
    elif model == "power":
        gamma[pos] = nugget + psill * ((h[pos] / r) ** 1.5)
    else:
        hr = np.minimum(h[pos] / r, 1.0)
        gamma[pos] = nugget + psill * (1.5 * hr - 0.5 * hr ** 3)

    return gamma


def _fit_variogram(x: np.ndarray, y: np.ndarray, z: np.ndarray, model: str, nlags: int = 12):
    """Compute empirical semivariogram and fit (nugget, sill, range) via bounded least-squares."""
    from scipy.spatial.distance import pdist
    from scipy.optimize import curve_fit

    n = len(x)
    # Subsample if huge so pairwise variogram fitting stays fast
    if n > 1200:
        rng = np.random.default_rng(42)
        idx = rng.choice(n, size=1200, replace=False)
        xs, ys, zs = x[idx], y[idx], z[idx]
    else:
        xs, ys, zs = x, y, z

    coords = np.column_stack([xs, ys])
    dists = pdist(coords)
    sq_diffs = 0.5 * (pdist(zs.reshape(-1, 1)) ** 2)

    var_z = float(np.var(z)) if np.var(z) > 0 else 1.0
    max_dist = float(np.max(dists)) * 0.6 if len(dists) > 0 else 100.0
    max_dist = max(max_dist, 1e-3)

    bins = np.linspace(0.0, max_dist, nlags + 1)
    lag_h = []
    lag_g = []
    for i in range(nlags):
        m = (dists > bins[i]) & (dists <= bins[i + 1])
        if np.sum(m) >= 3:
            lag_h.append(float(np.mean(dists[m])))
            lag_g.append(float(np.mean(sq_diffs[m])))

    if len(lag_h) < 3:
        return max(0.0, 0.05 * var_z), max(1e-6, var_z), max_dist * 0.5

    lag_h_arr = np.array(lag_h, dtype=np.float64)
    lag_g_arr = np.array(lag_g, dtype=np.float64)

    p0 = [max(0.0, 0.05 * var_z), max(1e-6, var_z), max_dist * 0.5]
    lower = [0.0, 1e-9, max_dist * 0.02]
    upper = [var_z * 2.0, var_z * 5.0 + 1e-6, max_dist * 3.0]

    try:
        popt, _ = curve_fit(
            lambda h, nug, sil, rng_v: _semivariance(h, model, nug, max(sil, nug + 1e-9), rng_v),
            lag_h_arr,
            lag_g_arr,
            p0=p0,
            bounds=(lower, upper),
            maxfev=2000,
        )
        nugget = float(popt[0])
        sill = float(max(popt[1], nugget + 1e-9))
        vrange = float(popt[2])
        return nugget, sill, vrange
    except Exception:
        return p0[0], max(p0[1], p0[0] + 1e-9), p0[2]


# ---------------------------------------------------------------------------
# Local Kriging & Deterministic Interpolators
# ---------------------------------------------------------------------------

def _krige_points(
    qx: np.ndarray,
    qy: np.ndarray,
    sx: np.ndarray,
    sy: np.ndarray,
    sz: np.ndarray,
    mode: str,
    model: str,
    nugget: float,
    sill: float,
    vrange: float,
    max_neighbors: int = 24,
    search_radius: float | None = None,
    tree=None,
    skip_self_dist_eps: float = 0.0,
):
    """Evaluate Ordinary, Universal, or Simple Kriging at query points (qx, qy)."""
    from scipy.spatial import cKDTree

    if tree is None:
        tree = cKDTree(np.column_stack([sx, sy]))

    k = min(max_neighbors + (1 if skip_self_dist_eps > 0 else 0), len(sx))
    query_coords = np.column_stack([qx, qy])
    dists, idxs = tree.query(query_coords, k=k)
    if k == 1:
        dists = dists[:, np.newaxis]
        idxs = idxs[:, np.newaxis]

    m_pts = len(qx)
    pred = np.full(m_pts, np.nan, dtype=np.float64)
    var = np.full(m_pts, np.nan, dtype=np.float64)
    global_mean = float(np.mean(sz))

    # Fast GPU batched path for Ordinary & Simple Kriging on dense prediction grids
    if (
        m_pts >= 256
        and k >= 2
        and mode != "universal_kriging"
        and skip_self_dist_eps <= 0
        and (search_radius is None or search_radius <= 0)
    ):
        from core.shared.gpu_utils import gpu_batched_solve

        lx = sx[idxs]  # (m_pts, k)
        ly = sy[idxs]
        lz = sz[idxs]
        h_mat = np.hypot(lx[:, :, None] - lx[:, None, :], ly[:, :, None] - ly[:, None, :])
        g_mat = _semivariance(h_mat, model, nugget, sill, vrange)
        idx_diag = np.arange(k)
        k_vec = _semivariance(dists, model, nugget, sill, vrange)

        if mode == "simple_kriging":
            a_mats = sill - g_mat
            a_mats[:, idx_diag, idx_diag] = sill + 1e-10
            rhs_vecs = sill - k_vec
        else:
            a_mats = np.ones((m_pts, k + 1, k + 1), dtype=np.float64)
            g_mat[:, idx_diag, idx_diag] = 1e-10
            a_mats[:, :k, :k] = g_mat
            a_mats[:, k, k] = 0.0
            rhs_vecs = np.ones((m_pts, k + 1), dtype=np.float64)
            rhs_vecs[:, :k] = k_vec

        sol = gpu_batched_solve(a_mats, rhs_vecs)
        if sol is not None:
            if mode == "simple_kriging":
                pred = global_mean + np.sum(sol * (lz - global_mean), axis=1)
                var = np.maximum(0.0, sill - np.sum(sol * rhs_vecs, axis=1))
            else:
                w = sol[:, :k]
                pred = np.sum(w * lz, axis=1)
                var = np.maximum(0.0, np.sum(sol * rhs_vecs, axis=1))
            exact = dists[:, 0] < 1e-9
            if np.any(exact):
                pred[exact] = sz[idxs[exact, 0]]
                var[exact] = 0.0
            return pred, var

    for i in range(m_pts):
        nb_idx = idxs[i]
        nb_d = dists[i]

        if skip_self_dist_eps > 0:
            keep = nb_d > skip_self_dist_eps
            nb_idx = nb_idx[keep][:max_neighbors]
            nb_d = nb_d[keep][:max_neighbors]

        if search_radius is not None and search_radius > 0:
            keep_r = nb_d <= search_radius
            nb_idx = nb_idx[keep_r]
            nb_d = nb_d[keep_r]

        n_nb = len(nb_idx)
        if n_nb == 0:
            continue
        if n_nb == 1:
            pred[i] = sz[nb_idx[0]]
            var[i] = _semivariance(np.array([nb_d[0]]), model, nugget, sill, vrange)[0]
            continue

        # Exact hit at sample location
        if nb_d[0] < 1e-9:
            pred[i] = sz[nb_idx[0]]
            var[i] = 0.0
            continue

        lx = sx[nb_idx]
        ly = sy[nb_idx]
        lz = sz[nb_idx]

        dx = lx[:, None] - lx[None, :]
        dy = ly[:, None] - ly[None, :]
        h_mat = np.hypot(dx, dy)
        g_mat = _semivariance(h_mat, model, nugget, sill, vrange)
        # Ensure zero diagonal + tiny jitter for numerical stability
        np.fill_diagonal(g_mat, 1e-10)

        k_vec = _semivariance(nb_d, model, nugget, sill, vrange)

        if mode == "simple_kriging":
            # Covariance C(h) = sill - gamma(h)
            c_mat = sill - g_mat
            np.fill_diagonal(c_mat, sill + 1e-10)
            c_vec = sill - k_vec
            try:
                w = np.linalg.solve(c_mat, c_vec)
                pred[i] = global_mean + float(np.dot(w, lz - global_mean))
                var[i] = max(0.0, float(sill - np.dot(w, c_vec)))
            except np.linalg.LinAlgError:
                w = np.linalg.lstsq(c_mat, c_vec, rcond=None)[0]
                pred[i] = global_mean + float(np.dot(w, lz - global_mean))
                var[i] = max(0.0, float(sill - np.dot(w, c_vec)))

        elif mode == "universal_kriging" and n_nb >= 4:
            # Linear drift: 1, x_local, y_local (centered for conditioning)
            cx = lx - qx[i]
            cy = ly - qy[i]
            scale = max(float(np.max(nb_d)), 1.0)
            cx /= scale
            cy /= scale

            a_mat = np.zeros((n_nb + 3, n_nb + 3), dtype=np.float64)
            a_mat[:n_nb, :n_nb] = g_mat
            a_mat[:n_nb, n_nb] = 1.0
            a_mat[:n_nb, n_nb + 1] = cx
            a_mat[:n_nb, n_nb + 2] = cy
            a_mat[n_nb, :n_nb] = 1.0
            a_mat[n_nb + 1, :n_nb] = cx
            a_mat[n_nb + 2, :n_nb] = cy

            rhs = np.zeros(n_nb + 3, dtype=np.float64)
            rhs[:n_nb] = k_vec
            rhs[n_nb] = 1.0
            # At query point, centered cx=0, cy=0 -> rhs[n_nb+1] = 0, rhs[n_nb+2] = 0

            try:
                sol = np.linalg.solve(a_mat, rhs)
            except np.linalg.LinAlgError:
                sol = np.linalg.lstsq(a_mat, rhs, rcond=None)[0]

            w = sol[:n_nb]
            pred[i] = float(np.dot(w, lz))
            var[i] = max(0.0, float(np.dot(sol, rhs)))

        else:
            # Ordinary Kriging
            a_mat = np.ones((n_nb + 1, n_nb + 1), dtype=np.float64)
            a_mat[:n_nb, :n_nb] = g_mat
            a_mat[n_nb, n_nb] = 0.0

            rhs = np.ones(n_nb + 1, dtype=np.float64)
            rhs[:n_nb] = k_vec

            try:
                sol = np.linalg.solve(a_mat, rhs)
            except np.linalg.LinAlgError:
                sol = np.linalg.lstsq(a_mat, rhs, rcond=None)[0]

            w = sol[:n_nb]
            pred[i] = float(np.dot(w, lz))
            var[i] = max(0.0, float(np.dot(w, k_vec) + sol[n_nb]))

    return pred, var


def _idw_points(
    qx: np.ndarray,
    qy: np.ndarray,
    sx: np.ndarray,
    sy: np.ndarray,
    sz: np.ndarray,
    power: float = 2.0,
    max_neighbors: int = 16,
    search_radius: float | None = None,
    tree=None,
    skip_self_dist_eps: float = 0.0,
):
    from scipy.spatial import cKDTree

    if tree is None:
        tree = cKDTree(np.column_stack([sx, sy]))

    k = min(max_neighbors + (1 if skip_self_dist_eps > 0 else 0), len(sx))
    dists, idxs = tree.query(np.column_stack([qx, qy]), k=k)
    if k == 1:
        dists = dists[:, np.newaxis]
        idxs = idxs[:, np.newaxis]

    if skip_self_dist_eps <= 0 and (search_radius is None or search_radius <= 0):
        exact = dists[:, 0] < 1e-9
        safe_d = np.where(dists < 1e-9, 1.0, dists)
        w = 1.0 / (safe_d ** power)
        pred = np.sum(w * sz[idxs], axis=1) / np.sum(w, axis=1)
        if np.any(exact):
            pred[exact] = sz[idxs[exact, 0]]
        return pred

    pred = np.full(len(qx), np.nan, dtype=np.float64)
    for i in range(len(qx)):
        nb_d = dists[i]
        nb_idx = idxs[i]
        if skip_self_dist_eps > 0:
            keep = nb_d > skip_self_dist_eps
            nb_d = nb_d[keep][:max_neighbors]
            nb_idx = nb_idx[keep][:max_neighbors]
        if search_radius is not None and search_radius > 0:
            keep_r = nb_d <= search_radius
            nb_d = nb_d[keep_r]
            nb_idx = nb_idx[keep_r]
        if len(nb_idx) == 0:
            continue
        if nb_d[0] < 1e-9:
            pred[i] = sz[nb_idx[0]]
            continue
        w = 1.0 / (nb_d ** power)
        pred[i] = float(np.dot(w, sz[nb_idx]) / np.sum(w))
    return pred


def _spline_points(qx: np.ndarray, qy: np.ndarray, sx: np.ndarray, sy: np.ndarray, sz: np.ndarray, kernel: str = "thin_plate_spline", neighbors: int = 32):
    from scipy.interpolate import RBFInterpolator

    pts = np.column_stack([sx, sy])
    k = min(neighbors, len(sx)) if len(sx) > 250 else None
    rbf = RBFInterpolator(pts, sz, kernel=kernel, neighbors=k, smoothing=1e-6)
    return rbf(np.column_stack([qx, qy]))


def _natural_neighbor_points(qx: np.ndarray, qy: np.ndarray, sx: np.ndarray, sy: np.ndarray, sz: np.ndarray):
    from scipy.interpolate import LinearNDInterpolator
    interp = LinearNDInterpolator(np.column_stack([sx, sy]), sz, fill_value=np.nan)
    return interp(np.column_stack([qx, qy]))


# ---------------------------------------------------------------------------
# Cross-Validation & Raster / Contour / Table Writers
# ---------------------------------------------------------------------------

def _cross_validate(
    sx: np.ndarray,
    sy: np.ndarray,
    sz: np.ndarray,
    mode: str,
    model: str,
    nugget: float,
    sill: float,
    vrange: float,
    max_neighbors: int,
    search_radius: float | None,
    idw_power: float,
    spline_kernel: str,
):
    """Run Leave-One-Out CV (or 250-point subsample for large datasets)."""
    from scipy.spatial import cKDTree

    n = len(sx)
    if n > 250:
        rng = np.random.default_rng(42)
        eval_idx = np.sort(rng.choice(n, size=250, replace=False))
    else:
        eval_idx = np.arange(n)

    qx, qy, qz = sx[eval_idx], sy[eval_idx], sz[eval_idx]
    tree = cKDTree(np.column_stack([sx, sy]))

    if mode in {"ordinary_kriging", "universal_kriging", "simple_kriging"}:
        pred, var = _krige_points(
            qx, qy, sx, sy, sz, mode, model, nugget, sill, vrange,
            max_neighbors=max_neighbors, search_radius=search_radius,
            tree=tree, skip_self_dist_eps=1e-9,
        )
    elif mode == "idw":
        pred = _idw_points(
            qx, qy, sx, sy, sz, power=idw_power, max_neighbors=max_neighbors,
            search_radius=search_radius, tree=tree, skip_self_dist_eps=1e-9,
        )
        var = np.full_like(pred, np.nan)
    elif mode == "spline":
        pred = np.empty(len(eval_idx), dtype=np.float64)
        for j, idx in enumerate(eval_idx):
            mask = np.ones(n, dtype=bool)
            mask[idx] = False
            pred[j] = _spline_points(
                np.array([sx[idx]]), np.array([sy[idx]]),
                sx[mask], sy[mask], sz[mask], kernel=spline_kernel, neighbors=max_neighbors,
            )[0]
        var = np.full_like(pred, np.nan)
    else:  # natural_neighbor
        pred = np.empty(len(eval_idx), dtype=np.float64)
        for j, idx in enumerate(eval_idx):
            mask = np.ones(n, dtype=bool)
            mask[idx] = False
            pred[j] = _natural_neighbor_points(
                np.array([sx[idx]]), np.array([sy[idx]]),
                sx[mask], sy[mask], sz[mask],
            )[0]
        var = np.full_like(pred, np.nan)

    valid = np.isfinite(pred)
    if np.sum(valid) < 2:
        return {"rmse": None, "mae": None, "r2": None}, qx, qy, qz, pred, var

    err = pred[valid] - qz[valid]
    rmse = float(np.sqrt(np.mean(err ** 2)))
    mae = float(np.mean(np.abs(err)))
    ss_res = float(np.sum(err ** 2))
    ss_tot = float(np.sum((qz[valid] - np.mean(qz[valid])) ** 2))
    r2 = float(1.0 - ss_res / ss_tot) if ss_tot > 1e-12 else 0.0
    return {"rmse": rmse, "mae": mae, "r2": r2}, qx, qy, qz, pred, var


def _write_geotiff(out_path: str, array_2d: np.ndarray, min_x: float, max_y: float, cell_size: float, srs, nodata: float = -9999.0):
    from osgeo import gdal
    gdal.UseExceptions()

    rows, cols = array_2d.shape
    os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
    if os.path.exists(out_path):
        try:
            os.remove(out_path)
        except Exception:
            pass

    drv = gdal.GetDriverByName("GTiff")
    ds = drv.Create(
        out_path, cols, rows, 1, gdal.GDT_Float32,
        options=["COMPRESS=LZW", "TILED=YES", "PREDICTOR=3"]
    )
    ds.SetGeoTransform([min_x, cell_size, 0.0, max_y, 0.0, -cell_size])
    ds.SetProjection(srs.ExportToWkt())

    band = ds.GetRasterBand(1)
    band.SetNoDataValue(nodata)
    out_arr = np.where(np.isfinite(array_2d), array_2d, nodata).astype(np.float32)
    band.WriteArray(out_arr)
    band.ComputeStatistics(False)
    ds.FlushCache()
    ds = None


def _generate_contours(raster_path: str, contour_path: str, interval: float):
    from osgeo import gdal, ogr, osr
    gdal.UseExceptions()

    ds_in = gdal.Open(raster_path, gdal.GA_ReadOnly)
    band = ds_in.GetRasterBand(1)
    nodata = band.GetNoDataValue()
    srs_in = osr.SpatialReference()
    srs_in.ImportFromWkt(ds_in.GetProjection())

    drv_mem = ogr.GetDriverByName("MEM")
    mem_ds = drv_mem.CreateDataSource("")
    mem_lyr = mem_ds.CreateLayer("contours", srs_in, ogr.wkbLineString)
    mem_lyr.CreateField(ogr.FieldDefn("ID", ogr.OFTInteger))
    mem_lyr.CreateField(ogr.FieldDefn("ELEV", ogr.OFTReal))

    use_nd = 1 if nodata is not None else 0
    nd_val = float(nodata) if nodata is not None else -9999.0
    gdal.ContourGenerate(band, interval, 0.0, [], use_nd, nd_val, mem_lyr, 0, 1)

    target_srs = osr.SpatialReference()
    target_srs.ImportFromEPSG(4326)
    target_srs.SetAxisMappingStrategy(osr.OAMS_TRADITIONAL_GIS_ORDER)
    ct = osr.CoordinateTransformation(srs_in, target_srs)

    if os.path.exists(contour_path):
        os.remove(contour_path)
    drv_json = ogr.GetDriverByName("GeoJSON")
    out_ds = drv_json.CreateDataSource(contour_path)
    out_lyr = out_ds.CreateLayer("contours", target_srs, ogr.wkbLineString)
    out_lyr.CreateField(ogr.FieldDefn("ID", ogr.OFTInteger))
    out_lyr.CreateField(ogr.FieldDefn("ELEV", ogr.OFTReal))

    for feat in mem_lyr:
        geom = feat.GetGeometryRef()
        if not geom or geom.IsEmpty():
            continue
        g_clone = geom.Clone()
        g_clone.Transform(ct)
        out_f = ogr.Feature(out_lyr.GetLayerDefn())
        out_f.SetGeometry(g_clone)
        out_f.SetField("ID", feat.GetField("ID"))
        out_f.SetField("ELEV", feat.GetField("ELEV"))
        out_lyr.CreateFeature(out_f)

    out_ds = None
    ds_in = None


def task_spatial_interpolation(args):
    """Main entry point for Spatial Interpolation & Kriging."""
    report_progress(5, "Loading point dataset...")
    opts = parse_json_param(args.param1, {})
    mode = (args.mode or opts.get("method") or "ordinary_kriging").lower()

    in_path = args.input
    if not in_path or not os.path.exists(in_path):
        raise FileNotFoundError(f"Input file does not exist: {in_path}")

    out_path = args.output
    if not out_path:
        base = os.path.splitext(in_path)[0]
        out_path = f"{base}_{mode}.tif"

    x_raw, y_raw, z_raw, src_crs_str = _load_points(in_path, opts)
    report_progress(15, f"Loaded {len(x_raw):,} valid points. Projecting to metric CRS...")

    target_crs = opts.get("target_crs") or None
    x_proj, y_proj, dst_srs = _reproject_points_to_metric(x_raw, y_raw, src_crs_str, target_crs)
    sx, sy, sz = _deduplicate_points(x_proj, y_proj, z_raw)

    if len(sx) < 3:
        raise ValueError("Fewer than 3 unique spatial locations remain after deduplication.")

    variogram_model = (opts.get("variogram_model") or "spherical").lower()
    auto_variogram = bool(opts.get("auto_variogram", True))
    max_neighbors = int(opts.get("max_neighbors", 24))
    search_radius = opts.get("search_radius")
    search_radius = float(search_radius) if search_radius not in (None, "", 0, "0") else None
    idw_power = float(opts.get("idw_power", 2.0))
    spline_kernel = (opts.get("spline_kernel") or "thin_plate_spline").lower()

    nugget, sill, vrange = 0.0, float(np.var(sz)) or 1.0, 100.0
    if mode in {"ordinary_kriging", "universal_kriging", "simple_kriging"}:
        report_progress(25, f"Modeling {variogram_model} variogram...")
        if auto_variogram:
            nugget, sill, vrange = _fit_variogram(sx, sy, sz, variogram_model)
        else:
            nugget = float(opts.get("nugget", 0.0))
            sill = max(float(opts.get("sill", np.var(sz) or 1.0)), nugget + 1e-9)
            vrange = max(float(opts.get("range", 500.0)), 1e-3)

    # Determine grid extent & resolution
    min_x, max_x = float(np.min(sx)), float(np.max(sx))
    min_y, max_y = float(np.min(sy)), float(np.max(sy))
    width_m = max(max_x - min_x, 1.0)
    height_m = max(max_y - min_y, 1.0)

    cell_size = float(opts.get("cell_size", 0.0) or 0.0)
    if cell_size <= 0:
        cell_size = max(width_m, height_m) / 200.0

    # Pad half cell around extent
    min_x -= cell_size * 0.5
    max_x += cell_size * 0.5
    min_y -= cell_size * 0.5
    max_y += cell_size * 0.5

    cols = max(2, int(math.ceil((max_x - min_x) / cell_size)))
    rows = max(2, int(math.ceil((max_y - min_y) / cell_size)))
    if cols * rows > 16_000_000:
        raise ValueError(f"Requested grid ({cols}x{rows} = {cols*rows:,} pixels) exceeds 16M pixel limit. Increase Cell Size.")

    xs_grid = min_x + (np.arange(cols) + 0.5) * cell_size
    ys_grid = max_y - (np.arange(rows) + 0.5) * cell_size

    report_progress(35, f"Running Cross-Validation ({len(sx):,} points)...")
    cv_metrics, cv_x, cv_y, cv_actual, cv_pred, cv_var = _cross_validate(
        sx, sy, sz, mode, variogram_model, nugget, sill, vrange,
        max_neighbors, search_radius, idw_power, spline_kernel
    )

    report_progress(45, f"Interpolating {cols}x{rows} grid via {mode.replace('_', ' ').title()}...")
    grid_z = np.full((rows, cols), np.nan, dtype=np.float64)
    grid_var = np.full((rows, cols), np.nan, dtype=np.float64)

    from scipy.spatial import cKDTree
    tree = cKDTree(np.column_stack([sx, sy]))

    # Process in row chunks for responsive progress reporting and bounded memory
    chunk_rows = max(1, min(rows, max(1, 25000 // cols)))
    for r0 in range(0, rows, chunk_rows):
        r1 = min(rows, r0 + chunk_rows)
        gx, gy = np.meshgrid(xs_grid, ys_grid[r0:r1])
        qx = gx.ravel()
        qy = gy.ravel()

        if mode in {"ordinary_kriging", "universal_kriging", "simple_kriging"}:
            pz, pv = _krige_points(
                qx, qy, sx, sy, sz, mode, variogram_model, nugget, sill, vrange,
                max_neighbors=max_neighbors, search_radius=search_radius, tree=tree
            )
            grid_z[r0:r1, :] = pz.reshape(r1 - r0, cols)
            grid_var[r0:r1, :] = pv.reshape(r1 - r0, cols)
        elif mode == "idw":
            pz = _idw_points(
                qx, qy, sx, sy, sz, power=idw_power, max_neighbors=max_neighbors,
                search_radius=search_radius, tree=tree
            )
            grid_z[r0:r1, :] = pz.reshape(r1 - r0, cols)
        elif mode == "spline":
            pz = _spline_points(qx, qy, sx, sy, sz, kernel=spline_kernel, neighbors=max_neighbors)
            grid_z[r0:r1, :] = pz.reshape(r1 - r0, cols)
        else:
            pz = _natural_neighbor_points(qx, qy, sx, sy, sz)
            grid_z[r0:r1, :] = pz.reshape(r1 - r0, cols)

        pct = 45 + int(40.0 * r1 / rows)
        report_progress(pct, f"Interpolating grid rows {r1}/{rows}...")

    report_progress(88, "Writing GeoTIFF surface...")
    _write_geotiff(out_path, grid_z, min_x, max_y, cell_size, dst_srs)

    variance_path = None
    if bool(opts.get("output_variance", False)) and mode in {"ordinary_kriging", "universal_kriging", "simple_kriging"}:
        variance_path = os.path.splitext(out_path)[0] + "_variance.tif"
        report_progress(92, "Writing Kriging variance GeoTIFF...")
        _write_geotiff(variance_path, grid_var, min_x, max_y, cell_size, dst_srs)

    contour_path = None
    if bool(opts.get("output_contours", False)):
        contour_interval = float(opts.get("contour_interval") or 0.0)
        if contour_interval <= 0:
            z_span = float(np.nanmax(grid_z) - np.nanmin(grid_z))
            contour_interval = max(z_span / 10.0, 1e-3) if np.isfinite(z_span) else 5.0
        contour_path = os.path.splitext(out_path)[0] + "_contours.geojson"
        report_progress(95, "Extracting contour isolines...")
        _generate_contours(out_path, contour_path, contour_interval)

    cv_csv_path = None
    if bool(opts.get("output_cv_points", False)):
        import pandas as pd
        cv_csv_path = os.path.splitext(out_path)[0] + "_cv_points.csv"
        pd.DataFrame({
            "x_proj": cv_x,
            "y_proj": cv_y,
            "actual": cv_actual,
            "predicted": cv_pred,
            "residual": cv_pred - cv_actual,
            "variance": cv_var,
        }).to_csv(cv_csv_path, index=False)

    valid_vals = grid_z[np.isfinite(grid_z)]
    report_progress(100, "Spatial interpolation complete.")
    report_result(True, {
        "output_file": out_path,
        "variance_file": variance_path,
        "contour_file": contour_path,
        "cv_file": cv_csv_path,
        "method": mode,
        "point_count": int(len(sx)),
        "grid_width": int(cols),
        "grid_height": int(rows),
        "cell_size_m": round(cell_size, 3),
        "crs": dst_srs.GetAuthorityName(None) + ":" + dst_srs.GetAuthorityCode(None)
        if dst_srs.GetAuthorityName(None) and dst_srs.GetAuthorityCode(None) else "Projected",
        "variogram_model": variogram_model if "kriging" in mode else None,
        "nugget": round(nugget, 6) if "kriging" in mode else None,
        "sill": round(sill, 6) if "kriging" in mode else None,
        "range": round(vrange, 3) if "kriging" in mode else None,
        "rmse": round(cv_metrics["rmse"], 4) if cv_metrics["rmse"] is not None else None,
        "mae": round(cv_metrics["mae"], 4) if cv_metrics["mae"] is not None else None,
        "r2": round(cv_metrics["r2"], 4) if cv_metrics["r2"] is not None else None,
        "z_min": round(float(np.min(valid_vals)), 4) if len(valid_vals) > 0 else None,
        "z_max": round(float(np.max(valid_vals)), 4) if len(valid_vals) > 0 else None,
    })
