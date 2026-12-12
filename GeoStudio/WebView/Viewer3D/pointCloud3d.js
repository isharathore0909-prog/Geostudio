/* PointCloud3D: GPU-accelerated LAZ/LAS/COPC renderer with shader colormaps */
window.PointCloud3D = (function () {
  const VERT = `
    attribute vec3 aRgb;
    attribute float aIntensity;
    attribute float aClass;
    attribute float aReturn;
    uniform float uPointSize;
    uniform float uZExag;
    uniform float uZSpan;
    uniform int uColorMode;
    varying vec3 vColor;

    vec3 turbo(float t) {
      t = clamp(t, 0.0, 1.0);
      vec3 r = vec3(0.1357, 0.0914, 0.1066);
      vec3 g = vec3(4.6153, 2.2641, 12.6974);
      vec3 b = vec3(-42.6603, -2.0764, -60.5498);
      vec3 c = vec3(132.1310, 4.9225, 110.3627);
      vec3 d = vec3(-152.9423, -8.3622, -89.9031);
      vec3 e = vec3(59.2863, 3.2856, 27.3482);
      return clamp(r + t*(g + t*(b + t*(c + t*(d + t*e)))), 0.0, 1.0);
    }

    vec3 classColor(float cls) {
      int c = int(cls + 0.5);
      if (c == 2) return vec3(0.58, 0.42, 0.25); // Ground
      if (c == 3) return vec3(0.45, 0.78, 0.35); // Low Veg
      if (c == 4) return vec3(0.22, 0.68, 0.28); // Med Veg
      if (c == 5) return vec3(0.09, 0.48, 0.18); // High Veg
      if (c == 6) return vec3(0.90, 0.30, 0.25); // Building
      if (c == 7) return vec3(0.75, 0.20, 0.75); // Noise
      if (c == 9) return vec3(0.15, 0.55, 0.95); // Water
      return vec3(0.68, 0.75, 0.85);
    }

    vec3 returnColor(float rn) {
      int r = int(rn + 0.5);
      if (r <= 1) return vec3(0.20, 0.65, 0.95);
      if (r == 2) return vec3(0.25, 0.85, 0.45);
      if (r == 3) return vec3(0.95, 0.75, 0.20);
      return vec3(0.90, 0.30, 0.30);
    }

    void main() {
      vec3 pos = vec3(position.x, position.z * uZExag, -position.y);
      float zNorm = uZSpan > 0.001 ? clamp(position.z / uZSpan, 0.0, 1.0) : 0.5;
      bool hasRgb = (aRgb.r + aRgb.g + aRgb.b) > 0.001;

      if (uColorMode == 0) vColor = hasRgb ? aRgb : turbo(zNorm);
      else if (uColorMode == 1) vColor = turbo(zNorm);
      else if (uColorMode == 2) vColor = vec3(clamp(aIntensity, 0.0, 1.0));
      else if (uColorMode == 3) vColor = classColor(aClass);
      else vColor = returnColor(aReturn);

      vec4 mv = modelViewMatrix * vec4(pos, 1.0);
      gl_PointSize = clamp(uPointSize * (280.0 / max(1.0, -mv.z)), 1.0, 18.0);
      gl_Position = projectionMatrix * mv;
    }
  `;

  const FRAG = `
    varying vec3 vColor;
    void main() {
      vec2 d = gl_PointCoord - vec2(0.5);
      if (dot(d, d) > 0.25) discard;
      gl_FragColor = vec4(vColor, 1.0);
    }
  `;

  let pointsObj = null;
  let material = null;

  async function load(ctx) {
    dispose(ctx.scene);
    const { serverUrl, filePath, meta, budget, setLoading, onLoaded } = ctx;
    setLoading(true, `Streaming ${meta.Role} (${(budget / 1e6).toFixed(1)}M budget)...`);

    const url = `${serverUrl}/api/pc/batch?path=${encodeURIComponent(filePath)}&start=0&maxPoints=${budget}`;
    const resp = await fetch(url);
    if (!resp.ok) throw new Error(await resp.text());
    const buf = await resp.arrayBuffer();
    const f32 = new Float32Array(buf);
    const count = Math.floor(f32.length / 9);
    if (count === 0) throw new Error("No points returned from file.");

    const pos = new Float32Array(count * 3);
    const rgb = new Float32Array(count * 3);
    const intensity = new Float32Array(count);
    const cls = new Float32Array(count);
    const ret = new Float32Array(count);

    for (let i = 0; i < count; i++) {
      const o = i * 9;
      const p3 = i * 3;
      pos[p3] = f32[o];
      pos[p3 + 1] = f32[o + 1];
      pos[p3 + 2] = f32[o + 2];
      intensity[i] = f32[o + 3];
      cls[i] = f32[o + 4];
      ret[i] = f32[o + 5];
      rgb[p3] = f32[o + 6];
      rgb[p3 + 1] = f32[o + 7];
      rgb[p3 + 2] = f32[o + 8];
    }

    const geom = new THREE.BufferGeometry();
    geom.setAttribute("position", new THREE.BufferAttribute(pos, 3));
    geom.setAttribute("aRgb", new THREE.BufferAttribute(rgb, 3));
    geom.setAttribute("aIntensity", new THREE.BufferAttribute(intensity, 1));
    geom.setAttribute("aClass", new THREE.BufferAttribute(cls, 1));
    geom.setAttribute("aReturn", new THREE.BufferAttribute(ret, 1));
    geom.computeBoundingBox();

    const zSpan = Math.max(0.1, meta.MaxZ - meta.MinZ);
    material = new THREE.ShaderMaterial({
      vertexShader: VERT,
      fragmentShader: FRAG,
      uniforms: {
        uPointSize: { value: ctx.pointSize },
        uZExag: { value: ctx.zExag },
        uZSpan: { value: zSpan },
        uColorMode: { value: ctx.colorModeIdx || 0 }
      }
    });

    pointsObj = new THREE.Points(geom, material);
    ctx.scene.add(pointsObj);

    const w = meta.WorldWidthMeters || (meta.MaxX - meta.MinX);
    const h = meta.WorldHeightMeters || (meta.MaxY - meta.MinY);
    setLoading(false);
    onLoaded({
      width: w,
      height: h,
      zSpan,
      statText: `Points Rendered: <b>${count.toLocaleString()}</b> (of ${Number(meta.TotalPoints).toLocaleString()})`
    });
  }

  function updateUniforms(opts) {
    if (!material) return;
    if (opts.pointSize !== undefined) material.uniforms.uPointSize.value = opts.pointSize;
    if (opts.zExag !== undefined) material.uniforms.uZExag.value = opts.zExag;
    if (opts.colorModeIdx !== undefined) material.uniforms.uColorMode.value = opts.colorModeIdx;
  }

  function dispose(scene) {
    if (pointsObj) {
      scene.remove(pointsObj);
      pointsObj.geometry.dispose();
      if (material) material.dispose();
      pointsObj = null;
      material = null;
    }
  }

  return { load, updateUniforms, dispose };
})();
