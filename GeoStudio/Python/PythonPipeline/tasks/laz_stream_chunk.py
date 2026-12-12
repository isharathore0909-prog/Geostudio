# -*- coding: utf-8 -*-
"""
Streams a strided/overview Float32 point batch from a LAS/LAZ/COPC file
without loading the full file into memory.
Output binary layout per point: 9 float32s [x, y, z, intensity, class, ret, r, g, b].
"""
import sys
import numpy as np


def main():
    if len(sys.argv) < 4:
        sys.exit(1)

    file_path = sys.argv[1]
    start_idx = int(sys.argv[2])
    max_points = int(sys.argv[3])

    import laspy
    with laspy.open(file_path) as fh:
        hdr = fh.header
        total = hdr.point_count
        if total == 0 or start_idx >= total:
            return

        remaining = total - start_idx
        step = 1 if remaining <= max_points else max(1, remaining // max_points)
        cx = (hdr.mins[0] + hdr.maxs[0]) * 0.5
        cy = (hdr.mins[1] + hdr.maxs[1]) * 0.5
        cz = hdr.mins[2]
        is_geo = (abs(hdr.mins[0]) <= 180.0 and abs(hdr.maxs[0]) <= 180.0 and
                  abs(hdr.mins[1]) <= 90.0 and abs(hdr.maxs[1]) <= 90.0 and
                  (hdr.maxs[0] - hdr.mins[0]) < 10.0 and (hdr.maxs[1] - hdr.mins[1]) < 10.0)
        sx = (111320.0 * float(np.cos(np.radians(cy)))) if is_geo else 1.0
        sy = 111320.0 if is_geo else 1.0

        if start_idx > 0:
            fh.seek(start_idx)

        chunk_size = min(1_000_000, max(100_000, step * 50_000))
        emitted = 0
        out = sys.stdout.buffer

        for pts in fh.chunk_iterator(chunk_size):
            if emitted >= max_points:
                break
            sl = slice(0, len(pts), step)
            n = len(pts.x[sl])
            if n == 0:
                continue
            if emitted + n > max_points:
                n = max_points - emitted
                sl = slice(0, n * step, step)

            buf = np.empty((n, 9), dtype=np.float32)
            buf[:, 0] = ((np.asarray(pts.x[sl], dtype=np.float64) - cx) * sx).astype(np.float32)
            buf[:, 1] = ((np.asarray(pts.y[sl], dtype=np.float64) - cy) * sy).astype(np.float32)
            buf[:, 2] = (np.asarray(pts.z[sl], dtype=np.float64) - cz).astype(np.float32)
            buf[:, 3] = np.asarray(pts.intensity[sl], dtype=np.float32) / 65535.0 if hasattr(pts, "intensity") else 0.5
            buf[:, 4] = np.asarray(pts.classification[sl], dtype=np.float32) if hasattr(pts, "classification") else 1.0
            buf[:, 5] = np.asarray(pts.return_number[sl], dtype=np.float32) if hasattr(pts, "return_number") else 1.0

            if hasattr(pts, "red") and hasattr(pts, "green") and hasattr(pts, "blue"):
                r = np.asarray(pts.red[sl], dtype=np.float32)
                g = np.asarray(pts.green[sl], dtype=np.float32)
                b = np.asarray(pts.blue[sl], dtype=np.float32)
                scale = 65535.0 if (r.max() > 255.0 or g.max() > 255.0 or b.max() > 255.0) else 255.0
                buf[:, 6] = r / scale
                buf[:, 7] = g / scale
                buf[:, 8] = b / scale
            else:
                buf[:, 6:9] = 0.0

            out.write(buf.tobytes())
            emitted += n
        out.flush()


if __name__ == "__main__":
    main()
