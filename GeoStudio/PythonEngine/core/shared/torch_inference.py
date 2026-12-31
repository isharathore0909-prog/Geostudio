# -*- coding: utf-8 -*-
"""
Shared tiled PyTorch segmentation inference engine (with QGIS-to-PyTorch subprocess fallback).
"""

import os
import sys
import json
import shutil
import tempfile
from functools import lru_cache
import numpy as np

from core.shared.subprocess_utils import run_hidden_subprocess


@lru_cache(maxsize=8)
def build_hann_window(tile_size: int) -> np.ndarray:
    """Create a cached 2D cosine/Hann blending window to eliminate tile boundary seams."""
    w1d = np.hanning(tile_size + 2)[1:-1].astype(np.float32)
    w2d = np.outer(w1d, w1d)
    return np.maximum(w2d, 1e-3)


def load_pytorch_model(model_path: str, in_channels: int, device):
    """
    Load a local PyTorch (.pth / .pt) segmentation model.
    Supports TorchScript modules, full nn.Module checkpoints, and state_dict checkpoints
    (segmentation_models_pytorch or built-in fallback U-Net).
    """
    import torch
    import torch.nn as nn

    # 1. Try TorchScript first
    try:
        model = torch.jit.load(model_path, map_location=device)
        model.eval()
        return model, "torchscript"
    except Exception:
        pass

    ckpt = torch.load(model_path, map_location=device, weights_only=False)

    # 2. Full nn.Module saved directly
    if isinstance(ckpt, nn.Module):
        ckpt.to(device)
        ckpt.eval()
        return ckpt, "nn_module"

    # 3. Extract state_dict from common checkpoint wrappers
    encoder_name = "resnet34"
    if isinstance(ckpt, dict):
        encoder_name = str(ckpt.get("encoder") or "resnet34")
        state_dict = (
            ckpt.get("model_state")
            or ckpt.get("state_dict")
            or ckpt.get("model_state_dict")
            or ckpt.get("model")
            or ckpt
        )
    else:
        raise ValueError(f"Unsupported checkpoint format in {model_path}")

    cleaned_sd = {
        (k[7:] if k.startswith("module.") else k): v
        for k, v in state_dict.items()
    }

    num_classes = 1
    for k in reversed(list(cleaned_sd.keys())):
        w = cleaned_sd[k]
        if hasattr(w, "ndim") and w.ndim == 4 and w.shape[0] in (1, 2):
            num_classes = int(w.shape[0])
            break

    # 3a. Try segmentation_models_pytorch if installed
    try:
        import segmentation_models_pytorch as smp
        for arch_name in ("Unet", "DeepLabV3Plus", "FPN"):
            try:
                net = getattr(smp, arch_name)(
                    encoder_name=encoder_name,
                    encoder_weights=None,
                    in_channels=in_channels,
                    classes=num_classes,
                )
                net.load_state_dict(cleaned_sd, strict=True)
                net.to(device)
                net.eval()
                return net, f"smp.{arch_name}"
            except Exception:
                continue
    except ImportError:
        pass

    # 3b. Built-in lightweight PyTorch U-Net
    class _DoubleConv(nn.Module):
        def __init__(self, c_in, c_out):
            super().__init__()
            self.net = nn.Sequential(
                nn.Conv2d(c_in, c_out, 3, padding=1, bias=False),
                nn.BatchNorm2d(c_out),
                nn.ReLU(inplace=True),
                nn.Conv2d(c_out, c_out, 3, padding=1, bias=False),
                nn.BatchNorm2d(c_out),
                nn.ReLU(inplace=True),
            )

        def forward(self, x):
            return self.net(x)

    class _SimpleUNet(nn.Module):
        def __init__(self, c_in, c_out):
            super().__init__()
            self.enc1 = _DoubleConv(c_in, 64)
            self.enc2 = _DoubleConv(64, 128)
            self.enc3 = _DoubleConv(128, 256)
            self.enc4 = _DoubleConv(256, 512)
            self.pool = nn.MaxPool2d(2)
            self.up3 = nn.ConvTranspose2d(512, 256, 2, stride=2)
            self.dec3 = _DoubleConv(512, 256)
            self.up2 = nn.ConvTranspose2d(256, 128, 2, stride=2)
            self.dec2 = _DoubleConv(256, 128)
            self.up1 = nn.ConvTranspose2d(128, 64, 2, stride=2)
            self.dec1 = _DoubleConv(128, 64)
            self.head = nn.Conv2d(64, c_out, 1)

        def forward(self, x):
            e1 = self.enc1(x)
            e2 = self.enc2(self.pool(e1))
            e3 = self.enc3(self.pool(e2))
            e4 = self.enc4(self.pool(e3))
            d3 = self.dec3(torch.cat([self.up3(e4), e3], dim=1))
            d2 = self.dec2(torch.cat([self.up2(d3), e2], dim=1))
            d1 = self.dec1(torch.cat([self.up1(d2), e1], dim=1))
            return self.head(d1)

    net = _SimpleUNet(in_channels, num_classes)
    try:
        net.load_state_dict(cleaned_sd, strict=True)
    except Exception as exc:
        raise RuntimeError(
            f"Could not match checkpoint keys in '{os.path.basename(model_path)}' "
            f"to U-Net architecture. Export as TorchScript (.pt) or install "
            f"segmentation_models_pytorch if using a custom backbone. Details: {exc}"
        )
    net.to(device)
    net.eval()
    return net, "unet_pth"


def find_torch_python() -> str | None:
    """Find a Python executable that has PyTorch installed (managed AI env first)."""
    try:
        from core.shared.geo_env import get_ai_environment
        ai_py = get_ai_environment()
        if ai_py is not None:
            return str(ai_py)
    except Exception:
        pass

    local_app = os.environ.get("LOCALAPPDATA", "")
    candidates = [
        os.environ.get("GEOSTUDIO_TORCH_PYTHON"),
        os.path.join(local_app, "Programs", "Python", "Python311", "python.exe") if local_app else None,
        os.path.join(local_app, "Programs", "Python", "Python312", "python.exe") if local_app else None,
        shutil.which("python"),
        shutil.which("python3"),
    ]
    for cand in candidates:
        if cand and os.path.isfile(cand):
            return cand
    return None


def run_tiled_pytorch_inprocess(
    img: np.ndarray,
    valid_mask: np.ndarray | None,
    model_path: str,
    tile_size: int = 256,
    overlap: int = 32,
    batch_size: int = 8,
    progress_cb=None,
    loaded_model=None,
):
    """Run batched sliding-window PyTorch inference in the current process."""
    import torch

    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    in_channels, h, w = img.shape
    if loaded_model is not None:
        model, arch_label = loaded_model
    else:
        model, arch_label = load_pytorch_model(model_path, in_channels, device)

    stride = max(32, tile_size - overlap)
    pad_h = max(0, tile_size - h) if h < tile_size else (stride - (h - tile_size) % stride) % stride
    pad_w = max(0, tile_size - w) if w < tile_size else (stride - (w - tile_size) % stride) % stride
    img_pad = np.pad(img, ((0, 0), (0, pad_h), (0, pad_w)), mode="reflect")

    _, hp, wp = img_pad.shape
    prob_acc = np.zeros((hp, wp), dtype=np.float32)
    weight_acc = np.zeros((hp, wp), dtype=np.float32)
    win = build_hann_window(tile_size)

    coords = [
        (y, x)
        for y in range(0, hp - tile_size + 1, stride)
        for x in range(0, wp - tile_size + 1, stride)
    ]
    total_tiles = len(coords)
    done_tiles = 0
    step_report = max(1, total_tiles // 15)

    with torch.no_grad():
        for i in range(0, total_tiles, max(1, batch_size)):
            batch_coords = coords[i : i + max(1, batch_size)]
            patches = np.stack(
                [img_pad[:, y : y + tile_size, x : x + tile_size] for y, x in batch_coords],
                axis=0,
            )
            tensor = torch.from_numpy(patches).to(device)
            logits = model(tensor)
            if isinstance(logits, (tuple, list)):
                logits = logits[0]
            if logits.shape[1] == 2:
                probs = torch.softmax(logits, dim=1)[:, 1, :, :]
            else:
                probs = torch.sigmoid(logits[:, 0, :, :])
            batch_probs = probs.detach().cpu().numpy().astype(np.float32)

            for (y, x), tile_prob in zip(batch_coords, batch_probs):
                prob_acc[y : y + tile_size, x : x + tile_size] += tile_prob * win
                weight_acc[y : y + tile_size, x : x + tile_size] += win

            done_tiles += len(batch_coords)
            if progress_cb is not None and (done_tiles % step_report == 0 or done_tiles == total_tiles):
                pct = 35 + int(45 * done_tiles / max(1, total_tiles))
                progress_cb(pct, f"Running {arch_label} tiled inference ({done_tiles}/{total_tiles})...")

    prob = (prob_acc[:h, :w] / np.maximum(weight_acc[:h, :w], 1e-6)).astype(np.float32)
    if valid_mask is not None:
        prob[~valid_mask] = 0.0
    return np.clip(prob, 0.0, 1.0), f"{arch_label} ({device.type.upper()})", (model, arch_label)


def run_tiled_pytorch_inference(
    img: np.ndarray,
    valid_mask: np.ndarray | None,
    model_path: str,
    tile_size: int = 256,
    overlap: int = 32,
    batch_size: int = 8,
    progress_cb=None,
    loaded_model=None,
):
    """Run tiled PyTorch inference in-process if torch is installed, or via external python worker."""
    try:
        import torch  # noqa: F401
        return run_tiled_pytorch_inprocess(
            img,
            valid_mask,
            model_path,
            tile_size=tile_size,
            overlap=overlap,
            batch_size=batch_size,
            progress_cb=progress_cb,
            loaded_model=loaded_model,
        )
    except ImportError:
        py_exe = find_torch_python()
        if not py_exe:
            raise RuntimeError(
                "PyTorch is not installed in the current Python environment and no fallback python.exe was found."
            )

        with tempfile.TemporaryDirectory() as tmpdir:
            in_npy = os.path.join(tmpdir, "img.npy")
            out_npy = os.path.join(tmpdir, "prob.npy")
            meta_json = os.path.join(tmpdir, "meta.json")
            np.save(in_npy, img)

            clean_env = os.environ.copy()
            for var in ("PYTHONHOME", "PYTHONPATH", "PYTHONNOUSERSITE"):
                clean_env.pop(var, None)

            engine_root = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
            clean_env["PYTHONPATH"] = engine_root

            cmd = [
                py_exe,
                os.path.abspath(__file__),
                "--torch-worker",
                in_npy,
                out_npy,
                meta_json,
                model_path,
                str(tile_size),
                str(overlap),
                str(batch_size),
            ]
            proc = run_hidden_subprocess(cmd, capture_output=True, text=True, env=clean_env)
            if proc.returncode != 0 or not os.path.exists(out_npy):
                raise RuntimeError(f"PyTorch worker failed:\n{proc.stderr or proc.stdout}")
            prob = np.load(out_npy).astype(np.float32)
            method_label = "PyTorch (.pth)"
            if os.path.exists(meta_json):
                with open(meta_json, "r", encoding="utf-8") as f:
                    method_label = json.load(f).get("method", method_label)
            if valid_mask is not None:
                prob[~valid_mask] = 0.0
            return np.clip(prob, 0.0, 1.0), method_label, None


if __name__ == "__main__":
    if len(sys.argv) >= 8 and sys.argv[1] == "--torch-worker":
        _, _, in_npy, out_npy, meta_json, mdl_path, t_size, ovl = sys.argv[:8]
        b_size = int(sys.argv[8]) if len(sys.argv) >= 9 else 8
        arr = np.load(in_npy).astype(np.float32)
        prob_arr, m_label, _ = run_tiled_pytorch_inprocess(
            arr, None, mdl_path, int(t_size), int(ovl), batch_size=b_size
        )
        np.save(out_npy, prob_arr)
        with open(meta_json, "w", encoding="utf-8") as f:
            json.dump({"method": m_label}, f)
