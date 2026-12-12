/* Terrain3D: GPU-displaced DEM/DTM/DSM surface mesh & point grid renderer */
window.Terrain3D = (function () {
  const VERT = `
    uniform sampler2D uHeightMap;
    uniform vec2 uTexel;
    uniform float uMinZ;
    uniform float uZSpan;
    uniform float uZExag;
    uniform float uPointSize;
    varying vec2 vUv;
    varying float vValid;
    varying float vElevNorm;

    bool isValidZ(float z) {
      return z == z && abs(z) < 90000.0 && (uMinZ <= 10.0 || z > 0.001);
    }

    float sampleSmoothZ(vec2 uvH, out float valid) {
      vec2 texSize = 1.0 / max(uTexel, vec2(0.0001));
      vec2 f = fract(uvH * texSize - 0.5);
      vec2 base = (floor(uvH * texSize - 0.5) + 0.5) * uTexel;
      float z00 = texture2D(uHeightMap, base).r;
      float z10 = texture2D(uHeightMap, base + vec2(uTexel.x, 0.0)).r;
      float z01 = texture2D(uHeightMap, base + vec2(0.0, uTexel.y)).r;
      float z11 = texture2D(uHeightMap, base + uTexel).r;
      if (!isValidZ(z00)) { valid = 0.0; return 0.0; }
      valid = 1.0;
      if (!isValidZ(z10)) z10 = z00;
      if (!isValidZ(z01)) z01 = z00;
      if (!isValidZ(z11)) z11 = z00;
      return mix(mix(z00, z10, f.x), mix(z01, z11, f.x), f.y);
    }

    void main() {
      vUv = uv;
      float z = sampleSmoothZ(vec2(uv.x, 1.0 - uv.y), vValid);
      float zRel = vValid > 0.5 ? clamp(z - uMinZ, 0.0, uZSpan * 1.5) : 0.0;
      vElevNorm = uZSpan > 0.001 ? clamp(zRel / uZSpan, 0.0, 1.0) : 0.5;
      vec3 displaced = vec3(position.x, zRel * uZExag, -position.y);
      vec4 mv = modelViewMatrix * vec4(displaced, 1.0);
      gl_PointSize = uPointSize;
      gl_Position = vValid > 0.5 ? (projectionMatrix * mv) : vec4(2.0, 2.0, 2.0, 1.0);
    }
  `;

  const FRAG = `
    uniform sampler2D uHeightMap;
    uniform sampler2D uRgbMap;
    uniform vec2 uTexel;
    uniform vec2 uCellSize;
    uniform float uZExag;
    uniform int uColorMode;
    uniform int uHasRgb;
    varying vec2 vUv;
    varying float vValid;
    varying float vElevNorm;

    vec3 atlas(float t) {
      t = clamp(t, 0.0, 1.0);
      if (t < 0.18) return mix(vec3(0.02, 0.36, 0.88), vec3(0.02, 0.78, 0.68), t / 0.18);
      if (t < 0.42) return mix(vec3(0.02, 0.78, 0.68), vec3(0.14, 0.78, 0.12), (t - 0.18) / 0.24);
      if (t < 0.68) return mix(vec3(0.14, 0.78, 0.12), vec3(0.68, 0.82, 0.06), (t - 0.42) / 0.26);
      if (t < 0.86) return mix(vec3(0.68, 0.82, 0.06), vec3(0.62, 0.36, 0.08), (t - 0.68) / 0.18);
      return mix(vec3(0.62, 0.36, 0.08), vec3(0.78, 0.16, 0.08), (t - 0.86) / 0.14);
    }

    vec3 hypsometric(float t) {
      if (t < 0.25) return mix(vec3(0.16, 0.48, 0.28), vec3(0.45, 0.72, 0.34), t / 0.25);
      if (t < 0.55) return mix(vec3(0.45, 0.72, 0.34), vec3(0.84, 0.74, 0.44), (t - 0.25) / 0.30);
      if (t < 0.80) return mix(vec3(0.84, 0.74, 0.44), vec3(0.58, 0.42, 0.30), (t - 0.55) / 0.25);
      return mix(vec3(0.58, 0.42, 0.30), vec3(0.95, 0.96, 0.98), (t - 0.80) / 0.20);
    }

    void main() {
      if (vValid < 0.5) discard;
      vec2 uvH = vec2(vUv.x, 1.0 - vUv.y);
      float zC = texture2D(uHeightMap, uvH).r;
      float zL = texture2D(uHeightMap, uvH - vec2(uTexel.x, 0.0)).r;
      float zR = texture2D(uHeightMap, uvH + vec2(uTexel.x, 0.0)).r;
      float zD = texture2D(uHeightMap, uvH - vec2(0.0, uTexel.y)).r;
      float zU = texture2D(uHeightMap, uvH + vec2(0.0, uTexel.y)).r;
      if (!(zL == zL && abs(zL) < 1e20)) zL = zC;
      if (!(zR == zR && abs(zR) < 1e20)) zR = zC;
      if (!(zD == zD && abs(zD) < 1e20)) zD = zC;
      if (!(zU == zU && abs(zU) < 1e20)) zU = zC;

      float dx = ((zR - zL) * uZExag) / max(0.01, 2.0 * uCellSize.x);
      float dy = ((zU - zD) * uZExag) / max(0.01, 2.0 * uCellSize.y);
      vec3 n = normalize(vec3(-dx, 1.0, dy));
      float sun = clamp(dot(n, normalize(vec3(0.65, 0.55, 0.52))), 0.0, 1.0);
      float zAvg = 0.25 * (zL + zR + zD + zU);
      float cavity = clamp(1.0 - max(0.0, (zAvg - zC) * uZExag) * 0.45, 0.35, 1.0);
      float shade = clamp((sun * 0.95 + 0.22) * cavity, 0.10, 1.22);

      vec3 col;
      if (uColorMode == 0) col = atlas(vElevNorm) * shade;
      else if (uColorMode == 1) col = hypsometric(vElevNorm) * shade;
      else if (uColorMode == 2) col = vec3(shade * 0.82);
      else if (uColorMode == 3) {
        float slope = clamp(atan(sqrt(dx*dx + dy*dy)) / 1.2, 0.0, 1.0);
        col = mix(vec3(0.15, 0.65, 0.35), vec3(0.88, 0.20, 0.15), slope);
      } else if (uColorMode == 4) {
        float asp = (atan(dy, dx) + 3.14159265) / 6.2831853;
        col = atlas(asp);
      } else if (uColorMode == 5 && uHasRgb == 1) {
        col = texture2D(uRgbMap, uvH).rgb * (0.45 + 0.55 * shade);
      } else {
        col = atlas(vElevNorm) * shade;
      }

      gl_FragColor = vec4(col, 1.0);
    }
  `;

  let meshObj = null;
  let wireObj = null;
  let ptsObj = null;
  let material = null;
  let heightTex = null;
  let rgbTex = null;

  async function load(ctx) {
    dispose(ctx.scene);
    const { serverUrl, filePath, meta, gridSize, setLoading, onLoaded } = ctx;
    setLoading(true, `Streaming ${meta.Role} (${gridSize}×${gridSize})...`);

    const url = `${serverUrl}/api/dem/tile?path=${encodeURIComponent(filePath)}&xOff=0&yOff=0&xSize=${meta.Width}&ySize=${meta.Height}&outW=${gridSize}&outH=${gridSize}`;
    const resp = await fetch(url);
    if (!resp.ok) throw new Error(await resp.text());
    const f32 = new Float32Array(await resp.arrayBuffer());

    heightTex = new THREE.DataTexture(f32, gridSize, gridSize, THREE.RedFormat, THREE.FloatType);
    heightTex.minFilter = THREE.NearestFilter;
    heightTex.magFilter = THREE.NearestFilter;
    heightTex.needsUpdate = true;

    let hasRgb = 0;
    if (meta.HasRgb) {
      const rgbUrl = `${serverUrl}/api/dem/rgb?path=${encodeURIComponent(filePath)}&xOff=0&yOff=0&xSize=${meta.Width}&ySize=${meta.Height}&outW=${gridSize}&outH=${gridSize}`;
      const rgbResp = await fetch(rgbUrl);
      if (rgbResp.status === 200) {
        const u8 = new Uint8Array(await rgbResp.arrayBuffer());
        rgbTex = new THREE.DataTexture(u8, gridSize, gridSize, THREE.RGBFormat, THREE.UnsignedByteType);
        rgbTex.minFilter = THREE.LinearFilter;
        rgbTex.magFilter = THREE.LinearFilter;
        rgbTex.needsUpdate = true;
        hasRgb = 1;
      }
    } else {
      rgbTex = new THREE.DataTexture(new Uint8Array([128, 128, 128]), 1, 1, THREE.RGBFormat, THREE.UnsignedByteType);
      rgbTex.needsUpdate = true;
    }

    const worldW = meta.WorldWidthMeters || Math.max(1, meta.MaxX - meta.MinX);
    const worldH = meta.WorldHeightMeters || Math.max(1, meta.MaxY - meta.MinY);
    const zSpan = Math.max(0.1, meta.MaxZ - meta.MinZ);
    const segs = Math.min(1024, gridSize - 1);

    const geom = new THREE.PlaneGeometry(worldW, worldH, segs, segs);
    material = new THREE.ShaderMaterial({
      vertexShader: VERT,
      fragmentShader: FRAG,
      side: THREE.DoubleSide,
      uniforms: {
        uHeightMap: { value: heightTex },
        uRgbMap: { value: rgbTex },
        uTexel: { value: new THREE.Vector2(1 / gridSize, 1 / gridSize) },
        uCellSize: { value: new THREE.Vector2(worldW / gridSize, worldH / gridSize) },
        uMinZ: { value: meta.MinZ },
        uZSpan: { value: zSpan },
        uZExag: { value: ctx.zExag },
        uPointSize: { value: ctx.pointSize },
        uColorMode: { value: ctx.colorModeIdx || 0 },
        uHasRgb: { value: hasRgb }
      }
    });

    meshObj = new THREE.Mesh(geom, material);
    wireObj = new THREE.Mesh(geom, new THREE.MeshBasicMaterial({ color: 0x0f172a, wireframe: true, transparent: true, opacity: 0.25 }));
    ptsObj = new THREE.Points(geom, material);

    ctx.scene.add(meshObj);
    ctx.scene.add(wireObj);
    ctx.scene.add(ptsObj);
    setSurfaceMode(ctx.surfaceMode || "mesh");

    setLoading(false);
    onLoaded({
      width: worldW,
      height: worldH,
      zSpan,
      statText: `Grid Surface: <b>${meta.Width.toLocaleString()} × ${meta.Height.toLocaleString()}</b> (${gridSize}px LOD)`
    });
  }

  function setSurfaceMode(mode) {
    if (!meshObj) return;
    meshObj.visible = (mode === "mesh" || mode === "wireframe");
    wireObj.visible = (mode === "wireframe");
    ptsObj.visible = (mode === "points");
  }

  function updateUniforms(opts) {
    if (!material) return;
    if (opts.zExag !== undefined) material.uniforms.uZExag.value = opts.zExag;
    if (opts.pointSize !== undefined) material.uniforms.uPointSize.value = opts.pointSize;
    if (opts.colorModeIdx !== undefined) material.uniforms.uColorMode.value = opts.colorModeIdx;
    if (opts.surfaceMode !== undefined) setSurfaceMode(opts.surfaceMode);
  }

  function dispose(scene) {
    if (meshObj) {
      scene.remove(meshObj); scene.remove(wireObj); scene.remove(ptsObj);
      meshObj.geometry.dispose();
      wireObj.material.dispose();
      if (material) material.dispose();
      if (heightTex) heightTex.dispose();
      if (rgbTex) rgbTex.dispose();
      meshObj = wireObj = ptsObj = material = heightTex = rgbTex = null;
    }
  }

  return { load, updateUniforms, dispose, getMaterial: () => material };
})();
