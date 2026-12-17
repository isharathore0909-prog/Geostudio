// IPC Bridge Handlers for Vector Datasets (Loading & GPU Toggle)
function createFastHeavyVectorLayer(msg, layerId, layerName, baseColor, layerZIndex, layerStart) {
  const initVis = msg.visible !== undefined ? !!msg.visible : true;
  const initOpac = msg.opacity !== undefined ? parseFloat(msg.opacity) : 1.0;

  let originX = 0, originY = 0;
  let ptBuf = null;     // Float32Array [dx, dy, ...]
  let lineBuf = null;   // Float32Array [dx1, dy1, dx2, dy2, ...]
  let polyBatches = []; // [{ color, items: [{ coords: Float32Array, minX, minY, maxX, maxY }] }]
  let featureTotal = 0;

  const canvas = document.createElement('canvas');
  canvas.style.position = 'absolute';
  canvas.style.left = '0';
  canvas.style.top = '0';
  canvas.style.width = '100%';
  canvas.style.height = '100%';
  canvas.style.pointerEvents = 'none';
  const ctx = canvas.getContext('2d');

  const fastLayer = new ol.layer.Layer({
    zIndex: layerZIndex,
    visible: initVis,
    opacity: initOpac,
    render: function (frameState) {
      const w = Math.max(1, Math.round(frameState.size[0] * frameState.pixelRatio));
      const h = Math.max(1, Math.round(frameState.size[1] * frameState.pixelRatio));
      if (canvas.width !== w || canvas.height !== h) {
        canvas.width = w;
        canvas.height = h;
      }
      ctx.clearRect(0, 0, w, h);
      if ((!ptBuf || ptBuf.length === 0) && (!lineBuf || lineBuf.length === 0) && polyBatches.length === 0) return canvas;

      const dpr = frameState.pixelRatio || 1;
      const res = frameState.viewState.resolution;
      const center = frameState.viewState.center;
      const ext = frameState.extent;
      const halfW = w * 0.5;
      const halfH = h * 0.5;
      const invResDpr = dpr / res;
      const dxOrigin = originX - center[0];
      const dyOrigin = originY - center[1];
      const minX = ext[0] - originX, minY = ext[1] - originY;
      const maxX = ext[2] - originX, maxY = ext[3] - originY;

      ctx.save();
      const layerOpacity = fastLayer.getOpacity();
      if (fastLayer.get('renderMode') === 'nosymbol') {
        ctx.restore();
        return canvas;
      }
      const isCustomStyled = !!fastLayer.get('customStyled');
      const customFillColor = fastLayer.get('fillColor');
      const customFillOpacity = fastLayer.get('fillOpacity');
      const activeStrokeColor = fastLayer.get('strokeColor') || fastLayer.get('baseColor') || baseColor;
      const activeStrokeWidth = fastLayer.get('strokeWidth') || 1.3;

      // 0. Draw Filled Polygons batched by color (64 fills instead of 13,000+) with viewport + sub-pixel culling
      if (polyBatches.length > 0) {
        const fillAlpha = (isCustomStyled && typeof customFillOpacity === 'number') ? customFillOpacity : 0.72;
        ctx.globalAlpha = layerOpacity * fillAlpha;
        const minSpanPx = 1.5 * dpr;
        for (let bIdx = 0; bIdx < polyBatches.length; bIdx++) {
          const batch = polyBatches[bIdx];
          const items = batch.items;
          ctx.fillStyle = (isCustomStyled && customFillColor) ? customFillColor : batch.color;
          ctx.beginPath();
          let hasPath = false;
          for (let pIdx = 0; pIdx < items.length; pIdx++) {
            const poly = items[pIdx];
            if (poly.maxX < minX || poly.minX > maxX || poly.maxY < minY || poly.minY > maxY) continue;
            if ((poly.maxX - poly.minX) * invResDpr < minSpanPx && (poly.maxY - poly.minY) * invResDpr < minSpanPx) continue;
            const c = poly.coords;
            if (c.length < 6) continue;
            let lastPx = halfW + (c[0] + dxOrigin) * invResDpr;
            let lastPy = halfH - (c[1] + dyOrigin) * invResDpr;
            ctx.moveTo(lastPx, lastPy);
            for (let k = 2; k < c.length; k += 2) {
              const px = halfW + (c[k] + dxOrigin) * invResDpr;
              const py = halfH - (c[k + 1] + dyOrigin) * invResDpr;
              if (Math.abs(px - lastPx) + Math.abs(py - lastPy) < minSpanPx && k + 2 < c.length) continue;
              ctx.lineTo(px, py);
              lastPx = px;
              lastPy = py;
            }
            ctx.closePath();
            hasPath = true;
          }
          if (hasPath) ctx.fill();
        }
      }

      ctx.globalAlpha = layerOpacity;

      // 1. Draw Lines with viewport + sub-pixel culling (never break mid-array so layers never disappear)
      if (lineBuf && lineBuf.length > 0) {
        ctx.strokeStyle = activeStrokeColor;
        ctx.lineWidth = Math.max(1, activeStrokeWidth * dpr);
        ctx.beginPath();
        const minSegPx = 0.75 * dpr;
        for (let i = 0; i < lineBuf.length; i += 4) {
          const x1 = lineBuf[i], y1 = lineBuf[i + 1], x2 = lineBuf[i + 2], y2 = lineBuf[i + 3];
          if ((x1 < minX && x2 < minX) || (x1 > maxX && x2 > maxX) ||
              (y1 < minY && y2 < minY) || (y1 > maxY && y2 > maxY)) continue;
          const px1 = halfW + (x1 + dxOrigin) * invResDpr;
          const py1 = halfH - (y1 + dyOrigin) * invResDpr;
          const px2 = halfW + (x2 + dxOrigin) * invResDpr;
          const py2 = halfH - (y2 + dyOrigin) * invResDpr;
          if (Math.abs(px2 - px1) + Math.abs(py2 - py1) < minSegPx) continue;
          ctx.moveTo(px1, py1);
          ctx.lineTo(px2, py2);
        }
        ctx.stroke();
      }

      // 2. Draw Points with viewport culling + 3px screen-grid occupancy
      if (ptBuf && ptBuf.length > 0) {
        const cell = Math.max(2, Math.round(3 * dpr));
        const gw = Math.ceil(w / cell) + 1;
        const gh = Math.ceil(h / cell) + 1;
        const seen = new Uint8Array(gw * gh);
        const r = Math.max(2, 3 * dpr);
        ctx.fillStyle = activeStrokeColor;
        ctx.strokeStyle = '#ffffff';
        ctx.lineWidth = Math.max(0.8, 1 * dpr);
        for (let i = 0; i < ptBuf.length; i += 2) {
          const x = ptBuf[i], y = ptBuf[i + 1];
          if (x < minX || x > maxX || y < minY || y > maxY) continue;
          const px = halfW + (x + dxOrigin) * invResDpr;
          const py = halfH - (y + dyOrigin) * invResDpr;
          const gx = (px / cell) | 0;
          const gy = (py / cell) | 0;
          if (gx < 0 || gy < 0 || gx >= gw || gy >= gh) continue;
          const idx = gy * gw + gx;
          if (seen[idx]) continue;
          seen[idx] = 1;
          ctx.fillRect(px - r * 0.5, py - r * 0.5, r, r);
        }
      }

      ctx.restore();
      return canvas;
    }
  });

  fastLayer.set('id', layerId);
  fastLayer.set('name', layerName);
  fastLayer.set('type', 'Vector');
  fastLayer.set('isContour', !!msg.isContour);
  fastLayer.set('baseColor', baseColor);
  fastLayer.set('gpuAccelerated', true);
  fastLayer.set('renderMode', 'fast-canvas');
  map.addLayer(fastLayer);

  if (msg.bounds) {
    const minX = Math.min(msg.bounds[0], msg.bounds[2]);
    const maxX = Math.max(msg.bounds[0], msg.bounds[2]);
    const minY = Math.min(msg.bounds[1], msg.bounds[3]);
    const maxY = Math.max(msg.bounds[1], msg.bounds[3]);
    if (Math.abs(minX) <= 180 && Math.abs(maxX) <= 180 && Math.abs(minY) <= 90 && Math.abs(maxY) <= 90) {
      const p1 = ol.proj.fromLonLat([minX, minY]);
      const p2 = ol.proj.fromLonLat([maxX, maxY]);
      mapView.fit([Math.min(p1[0], p2[0]), Math.min(p1[1], p2[1]), Math.max(p1[0], p2[0]), Math.max(p1[1], p2[1])], { padding: [50, 50, 50, 50], duration: 500 });
    }
  }

  if (msg.url) {
    fetch(msg.url).then(r => r.json()).then(geoJson => {
      const feats = (geoJson && geoJson.features) ? geoJson.features : [];
      featureTotal = feats.length;
      if (featureTotal === 0) return;

      // Compute origin from first valid coordinate
      for (let i = 0; i < Math.min(featureTotal, 50); i++) {
        const g = feats[i].geometry;
        if (!g || !g.coordinates) continue;
        let c = null;
        if (g.type === 'Point') c = g.coordinates;
        else if (g.type === 'LineString') c = g.coordinates[0];
        else if (g.type === 'Polygon' && g.coordinates[0]) c = g.coordinates[0][0];
        else if (g.type === 'MultiPolygon' && g.coordinates[0] && g.coordinates[0][0]) c = g.coordinates[0][0][0];
        if (c && typeof c[0] === 'number') {
          const p = ol.proj.fromLonLat([c[0], c[1]]);
          originX = p[0];
          originY = p[1];
          break;
        }
      }

      const pts = [];
      const segs = [];
      const polys = [];
      const pushRing = (ring) => {
        if (!ring || ring.length < 2) return;
        const step = ring.length > 60 ? Math.ceil(ring.length / 40) : 1;
        let prev = ol.proj.fromLonLat([ring[0][0], ring[0][1]]);
        for (let k = step; k < ring.length; k += step) {
          const cur = ol.proj.fromLonLat([ring[k][0], ring[k][1]]);
          segs.push(prev[0] - originX, prev[1] - originY, cur[0] - originX, cur[1] - originY);
          prev = cur;
        }
      };
      const pushPolyRing = (ring, fillColor) => {
        if (!ring || ring.length < 3) return;
        const step = ring.length > 120 ? Math.ceil(ring.length / 80) : 1;
        const coords = [];
        let pMinX = Infinity, pMinY = Infinity, pMaxX = -Infinity, pMaxY = -Infinity;
        for (let k = 0; k < ring.length; k += step) {
          const pt = ol.proj.fromLonLat([ring[k][0], ring[k][1]]);
          const x = pt[0] - originX;
          const y = pt[1] - originY;
          coords.push(x, y);
          if (x < pMinX) pMinX = x;
          if (x > pMaxX) pMaxX = x;
          if (y < pMinY) pMinY = y;
          if (y > pMaxY) pMaxY = y;
        }
        if (coords.length >= 6) {
          polys.push({ coords: new Float32Array(coords), minX: pMinX, minY: pMinY, maxX: pMaxX, maxY: pMaxY, color: fillColor });
        }
      };

      for (let i = 0; i < featureTotal; i++) {
        const feat = feats[i];
        const g = feat.geometry;
        if (!g || !g.coordinates) continue;
        const props = feat.properties || {};
        const polyColor = props.fillColor || props.color || baseColor;
        if (g.type === 'Point') {
          const p = ol.proj.fromLonLat([g.coordinates[0], g.coordinates[1]]);
          pts.push(p[0] - originX, p[1] - originY);
        } else if (g.type === 'MultiPoint') {
          for (let m = 0; m < g.coordinates.length; m++) {
            const p = ol.proj.fromLonLat([g.coordinates[m][0], g.coordinates[m][1]]);
            pts.push(p[0] - originX, p[1] - originY);
          }
        } else if (g.type === 'LineString') {
          pushRing(g.coordinates);
        } else if (g.type === 'MultiLineString') {
          for (let m = 0; m < g.coordinates.length; m++) pushRing(g.coordinates[m]);
        } else if (g.type === 'Polygon') {
          if (g.coordinates[0]) {
            pushPolyRing(g.coordinates[0], polyColor);
          }
        } else if (g.type === 'MultiPolygon') {
          for (let m = 0; m < g.coordinates.length; m++) {
            if (g.coordinates[m] && g.coordinates[m][0]) {
              pushPolyRing(g.coordinates[m][0], polyColor);
            }
          }
        }
      }

      if (pts.length > 0) ptBuf = new Float32Array(pts);
      if (segs.length > 0) lineBuf = new Float32Array(segs);
      const batchMap = new Map();
      for (let i = 0; i < polys.length; i++) {
        const p = polys[i];
        let arr = batchMap.get(p.color);
        if (!arr) { arr = []; batchMap.set(p.color, arr); }
        arr.push({ coords: p.coords, minX: p.minX, minY: p.minY, maxX: p.maxX, maxY: p.maxY });
      }
      polyBatches = Array.from(batchMap, ([color, items]) => ({ color, items }));

      const renderMs = Math.max(1, Math.round(performance.now() - layerStart));
      postToHost({ action: 'layerBenchmark', id: layerId, name: layerName, pointsCount: featureTotal, fileLoadMs: msg.fileLoadMs || 0, canvasRenderMs: renderMs, totalMs: (msg.fileLoadMs || 0) + renderMs, type: 'Vector' });
      map.render();
    }).catch(err => console.warn('[Fast Heavy Vector Error]', err));
  }
}

function handleAddVectorLayer(msg) {
  if (!msg.id) return;
  const layerStart = performance.now();
  const layerId = msg.id;
  const layerName = msg.name || 'Vector Dataset';
  const isContour = !!msg.isContour;
  const baseColor = msg.color || (isContour ? '#D97706' : '#10B981');

  map.getLayers().getArray().filter(l => l.get('id') === layerId || l.get('id') === 'vector_' + layerId || l.get('id') === 'webgl_' + layerId).forEach(l => map.removeLayer(l));

  const isHeavyDataset = (msg.fileSizeBytes && msg.fileSizeBytes > 15 * 1024 * 1024) || (msg.featureCount && msg.featureCount > 10000);
  if (isHeavyDataset) {
    const isPointHint = !!(msg.isPoint || (msg.name && msg.name.toLowerCase().includes('point')));
    const zIdx = msg.zIndex !== undefined ? msg.zIndex : (isPointHint ? 30 : 14);
    createFastHeavyVectorLayer(msg, layerId, layerName, baseColor, zIdx, layerStart);
    return;
  }

  const vSource = new ol.source.Vector({
    url: msg.url,
    format: new ol.format.GeoJSON()
  });

  const styleFn = createInitialVectorStyleFn(baseColor, isContour, msg.interval);

  class WebGLVectorLayer extends ol.layer.BaseVector {
    constructor(opt) {
      super(opt);
      this.webglStyle_ = opt.style || {
        'fill-color': opt.fillColor || 'rgba(16, 185, 129, 0.25)',
        'stroke-color': opt.strokeColor || baseColor,
        'stroke-width': opt.strokeWidth || 1.8,
        'circle-radius': 5,
        'circle-fill-color': opt.strokeColor || baseColor,
        'circle-stroke-color': '#ffffff',
        'circle-stroke-width': 1.5
      };
    }
    createRenderer() {
      return new ol.renderer.webgl.VectorLayer(this, {
        style: this.webglStyle_,
        disableHitDetection: false
      });
    }
  }

  const isHeavy = !!(
    msg.isHeavy ||
    (msg.fileSizeBytes && msg.fileSizeBytes > 1024 * 1024) ||
    (msg.featureCount && msg.featureCount > 300) ||
    msg.useGpu === true
  );

  const useWebGl = msg.renderMode === 'webgl';
  const useGpu = (msg.useGpu !== undefined) ? !!msg.useGpu : (isHeavy || true);

  const isPointLayer = !!(
    (msg.name && (
      msg.name.toLowerCase().includes('centroid') ||
      msg.name.toLowerCase().includes('point') ||
      msg.name.toLowerCase().includes('tree') ||
      msg.name.toLowerCase().includes('treetop') ||
      msg.name.toLowerCase().includes('node') ||
      msg.name.toLowerCase().includes('vertex')
    )) ||
    msg.isPoint === true
  );
  const isStreamLayer = !!(
    (msg.name && (msg.name.toLowerCase().includes('stream') || msg.name.toLowerCase().includes('drain') || msg.name.toLowerCase().includes('network'))) ||
    msg.isStream === true
  );
  const layerZIndex = msg.zIndex !== undefined ? msg.zIndex : (isPointLayer ? 30 : (isStreamLayer ? 25 : 12));

  let vLayer;
  if (useWebGl) {
    vLayer = new WebGLVectorLayer({
      source: vSource,
      style: {
        'fill-color': 'rgba(16, 185, 129, 0.25)',
        'stroke-color': baseColor,
        'stroke-width': 1.8,
        'circle-radius': 5,
        'circle-fill-color': baseColor,
        'circle-stroke-color': '#ffffff',
        'circle-stroke-width': 1.5
      },
      renderOrder: null,
      zIndex: layerZIndex
    });
    vLayer.set('gpuAccelerated', true);
    vLayer.set('renderMode', 'webgl');
  } else if (isPointLayer) {
    vLayer = new ol.layer.Vector({ source: vSource, style: styleFn, renderOrder: null, declutter: false, zIndex: layerZIndex });
    vLayer.set('gpuAccelerated', true);
    vLayer.set('renderMode', 'canvas');
  } else if (useGpu) {
    vLayer = new ol.layer.VectorImage({
      source: vSource,
      style: styleFn,
      imageRatio: isHeavy ? 1.0 : 1.1,
      renderOrder: null,
      declutter: false,
      zIndex: layerZIndex
    });
    vLayer.set('gpuAccelerated', true);
    vLayer.set('renderMode', 'gpu');
  } else {
    vLayer = new ol.layer.Vector({ source: vSource, style: styleFn, renderOrder: null, declutter: !isHeavy, zIndex: layerZIndex });
    vLayer.set('gpuAccelerated', false);
    vLayer.set('renderMode', 'canvas');
  }

  vLayer.set('id', layerId);
  vLayer.set('name', layerName);
  vLayer.set('type', 'Vector');
  vLayer.set('isContour', isContour);
  vLayer.set('baseColor', baseColor);
  vLayer._styleFn = styleFn;

  map.addLayer(vLayer);
  if (msg.bounds) applyBoundsFit();

  function applyBoundsFit() {
    if (msg.bounds) {
      const minX = Math.min(msg.bounds[0], msg.bounds[2]);
      const maxX = Math.max(msg.bounds[0], msg.bounds[2]);
      const minY = Math.min(msg.bounds[1], msg.bounds[3]);
      const maxY = Math.max(msg.bounds[1], msg.bounds[3]);
      if (Math.abs(minX) <= 180 && Math.abs(maxX) <= 180 && Math.abs(minY) <= 90 && Math.abs(maxY) <= 90) {
        const p1 = ol.proj.fromLonLat([minX, minY]);
        const p2 = ol.proj.fromLonLat([maxX, maxY]);
        mapView.fit([Math.min(p1[0], p2[0]), Math.min(p1[1], p2[1]), Math.max(p1[0], p2[0]), Math.max(p1[1], p2[1])], { padding: [50, 50, 50, 50], duration: 500 });
        return;
      }
    }
    const ext = vSource.getExtent();
    if (ext && !ol.extent.isEmpty(ext) && isFinite(ext[0])) {
      mapView.fit(ext, { padding: [50, 50, 50, 50], duration: 500 });
    }
  }

  if (msg.url) {
    vSource.once('featuresloaderror', function () {
      postToHost({
        action: 'layerBenchmark', id: layerId, name: layerName, pointsCount: 0,
        fileLoadMs: msg.fileLoadMs || 0,
        canvasRenderMs: Math.max(1, Math.round(performance.now() - layerStart)),
        totalMs: (msg.fileLoadMs || 0) + Math.max(1, Math.round(performance.now() - layerStart)),
        type: 'Vector', error: 'Vector load error'
      });
    });

    vSource.once('featuresloadend', function () {
      applyBoundsFit();
      const renderMs = Math.max(1, Math.round(performance.now() - layerStart));
      const feats = vSource.getFeatures();
      if (feats && feats.length > 0) {
        const firstGeom = feats[0].getGeometry();
        if (firstGeom && typeof firstGeom.getType === 'function' && firstGeom.getType().includes('Point') && vLayer.getZIndex() < 30) {
          vLayer.setZIndex(30);
        }
      }
      const attrKeys = new Set();
      if (feats && feats.length > 0) {
        for (let i = 0; i < Math.min(feats.length, 50); i++) {
          const props = feats[i].getProperties();
          Object.keys(props).forEach(k => { if (k !== 'geometry' && typeof props[k] !== 'function') attrKeys.add(k); });
        }
      }
      postToHost({ action: 'vectorAttributesLoaded', layerId, layerName, fields: Array.from(attrKeys) });
      postToHost({ action: 'layerBenchmark', id: layerId, name: layerName, pointsCount: feats.length, fileLoadMs: msg.fileLoadMs || 0, canvasRenderMs: renderMs, totalMs: (msg.fileLoadMs || 0) + renderMs, type: 'Vector' });

      let hasPointGeoms = isPointLayer;
      if (feats && feats.length > 0) {
        for (let i = 0; i < Math.min(feats.length, 20); i++) {
          const g = feats[i].getGeometry();
          if (g && typeof g.getType === 'function' && g.getType().includes('Point')) { hasPointGeoms = true; break; }
        }
      }

      const isContourDataset = isContour || (feats && feats.length > 0 && feats[0].get('ELEV') !== undefined);
      const isTooLargeForUiEarcut = (msg.fileSizeBytes && msg.fileSizeBytes > 25 * 1024 * 1024);
      if (window.GeoStudioWebGLVector && !isTooLargeForUiEarcut && feats.length > 500 && feats.length <= 20000 && msg.url && !hasPointGeoms && !isContourDataset) {
        fetch(msg.url).then(r => {
          const contentLen = Number(r.headers && r.headers.get ? r.headers.get('content-length') : 0);
          if (contentLen > 25 * 1024 * 1024) return null;
          return r.json();
        }).then(geoJson => {
          if (!geoJson) return;
          const uploaded = window.GeoStudioWebGLVector.upload(layerId, geoJson, baseColor);
          if (uploaded) {
            window.GeoStudioWebGLVector.setLayerVisibility(layerId, vLayer.getVisible());
            window.GeoStudioWebGLVector.setLayerOpacity(layerId, vLayer.getOpacity());
            if (typeof window.GeoStudioWebGLVector.createPaneLayer === 'function') {
              const glPaneLayer = window.GeoStudioWebGLVector.createPaneLayer(() => new Set([layerId]));
              glPaneLayer.set('id', 'webgl_' + layerId);
              glPaneLayer.set('name', layerName);
              glPaneLayer.set('type', 'Vector');
              glPaneLayer.setVisible(vLayer.getVisible());
              glPaneLayer.setOpacity(vLayer.getOpacity());
              glPaneLayer.setZIndex(vLayer.getZIndex() || 12);
              map.addLayer(glPaneLayer);
            }
            if (typeof window._lastLayerOrder !== 'undefined' && Array.isArray(window._lastLayerOrder) && typeof handleSetLayerOrder === 'function') {
              handleSetLayerOrder({ order: window._lastLayerOrder });
            }
            vLayer.setVisible(false);
            map.render();
          }
        }).catch(err => console.warn('[WebGL Vector Upload Error]', err));
      } else if (!vLayer.get('gpuAccelerated') && feats.length > 300) {
        map.removeLayer(vLayer);
        vLayer = new ol.layer.VectorImage({
          source: vSource, style: styleFn, imageRatio: feats.length > 1000 ? 1.0 : 1.1,
          renderOrder: null, declutter: false, zIndex: layerZIndex
        });
        vLayer.set('id', layerId); vLayer.set('name', layerName); vLayer.set('type', 'Vector');
        vLayer.set('isContour', isContour); vLayer.set('gpuAccelerated', true); vLayer.set('renderMode', 'gpu');
        vLayer._styleFn = styleFn;
        map.addLayer(vLayer);
      }
      map.render();
    });
  } else {
    applyBoundsFit();
    const renderMs = Math.max(1, Math.round(performance.now() - layerStart));
    postToHost({ action: 'layerBenchmark', id: layerId, name: layerName, pointsCount: vSource.getFeatures().length, fileLoadMs: msg.fileLoadMs || 0, canvasRenderMs: renderMs, totalMs: (msg.fileLoadMs || 0) + renderMs, type: 'Vector' });
    map.render();
  }
}

function handleToggleLayerGpu(msg) {
  if (!msg || !msg.id) return;
  const layerId = msg.id;
  const useGpu = !!msg.useGpu;
  const current = map.getLayers().getArray().find(l => l && l.get && (l.get('id') === layerId || l.get('id') === 'vector_' + layerId));
  if (!current) return;
  const src = current.getSource && current.getSource();
  if (!src) return;

  const style = current._styleFn || current.getStyle();
  const name = current.get('name'), isContour = current.get('isContour'), zIdx = current.getZIndex() || 14;
  map.removeLayer(current);

  const newLayer = useGpu
    ? new ol.layer.VectorImage({ source: src, style, imageRatio: 1.0, renderOrder: null, declutter: false, zIndex: zIdx })
    : new ol.layer.Vector({ source: src, style, renderOrder: null, declutter: true, zIndex: zIdx });
  newLayer.set('gpuAccelerated', useGpu);
  newLayer.set('renderMode', useGpu ? 'gpu' : 'canvas');
  newLayer.set('id', layerId); newLayer.set('name', name); newLayer.set('type', 'Vector'); newLayer.set('isContour', isContour);
  newLayer._styleFn = style;
  map.addLayer(newLayer);
  map.render();
}
