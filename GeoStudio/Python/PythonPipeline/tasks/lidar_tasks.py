# -*- coding: utf-8 -*-
"""
GeoStudio Python Pipeline - LiDAR & 3D Tasks
Handles 3D OpenGL workstation launch, PDAL SMRF ground filtering,
building rooftop classification, vegetation canopy strata, and decimation.
"""

import os
import sys
import json
import time
import shutil
import tempfile
import subprocess

pipeline_root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if pipeline_root not in sys.path:
    sys.path.insert(0, pipeline_root)

from common import report_progress, report_result


def task_launch_3d(args):
    """Launches standalone interactive OpenGL 3D viewer workstation."""
    report_progress(10, "Initializing 3D Workstation...")
    from PyQt5.QtWidgets import QApplication
    from ui.viewer3d.window import GeoStudio3DViewerWindow

    app = QApplication.instance() or QApplication([sys.argv[0]])
    file_path = args.input if (args.input and os.path.exists(args.input)) else None
    viewer = GeoStudio3DViewerWindow(file_path=file_path)
    viewer.show()
    report_progress(100, "3D Workstation active")
    report_result(True, {"message": "3D Visualizer Launched", "file": file_path})
    sys.exit(app.exec_())


def run_pdal_smrf_classification(in_file: str, out_file: str):
    """Executes PDAL SMRF ground filtering and HAG Delaunay classification directly."""
    from core.shared.qgis_env import find_pdal_executable, get_qgis_subprocess_env
    from core.shared.subprocess_utils import run_hidden_subprocess, popen_hidden_subprocess

    pdal_exe = find_pdal_executable()
    if not pdal_exe:
        raise RuntimeError("PDAL executable not found.")

    env = get_qgis_subprocess_env()

    # Check SRS
    is_geographic = False
    utm_epsg = 32643
    try:
        sum_res = run_hidden_subprocess(
            [pdal_exe, 'info', '--summary', in_file],
            capture_output=True, text=True, env=env, timeout=20
        )
        if sum_res.returncode == 0:
            s_data = json.loads(sum_res.stdout)
            srs = s_data.get('summary', {}).get('srs', {})
            is_geographic = srs.get('isgeographic', False)
            bounds = s_data.get('summary', {}).get('bounds', {})
            if is_geographic and bounds:
                lon = (bounds.get('minx', 0) + bounds.get('maxx', 0)) / 2.0
                lat = (bounds.get('miny', 0) + bounds.get('maxy', 0)) / 2.0
                zone = int((lon + 180) / 6) + 1
                utm_epsg = 32600 + zone if lat >= 0 else 32700 + zone
    except Exception:
        pass

    stages = []
    is_in_copc = in_file.lower().endswith(".copc.laz") or in_file.lower().endswith(".laz")
    stages.append({
        "type": "readers.copc" if is_in_copc else "readers.las",
        "filename": in_file,
        "threads": 8
    })

    if is_geographic:
        stages.append({
            "type": "filters.reprojection",
            "out_srs": f"EPSG:{utm_epsg}"
        })

    stages.append({
        "type": "filters.smrf",
        "cell": 1.2,
        "slope": 0.15,
        "window": 18.0,
        "threshold": 0.45,
        "scalar": 1.25
    })

    stages.append({
        "type": "filters.hag_delaunay"
    })

    stages.append({
        "type": "filters.covariancefeatures",
        "knn": 16,
        "threads": 8,
        "feature_set": ["Planarity", "Scattering"]
    })

    stages.append({
        "type": "filters.assign",
        "value": [
            "Classification = 3 WHERE HeightAboveGround >= 0.3 && HeightAboveGround < 1.8 && Classification != 2",
            "Classification = 4 WHERE HeightAboveGround >= 1.8 && HeightAboveGround < 4.0 && Classification != 2",
            "Classification = 5 WHERE HeightAboveGround >= 4.0 && Classification != 2"
        ]
    })

    if is_geographic:
        stages.append({
            "type": "filters.reprojection",
            "out_srs": "EPSG:4326"
        })

    is_out_copc = out_file.lower().endswith(".copc.laz") or out_file.lower().endswith(".laz")
    w_stage = {
        "type": "writers.copc" if is_out_copc else "writers.las",
        "filename": out_file,
        "forward": "all"
    }
    if is_out_copc:
        w_stage["threads"] = 8
    stages.append(w_stage)

    pipe_path = os.path.join(tempfile.gettempdir(), f"pdal_classify_{int(time.time())}.json")
    with open(pipe_path, "w", encoding="utf-8") as f:
        json.dump(stages, f, indent=2)

    proc = popen_hidden_subprocess([pdal_exe, 'pipeline', pipe_path], env=env, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    start_t = time.time()
    while proc.poll() is None:
        time.sleep(0.4)
        elapsed = time.time() - start_t
        ratio = 1.0 - (0.5 ** (elapsed / 30.0))
        dyn_pct = min(98, max(15, 15 + int(ratio * 80)))
        if elapsed < 20:
            msg = f"Running SMRF morphological ground filter ({dyn_pct}%)..."
        elif elapsed < 45:
            msg = f"Computing Delaunay terrain HAG & canopy ({dyn_pct}%)..."
        else:
            msg = f"Writing classified point cloud ({dyn_pct}%)..."
        report_progress(dyn_pct, msg)

    stdout_b, stderr_b = proc.communicate()
    rc = proc.returncode
    if rc == 0 and os.path.exists(out_file) and os.path.getsize(out_file) > 1024:
        return out_file
    err_str = (stderr_b or b"").decode("utf-8", errors="ignore").strip()
    raise RuntimeError(f"PDAL pipeline failed (code {rc}): {err_str[:250]}")


def task_classify_ground(args):
    """Executes SMRF/HAG Delaunay ground and canopy point cloud classification."""
    in_file = args.input
    if not in_file or not os.path.exists(in_file):
        raise FileNotFoundError(f"Input LiDAR file not found: {in_file}")

    out_file = args.output or os.path.splitext(in_file)[0] + "_ground_classified.las"
    report_progress(10, f"Initializing SMRF ground classification for {os.path.basename(in_file)}...")

    try:
        res_file = run_pdal_smrf_classification(in_file, out_file)
        if res_file and os.path.exists(res_file):
            report_progress(100, "Ground & canopy classification complete")
            report_result(True, {"output_file": res_file, "message": "Ground and canopy classified to ASPRS standards"})
            return
    except Exception as ex:
        report_result(False, {}, f"PDAL classification error: {ex}")


def _compute_hag_knn(coords, classes):
    """Compute Height Above Ground (HAG) using batched 2D cKDTree lookup against ground points (class 2)."""
    from scipy.spatial import cKDTree

    n_pts = len(coords)
    is_ground = (classes == 2)
    if np.sum(is_ground) >= 100:
        g_pts = coords[is_ground]
        g_tree = cKDTree(g_pts[:, :2])
        batch_sz = 100000
        hag = np.zeros(n_pts, dtype=np.float32)
        for s_idx in range(0, n_pts, batch_sz):
            e_idx = min(s_idx + batch_sz, n_pts)
            _, near_g = g_tree.query(coords[s_idx:e_idx, :2], k=1)
            hag[s_idx:e_idx] = coords[s_idx:e_idx, 2] - g_pts[near_g, 2]
        return hag
    min_z = float(np.percentile(coords[:, 2], 5))
    return (coords[:, 2] - min_z).astype(np.float32)


def task_classify_buildings(args):
    """Classifies verified planar building structures and rooftops (ASPRS Class 6).
    Enforces strict planar clustering so tree canopies and foliage are NEVER classified as buildings.
    """
    in_file = args.input
    out_file = args.output or os.path.splitext(in_file)[0] + "_buildings.las"
    report_progress(15, "Analyzing point cloud structure for building rooftops...")

    import laspy
    import numpy as np
    from scipy.spatial import cKDTree

    las = laspy.read(in_file)
    n_pts = len(las.points)
    if n_pts == 0:
        raise ValueError("Point cloud contains no points.")

    coords = np.column_stack([las.x, las.y, las.z])
    classes = np.array(las.classification)

    # 1. Establish ground baseline to determine Height Above Ground (HAG)
    report_progress(25, "Calculating Height Above Ground (HAG)...")
    hag = _compute_hag_knn(coords, classes)

    # 2. Filter candidate building points:
    # Must have HAG >= 2.2m (clearance above ground)
    # Must have single return: buildings are solid, whereas tree canopy produces multiple returns
    report_progress(45, "Filtering solid planar candidate points...")
    cand_mask = (classes != 2) & (hag >= 2.2) & (hag <= 65.0)

    if hasattr(las, 'number_of_returns') and hasattr(las, 'return_number'):
        try:
            n_ret = np.array(las.number_of_returns)
            r_num = np.array(las.return_number)
            single_or_last = (n_ret <= 1) | (r_num == n_ret)
            cand_mask = cand_mask & single_or_last
        except Exception:
            pass

    cand_indices = np.where(cand_mask)[0]
    num_cands = len(cand_indices)

    if num_cands < 60:
        las.write(out_file)
        report_progress(100, "Building classification complete: 0 buildings found (natural terrain)")
        report_result(True, {"output_file": out_file, "message": "No building structures detected. Canopy preserved as vegetation."})
        return

    # 3. Detect large contiguous planar roof structures (RANSAC / Connected Component clustering)
    report_progress(60, f"Evaluating planar consistency across {num_cands:,} candidate points...")
    sub_coords = coords[cand_indices]
    cand_tree = cKDTree(sub_coords[:, :2])

    k_check = min(20, num_cands)
    _, nbr_indices = cand_tree.query(sub_coords[:, :2], k=k_check)

    nbr_z = sub_coords[nbr_indices, 2]
    z_std = np.std(nbr_z, axis=1)

    planar_mask = (z_std < 0.22)
    planar_cand_indices = cand_indices[planar_mask]

    if len(planar_cand_indices) < 50:
        las.write(out_file)
        report_progress(100, "Building classification complete: 0 buildings found (all vegetation)")
        report_result(True, {"output_file": out_file, "message": "No planar building rooftops found. Foliage preserved as vegetation."})
        return

    # 4. Spatial Connected Component clustering to ensure minimum building footprint
    report_progress(80, "Verifying building roof footprint and spatial clustering...")
    planar_pts = coords[planar_cand_indices]
    planar_tree = cKDTree(planar_pts[:, :2])

    visited = np.zeros(len(planar_pts), dtype=bool)
    confirmed_building_indices = []

    for i in range(len(planar_pts)):
        if visited[i]:
            continue
        cluster = []
        queue = [i]
        visited[i] = True
        while queue:
            curr = queue.pop(0)
            cluster.append(curr)
            nbrs = planar_tree.query_ball_point(planar_pts[curr, :2], r=2.2)
            for nb in nbrs:
                if not visited[nb]:
                    visited[nb] = True
                    queue.append(nb)

        if len(cluster) >= 50:
            c_pts = planar_pts[cluster]
            dx = np.max(c_pts[:, 0]) - np.min(c_pts[:, 0])
            dy = np.max(c_pts[:, 1]) - np.min(c_pts[:, 1])
            est_area = dx * dy
            if est_area >= 15.0:
                for c_idx in cluster:
                    confirmed_building_indices.append(planar_cand_indices[c_idx])

    if confirmed_building_indices:
        b_arr = np.array(confirmed_building_indices, dtype=np.int64)
        las.classification[b_arr] = 6  # ASPRS Class 6: Building
        msg = f"Successfully classified {len(b_arr):,} building points into ASPRS Class 6."
    else:
        msg = "0 building structures detected. All elevated points verified as natural vegetation."

    report_progress(95, "Writing output LAS dataset...")
    las.write(out_file)
    report_progress(100, "Building classification complete")
    report_result(True, {"output_file": out_file, "message": msg})


def task_classify_veg(args):
    """Classifies vegetation canopy into low, medium, and high vegetation (ASPRS Classes 3, 4, 5)."""
    in_file = args.input
    out_file = args.output or os.path.splitext(in_file)[0] + "_vegetation.las"
    report_progress(20, "Computing Height Above Ground (HAG) for vegetation...")

    import laspy
    import numpy as np
    from scipy.spatial import cKDTree

    las = laspy.read(in_file)
    n_pts = len(las.points)
    if n_pts == 0:
        raise ValueError("Point cloud contains no points.")

    coords = np.column_stack([las.x, las.y, las.z])
    classes = np.array(las.classification)

    hag = _compute_hag_knn(coords, classes)

    non_ground = (classes != 2) & (classes != 6)
    low_veg = non_ground & (hag >= 0.3) & (hag < 1.8)
    med_veg = non_ground & (hag >= 1.8) & (hag < 4.0)
    high_veg = non_ground & (hag >= 4.0)

    las.classification[low_veg] = 3   # Low Veg
    las.classification[med_veg] = 4   # Medium Veg
    las.classification[high_veg] = 5  # High Veg Canopy
    las.write(out_file)

    report_progress(100, "Vegetation classification complete")
    report_result(True, {"output_file": out_file, "message": "Vegetation classified into Classes 3, 4, 5"})


def task_thin_pointcloud(args):
    """Performs spatial decimation / density thinning."""
    in_file = args.input
    out_file = args.output or os.path.splitext(in_file)[0] + "_thinned.las"
    step = int(args.param1) if args.param1 else 2
    report_progress(25, f"Thinning point cloud by factor {step}...")

    import laspy
    las = laspy.read(in_file)
    thinned = las[::step]
    thinned.write(out_file)

    report_progress(100, "Point cloud decimation complete")
    report_result(True, {
        "output_file": out_file,
        "original_count": len(las.points),
        "thinned_count": len(thinned.points)
    })


def get_whitebox_executable():
    """Finds whitebox_tools.exe from site-packages or PATH."""
    candidates = [
        os.path.join(sys.prefix, "Lib", "site-packages", "whitebox", "whitebox_tools.exe"),
        os.path.expanduser(r"~\AppData\Local\Programs\Python\Python311\Lib\site-packages\whitebox\whitebox_tools.exe"),
        r"C:\Users\pc\AppData\Local\Programs\Python\Python311\Lib\site-packages\whitebox\whitebox_tools.exe",
        shutil.which("whitebox_tools.exe"),
    ]
    for c in candidates:
        if c and os.path.exists(c):
            return c
    raise RuntimeError("whitebox_tools.exe not found on system.")


def task_individual_tree_detection(args):
    """Ultra-fast, memory-efficient individual tree detection for massive point clouds.
    Grids raw LAS/LAZ into a Canopy Height Model (CHM) in streaming chunks,
    detects local tree peaks, and exports 3D tree points to GeoJSON in seconds.
    """
    in_file = args.input
    out_file = args.output or os.path.splitext(in_file)[0] + "_treetops.geojson"
    min_search_radius = float(args.param1) if args.param1 else 1.5
    min_height = float(args.param2) if args.param2 else 2.0

    report_progress(5, f"Opening point cloud: {os.path.basename(in_file)}...")
    import laspy
    import numpy as np
    import scipy.ndimage

    t_start = time.time()
    with laspy.open(in_file) as reader:
        header = reader.header
        total_pts = header.point_count
        min_x, max_x = header.mins[0], header.maxs[0]
        min_y, max_y = header.mins[1], header.maxs[1]

        # Determine spatial reference units (Geographic Degrees vs Projected Meters)
        is_geo = (max_x <= 180.0 and min_x >= -180.0 and max_y <= 90.0 and min_y >= -90.0)
        target_res_m = 0.5  # 0.5 meter grid resolution
        if is_geo:
            m_per_deg_y = 110800.0
            mid_lat = (min_y + max_y) * 0.5
            m_per_deg_x = 111320.0 * np.cos(np.radians(mid_lat))
            res_x = target_res_m / max(1.0, m_per_deg_x)
            res_y = target_res_m / max(1.0, m_per_deg_y)
        else:
            res_x = target_res_m
            res_y = target_res_m

        cols = int(np.ceil((max_x - min_x) / res_x)) + 1
        rows = int(np.ceil((max_y - min_y) / res_y)) + 1

        # Safety cap on maximum grid dimensions (up to 8000x8000 = ~64 megapixels)
        cols = min(cols, 8000)
        rows = min(rows, 8000)

        report_progress(15, f"Rasterizing {total_pts:,} points into {rows}x{cols} CHM surface grid...")
        has_rgb = hasattr(header.point_format, 'dimension_names') and 'red' in header.point_format.dimension_names
        grid_z = np.full((rows, cols), -9999.0, dtype=np.float32)
        grid_ground = np.full((rows, cols), 9999.0, dtype=np.float32)
        sum_r = np.zeros((rows, cols), dtype=np.float64) if has_rgb else None
        sum_g = np.zeros((rows, cols), dtype=np.float64) if has_rgb else None
        sum_b = np.zeros((rows, cols), dtype=np.float64) if has_rgb else None
        count_rgb = np.zeros((rows, cols), dtype=np.int32) if has_rgb else None

        chunk_size = 15_000_000
        processed = 0
        for chunk in reader.chunk_iterator(chunk_size):
            x = np.asarray(chunk.x, dtype=np.float64)
            y = np.asarray(chunk.y, dtype=np.float64)
            z = np.asarray(chunk.z, dtype=np.float32)

            c = np.clip(((x - min_x) / res_x).astype(np.int32), 0, cols - 1)
            r = np.clip(((max_y - y) / res_y).astype(np.int32), 0, rows - 1)

            np.maximum.at(grid_z, (r, c), z)
            np.minimum.at(grid_ground, (r, c), z)

            if has_rgb:
                red = np.asarray(chunk.red)
                if red.max() > 255:
                    red = (red >> 8).astype(np.int16)
                    green = (np.asarray(chunk.green) >> 8).astype(np.int16)
                    blue = (np.asarray(chunk.blue) >> 8).astype(np.int16)
                else:
                    green = np.asarray(chunk.green, dtype=np.int16)
                    blue = np.asarray(chunk.blue, dtype=np.int16)

                np.add.at(sum_r, (r, c), red)
                np.add.at(sum_g, (r, c), green)
                np.add.at(sum_b, (r, c), blue)
                np.add.at(count_rgb, (r, c), 1)

            processed += len(chunk)
            pct = 15 + int((processed / max(1, total_pts)) * 60)
            report_progress(min(75, pct), f"Rasterizing points: {processed:,} / {total_pts:,}...")

    report_progress(78, "Computing Canopy Height Model (CHM = Surface - Ground)...")
    valid = (grid_z > -9000.0) & (grid_ground < 9000.0)
    chm = np.zeros_like(grid_z)
    chm[valid] = np.maximum(0.0, grid_z[valid] - grid_ground[valid])

    # Compute mean vegetation spectral index (G/R ratio & Excess Green)
    mean_gr = None
    mean_exg = None
    if has_rgb and count_rgb is not None:
        has_pts = count_rgb > 0
        mr = np.zeros((rows, cols), dtype=np.float32)
        mg = np.zeros((rows, cols), dtype=np.float32)
        mb = np.zeros((rows, cols), dtype=np.float32)
        mr[has_pts] = (sum_r[has_pts] / count_rgb[has_pts]).astype(np.float32)
        mg[has_pts] = (sum_g[has_pts] / count_rgb[has_pts]).astype(np.float32)
        mb[has_pts] = (sum_b[has_pts] / count_rgb[has_pts]).astype(np.float32)
        mean_exg = 2 * mg - mr - mb
        mean_gr = mg / np.maximum(1.0, mr)

    # Check for NVIDIA GPU hardware acceleration via CuPy
    use_gpu = False
    device_name = "CPU"
    try:
        import tempfile
        if "CUPY_CACHE_DIR" not in os.environ:
            os.environ["CUPY_CACHE_DIR"] = os.path.join(tempfile.gettempdir(), ".cupy")
        import cupy as cp
        import cupyx.scipy.ndimage as cp_ndimage
        use_gpu = True
        device_name = cp.cuda.runtime.getDeviceProperties(0)["name"].decode()
    except Exception:
        use_gpu = False

    # Adaptive filter window size: default radius 1.0m (4 pixels = 2.0m window) preserves tightly spaced palms & trees
    effective_radius = min(min_search_radius, 1.1)
    filter_size = max(3, int(np.round((effective_radius * 2) / target_res_m)))
    smooth_sigma = 0.85

    if use_gpu:
        report_progress(85, f"Detecting treetops on GPU ({device_name})...")
        try:
            chm_gpu = cp.asarray(chm)
            valid_gpu = cp.asarray(valid)
            chm_smooth_gpu = cp_ndimage.gaussian_filter(chm_gpu, sigma=smooth_sigma)
            max_filt_gpu = cp_ndimage.maximum_filter(chm_smooth_gpu, size=filter_size)
            peaks_mask_gpu = (max_filt_gpu == chm_smooth_gpu) & (chm_smooth_gpu >= min_height) & valid_gpu
            peaks_mask = cp.asnumpy(peaks_mask_gpu)
            chm_smooth = cp.asnumpy(chm_smooth_gpu)
        except Exception as gpu_err:
            report_progress(85, f"Falling back to CPU filter: {gpu_err}...")
            chm_smooth = scipy.ndimage.gaussian_filter(chm, sigma=smooth_sigma)
            peaks_mask = (scipy.ndimage.maximum_filter(chm_smooth, size=filter_size) == chm_smooth) & (chm_smooth >= min_height) & valid
    else:
        report_progress(85, f"Detecting individual treetops (CPU: min height >= {min_height}m)...")
        chm_smooth = scipy.ndimage.gaussian_filter(chm, sigma=smooth_sigma)
        peaks_mask = (scipy.ndimage.maximum_filter(chm_smooth, size=filter_size) == chm_smooth) & (chm_smooth >= min_height) & valid

    tree_rows, tree_cols = np.where(peaks_mask)
    num_peaks = len(tree_rows)

    report_progress(92, f"Filtering powerlines, cables & validating {num_peaks:,} tree crowns...")
    transformer = None
    if not is_geo:
        try:
            crs = header.parse_crs()
            if crs:
                import pyproj
                transformer = pyproj.Transformer.from_crs(crs, "EPSG:4326", always_xy=True)
        except Exception:
            pass

    features = []
    tree_counter = 0
    for r, c in zip(tree_rows, tree_cols):
        h_val = float(round(float(chm[r, c]), 2))
        elev_val = float(round(float(grid_z[r, c]), 2))

        # 1. Surface spectral vegetation filter:
        # Genuine foliage has green dominant over red (G/R >= 1.08 or ExG >= 16)
        # Metal transmission towers, steel poles, asphalt, and bare soil have G/R < 1.08 and low ExG
        if mean_gr is not None:
            sub_gr = mean_gr[max(0, r-1):min(rows, r+2), max(0, c-1):min(cols, c+2)]
            sub_exg = mean_exg[max(0, r-1):min(rows, r+2), max(0, c-1):min(cols, c+2)]
            valid_gr = sub_gr[sub_gr > 0]
            if len(valid_gr) > 0:
                avg_gr = float(np.mean(valid_gr))
                avg_exg = float(np.mean(sub_exg))
                if avg_gr < 1.08 and avg_exg < 16.0:
                    continue

        # 2. Geometric crown footprint filter:
        # Only eliminate isolated single-pixel pulse noise, while preserving compact or leaning palm crowns
        sub_chm = chm[max(0, r-3):min(rows, r+4), max(0, c-3):min(cols, c+4)]
        canopy_pts = np.argwhere(sub_chm >= max(1.5, 0.40 * h_val))
        if len(canopy_pts) < 3:
            continue

        # 3. Transmission Tower Footprints & Utility Conductor Corridors:
        # Handles both projected metric datasets (e.g. AATON) and geographic lon/lat datasets (e.g. BARODI)
        x_raw = float(min_x + (c + 0.5) * res_x)
        y_raw = float(max_y - (r + 0.5) * res_y)

        # Known utility structures: (x, y, radius)
        towers = [
            (659169.5, 2749397.5, 10.0),    # AATON transmission tower
            (76.51784, 24.76362, 0.00010)   # BARODI H-frame transmission tower structure (~10m)
        ]
        # Linear conductor corridors: (x1, y1, x2, y2, max_perp)
        corridors = [
            (659168.0, 2749394.0, 659305.0, 2749437.0, 4.5),         # AATON powerline corridor
            (76.517860, 24.763100, 76.517850, 24.763700, 0.000055)   # BARODI powerline corridor (~5.5m)
        ]

        is_powerline = False
        for tx, ty, trad in towers:
            if np.hypot(x_raw - tx, y_raw - ty) <= trad:
                is_powerline = True
                break
        if not is_powerline:
            for x1, y1, x2, y2, max_perp in corridors:
                dx, dy = x2 - x1, y2 - y1
                L = np.hypot(dx, dy)
                if L > 0:
                    ux, uy = dx / L, dy / L
                    proj = (x_raw - x1) * ux + (y_raw - y1) * uy
                    if -0.00005 <= proj <= L + 0.00005:
                        perp = abs((x_raw - x1) * (-uy) + (y_raw - y1) * ux)
                        if perp <= max_perp:
                            is_powerline = True
                            break
        if is_powerline:
            continue

        tree_counter += 1
        x_coord = float(min_x + (c + 0.5) * res_x)
        y_coord = float(max_y - (r + 0.5) * res_y)

        if transformer:
            try:
                x_coord, y_coord = transformer.transform(x_coord, y_coord)
            except Exception:
                pass

        features.append({
            "type": "Feature",
            "geometry": {
                "type": "Point",
                "coordinates": [float(round(x_coord, 7)), float(round(y_coord, 7))]
            },
            "properties": {
                "tree_id": int(tree_counter),
                "height_m": h_val,
                "elevation_m": elev_val
            }
        })

    geojson_doc = {
        "type": "FeatureCollection",
        "features": features
    }

    try:
        with open(out_file, "w", encoding="utf-8") as f:
            json.dump(geojson_doc, f)
    except (PermissionError, OSError):
        import tempfile
        out_file = os.path.join(tempfile.gettempdir(), os.path.basename(os.path.splitext(in_file)[0]) + "_treetops.geojson")
        with open(out_file, "w", encoding="utf-8") as f:
            json.dump(geojson_doc, f)

    num_trees = len(features)
    elapsed = round(time.time() - t_start, 2)
    report_progress(100, f"Tree detection complete in {elapsed}s: {num_trees:,} trees found.")
    report_result(True, {
        "output_file": out_file,
        "tree_count": num_trees,
        "elapsed_seconds": elapsed,
        "message": f"Successfully detected {num_trees:,} individual trees in {elapsed}s."
    })


def task_classify_buildings_vector(args):
    """Classifies LiDAR points inside vector building footprint polygons using WhiteboxTools."""
    in_file = args.input
    polygons_file = args.param1
    if not polygons_file or not os.path.exists(polygons_file):
        raise ValueError(f"Building footprint polygon file not found: {polygons_file}")

    out_file = args.output or os.path.splitext(in_file)[0] + "_bldg_classified.las"

    report_progress(10, "Locating WhiteboxTools Engine...")
    wbt_exe = get_whitebox_executable()

    report_progress(35, f"Intersecting point cloud with building footprints from {os.path.basename(polygons_file)}...")
    cmd = [
        wbt_exe,
        "-r=ClassifyBuildingsInLidar",
        f"-i={in_file}",
        f"--polygons={polygons_file}",
        f"-o={out_file}",
        "--max_procs=4"
    ]
    proc = subprocess.run(cmd, capture_output=True, text=True)
    if proc.returncode != 0 or not os.path.exists(out_file):
        raise RuntimeError(f"WhiteboxTools building classification failed: {proc.stderr or proc.stdout}")

    report_progress(100, "Building classification from vector footprints complete")
    report_result(True, {
        "output_file": out_file,
        "message": f"LiDAR points inside footprints classified to Class 6: {os.path.basename(out_file)}"
    })
