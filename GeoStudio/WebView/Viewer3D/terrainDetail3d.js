/* TerrainDetail3D: Streams full-resolution GDAL sub-window tiles when zoomed in */
window.TerrainDetail3D = (function () {
  let detailMesh = null;
  let detailMat = null;
  let detailHeightTex = null;
  let detailRgbTex = null;
  let timer = null;
  let lastKey = "";
  let reqId = 0;

  function scheduleRefine(ctx, camera, controls) {
    if (timer) clearTimeout(timer);
    timer = setTimeout(() => refineNow(ctx, camera, controls), 220);
  }

  async function refineNow(ctx, camera, controls) {
    if (!ctx || !ctx.meta || ctx.kind !== "terrain") return;
    const { meta, serverUrl, filePath, scene } = ctx;
    const worldW = meta.WorldWidthMeters || Math.max(1, meta.MaxX - meta.MinX);
    const worldH = meta.WorldHeightMeters || Math.max(1, meta.MaxY - meta.MinY);

    const dist = camera.position.distanceTo(controls.target);
    const halfFov = (camera.fov * 0.5) * Math.PI / 180;
    const visHalf = dist * Math.tan(halfFov) * 1.45;
    if (dist >= Math.max(worldW, worldH) * 0.85) {
      dispose(scene);
      return;
    }

    const tx = controls.target.x;
    const tz = controls.target.z;
    const u0 = Math.max(0, Math.min(1, (tx - visHalf) / worldW + 0.5));
    const u1 = Math.max(0, Math.min(1, (tx + visHalf) / worldW + 0.5));
    const v0 = Math.max(0, Math.min(1, (tz - visHalf) / worldH + 0.5));
    const v1 = Math.max(0, Math.min(1, (tz + visHalf) / worldH + 0.5));
    if (u1 - u0 < 0.01 || v1 - v0 < 0.01) return;

    const xOff = Math.floor(u0 * meta.Width);
    const yOff = Math.floor(v0 * meta.Height);
    const xSize = Math.max(32, Math.min(meta.Width - xOff, Math.ceil((u1 - u0) * meta.Width)));
    const ySize = Math.max(32, Math.min(meta.Height - yOff, Math.ceil((v1 - v0) * meta.Height)));
    const outRes = Math.min(1536, Math.max(xSize, ySize));

    const key = `${filePath}:${xOff}:${yOff}:${xSize}:${ySize}:${outRes}`;
    if (key === lastKey) return;
    lastKey = key;

    const myReq = ++reqId;
    const url = `${serverUrl}/api/dem/tile?path=${encodeURIComponent(filePath)}&xOff=${xOff}&yOff=${yOff}&xSize=${xSize}&ySize=${ySize}&outW=${outRes}&outH=${outRes}`;
    const resp = await fetch(url);
    if (!resp.ok || myReq !== reqId) return;
    const f32 = new Float32Array(await resp.arrayBuffer());
    if (myReq !== reqId) return;

    const baseMat = window.Terrain3D.getMaterial();
    if (!baseMat) return;

    dispose(scene);
    detailHeightTex = new THREE.DataTexture(f32, outRes, outRes, THREE.RedFormat, THREE.FloatType);
    detailHeightTex.minFilter = THREE.NearestFilter;
    detailHeightTex.magFilter = THREE.NearestFilter;
    detailHeightTex.needsUpdate = true;

    const patchW = (xSize / meta.Width) * worldW;
    const patchH = (ySize / meta.Height) * worldH;
    const cx = ((xOff + xSize * 0.5) / meta.Width - 0.5) * worldW;
    const cz = ((yOff + ySize * 0.5) / meta.Height - 0.5) * worldH;

    const segs = Math.min(1023, outRes - 1);
    const geom = new THREE.PlaneGeometry(patchW, patchH, segs, segs);
    detailMat = baseMat.clone();
    detailMat.uniforms.uHeightMap.value = detailHeightTex;
    detailMat.uniforms.uTexel.value = new THREE.Vector2(1 / outRes, 1 / outRes);
    detailMat.uniforms.uCellSize.value = new THREE.Vector2(patchW / outRes, patchH / outRes);
    detailMat.polygonOffset = true;
    detailMat.polygonOffsetFactor = -2;
    detailMat.polygonOffsetUnits = -2;

    detailMesh = new THREE.Mesh(geom, detailMat);
    detailMesh.position.set(cx, 0.02, cz);
    scene.add(detailMesh);
  }

  function syncUniforms(baseMat) {
    if (!detailMat || !baseMat) return;
    detailMat.uniforms.uZExag.value = baseMat.uniforms.uZExag.value;
    detailMat.uniforms.uColorMode.value = baseMat.uniforms.uColorMode.value;
  }

  function dispose(scene) {
    lastKey = "";
    if (detailMesh) {
      scene.remove(detailMesh);
      detailMesh.geometry.dispose();
      if (detailMat) detailMat.dispose();
      if (detailHeightTex) detailHeightTex.dispose();
      if (detailRgbTex) detailRgbTex.dispose();
      detailMesh = detailMat = detailHeightTex = detailRgbTex = null;
    }
  }

  return { scheduleRefine, syncUniforms, dispose };
})();
