/* GeoStudio 3D Workstation App (Three.js + WebGL2) */
(function () {
  const canvas = document.getElementById("three-canvas");
  const wrap = document.getElementById("viewport-wrap");

  const renderer = new THREE.WebGLRenderer({ canvas, antialias: true, preserveDrawingBuffer: true });
  renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
  renderer.setClearColor(0x0f172a, 1);

  const scene = new THREE.Scene();
  const camera = new THREE.PerspectiveCamera(50, 1, 0.1, 1000000);
  const controls = new THREE.OrbitControls(camera, renderer.domElement);
  controls.enableDamping = true;
  controls.dampingFactor = 0.08;

  let gridHelper = null;
  let bboxHelper = null;
  let currentKind = null;
  let currentServer = "";
  let currentFile = "";
  let currentMeta = null;
  let lastSceneExtent = { width: 200, height: 200, zSpan: 50 };

  function resize() {
    const w = wrap.clientWidth || 800;
    const h = wrap.clientHeight || 600;
    renderer.setSize(w, h, false);
    camera.aspect = w / h;
    camera.updateProjectionMatrix();
  }
  window.addEventListener("resize", resize);
  resize();

  function setLoading(active, msg) {
    const pill = document.getElementById("loading-pill");
    pill.textContent = msg || "Streaming 3D data...";
    pill.classList.toggle("hidden", !active);
  }

  function rebuildGuides(ext) {
    if (gridHelper) { scene.remove(gridHelper); gridHelper.geometry.dispose(); }
    if (bboxHelper) { scene.remove(bboxHelper); bboxHelper.geometry.dispose(); }

    const size = Math.max(ext.width, ext.height, 20) * 1.25;
    gridHelper = new THREE.GridHelper(size, 20, 0x64748b, 0x334155);
    gridHelper.visible = document.getElementById("chk-grid").checked;
    scene.add(gridHelper);

    const exag = parseFloat(document.getElementById("rng-exag").value);
    const box = new THREE.Box3(
      new THREE.Vector3(-ext.width * 0.5, 0, -ext.height * 0.5),
      new THREE.Vector3(ext.width * 0.5, Math.max(1, ext.zSpan * exag), ext.height * 0.5)
    );
    bboxHelper = new THREE.Box3Helper(box, 0x64748b);
    bboxHelper.visible = document.getElementById("chk-bbox").checked;
    scene.add(bboxHelper);
  }

  function setIsoView() {
    const d = Math.max(lastSceneExtent.width, lastSceneExtent.height, 30) * 0.95;
    controls.target.set(0, lastSceneExtent.zSpan * 0.25, 0);
    camera.position.set(d * 0.7, d * 0.55, d * 0.7);
    camera.near = Math.max(0.1, d * 0.001);
    camera.far = Math.max(10000, d * 25);
    camera.updateProjectionMatrix();
    controls.update();
  }

  function setTopView() {
    const d = Math.max(lastSceneExtent.width, lastSceneExtent.height, 30) * 1.15;
    controls.target.set(0, 0, 0);
    camera.position.set(0, d, 0.01);
    controls.update();
  }

  async function renderActiveDataset() {
    if (!currentMeta) return;
    const budget = parseInt(document.getElementById("sel-budget").value, 10);
    const colorModeIdx = parseInt(document.getElementById("sel-color").value, 10) || 0;
    const zExag = parseFloat(document.getElementById("rng-exag").value);
    const pointSize = parseFloat(document.getElementById("rng-psize").value);
    const surfaceMode = document.getElementById("sel-surface-mode").value;

    const ctx = {
      scene, serverUrl: currentServer, filePath: currentFile, meta: currentMeta,
      budget, gridSize: budget, colorModeIdx, zExag, pointSize, surfaceMode,
      setLoading,
      onLoaded: (info) => {
        lastSceneExtent = info;
        rebuildGuides(info);
        setIsoView();
      }
    };

    window.PointCloud3D.dispose(scene);
    window.Terrain3D.dispose(scene);
    if (window.TerrainDetail3D) window.TerrainDetail3D.dispose(scene);
    if (currentKind === "pointcloud") await window.PointCloud3D.load(ctx);
    else await window.Terrain3D.load(ctx);
  }

  let zoomRefineBound = false;
  function bindZoomRefine() {
    if (zoomRefineBound) return;
    zoomRefineBound = true;
    controls.domElement.addEventListener("pointerup", () => {
      if (currentKind === "terrain" && currentMeta && window.TerrainDetail3D)
        window.TerrainDetail3D.scheduleRefine({ scene, serverUrl: currentServer, filePath: currentFile, meta: currentMeta, kind: currentKind }, camera, controls);
    });
    controls.domElement.addEventListener("wheel", () => {
      if (currentKind === "terrain" && currentMeta && window.TerrainDetail3D)
        window.TerrainDetail3D.scheduleRefine({ scene, serverUrl: currentServer, filePath: currentFile, meta: currentMeta, kind: currentKind }, camera, controls);
    });
  }
  bindZoomRefine();

  window.loadDataset = async function (serverUrl, filePath) {
    try {
      currentServer = serverUrl;
      currentFile = filePath;
      const name = filePath.split(/[\\/]/).pop();
      document.getElementById("lbl-dataset").innerHTML = `Dataset: <b>${name}</b>`;
      setLoading(true, "Inspecting 3D dataset header...");

      const resp = await fetch(`${serverUrl}/api/meta?path=${encodeURIComponent(filePath)}`);
      if (!resp.ok) throw new Error(await resp.text());
      const res = await resp.json();

      currentKind = res.kind;
      currentMeta = res.data;
      window.Viewer3DControls.configureForDataset(currentKind, currentMeta);
      await renderActiveDataset();
    } catch (err) {
      setLoading(false);
      document.getElementById("lbl-dataset").innerHTML = `<span style="color:#dc2626">${err.message}</span>`;
    }
  };

  function activeRenderer() { return currentKind === "pointcloud" ? window.PointCloud3D : window.Terrain3D; }

  document.getElementById("sel-color").addEventListener("change", (e) => {
    activeRenderer().updateUniforms({ colorModeIdx: parseInt(e.target.value, 10) });
    if (window.TerrainDetail3D && window.Terrain3D.getMaterial) window.TerrainDetail3D.syncUniforms(window.Terrain3D.getMaterial());
  });
  document.getElementById("sel-budget").addEventListener("change", () => renderActiveDataset());
  document.getElementById("sel-surface-mode").addEventListener("change", (e) => {
    document.getElementById("row-point-size").classList.toggle("hidden", e.target.value !== "points");
    window.Terrain3D.updateUniforms({ surfaceMode: e.target.value });
  });
  document.getElementById("rng-psize").addEventListener("input", (e) => {
    const v = parseFloat(e.target.value);
    document.getElementById("val-psize").textContent = v.toFixed(1);
    activeRenderer().updateUniforms({ pointSize: v });
  });
  document.getElementById("rng-exag").addEventListener("input", (e) => {
    const v = parseFloat(e.target.value);
    document.getElementById("val-exag").textContent = `${v.toFixed(1)}x`;
    activeRenderer().updateUniforms({ zExag: v });
    if (window.TerrainDetail3D && window.Terrain3D.getMaterial) window.TerrainDetail3D.syncUniforms(window.Terrain3D.getMaterial());
    rebuildGuides(lastSceneExtent);
  });
  document.getElementById("chk-grid").addEventListener("change", (e) => { if (gridHelper) gridHelper.visible = e.target.checked; });
  document.getElementById("chk-bbox").addEventListener("change", (e) => { if (bboxHelper) bboxHelper.visible = e.target.checked; });
  document.getElementById("sel-theme").addEventListener("change", (e) => {
    const map = { dark: 0x0f172a, gray: 0x1e293b, sky: 0x87bfe8, white: 0xf8fafc };
    renderer.setClearColor(map[e.target.value] ?? 0x0f172a, 1);
  });
  document.getElementById("btn-top").addEventListener("click", setTopView);
  document.getElementById("btn-iso").addEventListener("click", setIsoView);
  document.getElementById("btn-reset").addEventListener("click", setIsoView);
  document.getElementById("btn-snapshot").addEventListener("click", () => {
    const dataUrl = canvas.toDataURL("image/png");
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage(JSON.stringify({ type: "snapshot", dataUrl }));
    }
  });

  function animate() {
    requestAnimationFrame(animate);
    controls.update();
    renderer.render(scene, camera);
  }
  animate();
})();
