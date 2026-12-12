/* Adaptive side-panel controls for Point Cloud (LAZ/LAS/COPC) vs Terrain (DEM/DTM/DSM) */
window.Viewer3DControls = (function () {
  const PC_MODES = [
    { id: 0, label: "Color Lidar by RGB / Elev" },
    { id: 1, label: "Color Lidar by Elevation (Turbo)" },
    { id: 2, label: "Color Lidar by Intensity" },
    { id: 3, label: "Color Lidar by Classification" },
    { id: 4, label: "Color Lidar by Return Number" }
  ];

  const PC_BUDGETS = [
    { value: 2000000, label: "Balanced (2M Points - Fast)" },
    { value: 4000000, label: "High Detail (4M Points)" },
    { value: 6000000, label: "Ultra Detail (6M Points)" },
    { value: 10000000, label: "Maximum (10M Points)" },
    { value: 500000, label: "Quick Preview (500K Points)" }
  ];

  const TERRAIN_MODES = [
    { id: 0, label: "Global Mapper Atlas + Shade" },
    { id: 1, label: "Hypsometric Terrain + Shade" },
    { id: 2, label: "Shaded Relief (Hillshade)" },
    { id: 3, label: "Slope Gradient" },
    { id: 4, label: "Aspect (Slope Direction)" },
    { id: 5, label: "Draped RGB / Texture" }
  ];

  const TERRAIN_GRIDS = [
    { value: 1024, label: "High Detail (1024 × 1024 Mesh)" },
    { value: 1536, label: "Ultra Detail (1536 × 1536 Mesh)" },
    { value: 2048, label: "Maximum (2048 × 2048 Mesh)" },
    { value: 512, label: "Balanced (512 × 512 Mesh)" },
    { value: 256, label: "Fast Preview (256 × 256 Mesh)" }
  ];

  function populateSelect(sel, items, defaultVal) {
    sel.innerHTML = "";
    items.forEach((it) => {
      const opt = document.createElement("option");
      opt.value = it.id !== undefined ? it.id : it.value;
      opt.textContent = it.label;
      if (defaultVal !== undefined && String(opt.value) === String(defaultVal)) opt.selected = true;
      sel.appendChild(opt);
    });
  }

  function configureForDataset(kind, meta) {
    const isPc = kind === "pointcloud";
    document.getElementById("grp-symbology-title").textContent = isPc ? "3D Point Cloud Symbology" : `3D ${meta.Role || "Terrain"} Symbology`;

    const selColor = document.getElementById("sel-color");
    const selBudget = document.getElementById("sel-budget");
    const rowSurface = document.getElementById("row-surface-mode");
    const rowPointSize = document.getElementById("row-point-size");

    if (isPc) {
      populateSelect(selColor, PC_MODES, meta.HasRgb ? 0 : 1);
      document.getElementById("lbl-budget").textContent = "Point Budget / Quality:";
      populateSelect(selBudget, PC_BUDGETS, 2000000);
      rowSurface.classList.add("hidden");
      rowPointSize.classList.remove("hidden");
    } else {
      const modes = meta.HasRgb ? TERRAIN_MODES : TERRAIN_MODES.filter((m) => m.id !== 5);
      populateSelect(selColor, modes, meta.HasRgb ? 5 : 0);
      document.getElementById("lbl-budget").textContent = "Surface Mesh Resolution:";
      populateSelect(selBudget, TERRAIN_GRIDS, 2048);
      rowSurface.classList.remove("hidden");
      const surfMode = document.getElementById("sel-surface-mode").value;
      rowPointSize.classList.toggle("hidden", surfMode !== "points");
    }
  }

  return { configureForDataset };
})();
