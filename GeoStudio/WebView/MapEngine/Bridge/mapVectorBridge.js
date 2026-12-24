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

      // 0. Draw Filled Polygons batched by color with viewport + sub-pixel culling
      if (polyBatches.length > 0) {
        const fillAlpha = (isCustomStyled && typeof customFillOpacity === 'number') ? customFillOpacity : 0.45;
        const minSpanPx = 0.4 * dpr;
        const minVertStepPx = 0.5 * dpr;
        ctx.strokeStyle = activeStrokeColor;
        ctx.lineWidth = Math.max(0.8, activeStrokeWidth * 0.75 * dpr);
        for (let bIdx = 0; bIdx < polyBatches.length; bIdx++) {
          const batch = polyBatches[bIdx];
          const items = batch.items;
          ctx.fillStyle = (isCustomStyled && customFillColor) ? customFillColor : batch.color;
          const CHUNK = 200;
          for (let start = 0; start < items.length; start += CHUNK) {
            const end = Math.min(items.length, start + CHUNK);
            ctx.beginPath();
            let hasPath = false;
            for (let pIdx = start; pIdx < end; pIdx++) {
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
                if (Math.abs(px - lastPx) + Math.abs(py - lastPy) < minVertStepPx && k + 2 < c.length) continue;
                ctx.lineTo(px, py);
                lastPx = px;
                lastPy = py;
              }
              ctx.closePath();
              hasPath = true;
            }
            if (hasPath) {
              ctx.globalAlpha = layerOpacity * fillAlpha;
              ctx.fill();
              ctx.globalAlpha = layerOpacity * 0.9;
              ctx.stroke();
            }
          }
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

  let didFitBounds = false;
  let swapLatLon = false;
  let isMercatorInput = false;
  if (msg.bounds) {
    let minX = Math.min(msg.bounds[0], msg.bounds[2]);
    let maxX = Math.max(msg.bounds[0], msg.bounds[2]);
    let minY = Math.min(msg.bounds[1], msg.bounds[3]);
    let maxY = Math.max(msg.bounds[1], msg.bounds[3]);
    if ((Math.abs(minY) > 90 && Math.abs(maxY) <= 180 && Math.abs(minX) <= 90 && Math.abs(maxX) <= 90) ||
        (minY > 65 && maxY <= 98 && minX >= 6 && maxX <= 38)) {
      swapLatLon = true;
      const tMinX = minX, tMaxX = maxX;
      minX = minY; maxX = maxY; minY = tMinX; maxY = tMaxX;
    }
    if (Math.abs(minX) <= 180 && Math.abs(maxX) <= 180 && Math.abs(minY) <= 90 && Math.abs(maxY) <= 90) {
      const p1 = ol.proj.fromLonLat([minX, Math.max(-85.05, Math.min(85.05, minY))]);
      const p2 = ol.proj.fromLonLat([maxX, Math.max(-85.05, Math.min(85.05, maxY))]);
      mapView.fit([Math.min(p1[0], p2[0]), Math.min(p1[1], p2[1]), Math.max(p1[0], p2[0]), Math.max(p1[1], p2[1])], { padding: [50, 50, 50, 50], duration: 500 });
      didFitBounds = true;
    }
  }

  if (msg.url) {
    fetch(msg.url).then(r => r.json()).then(geoJson => {
      const feats = (geoJson && geoJson.features) ? geoJson.features : [];
      featureTotal = feats.length;
      if (featureTotal === 0) return;
      fastLayer.set('rawGeoJsonFeatures', feats);

      const extractFirstCoord = (g) => {
        if (!g) return null;
        if (g.type === 'GeometryCollection' && Array.isArray(g.geometries)) {
          for (let i = 0; i < g.geometries.length; i++) {
            const c = extractFirstCoord(g.geometries[i]);
            if (c) return c;
          }
          return null;
        }
        const coords = g.coordinates;
        if (!coords) return null;
        let c = null;
        if (g.type === 'Point') c = coords;
        else if (g.type === 'MultiPoint' || g.type === 'LineString') c = coords[0];
        else if (g.type === 'MultiLineString' || g.type === 'Polygon') c = coords[0] && coords[0][0];
        else if (g.type === 'MultiPolygon') c = coords[0] && coords[0][0] && coords[0][0][0];
        return (c && Number.isFinite(c[0]) && Number.isFinite(c[1])) ? c : null;
      };

      // Compute origin from first valid coordinate (and detect swapped [lat, lon] or Mercator meters)
      for (let i = 0; i < featureTotal; i++) {
        const c = extractFirstCoord(feats[i] && feats[i].geometry);
        if (c) {
          if (c[0] === 0 && c[1] === 0) continue;
          if (Math.abs(c[0]) > 180 || Math.abs(c[1]) > 180) {
            if (Math.abs(c[0]) <= 20037508.35 && Math.abs(c[1]) <= 20037508.35) {
              isMercatorInput = true;
              originX = c[0];
              originY = c[1];
              break;
            }
            continue;
          }
          if (!swapLatLon && ((Math.abs(c[1]) > 90 && Math.abs(c[1]) <= 180 && Math.abs(c[0]) <= 90) ||
                              (c[1] > 65 && c[1] <= 98 && c[0] >= 6 && c[0] <= 38))) {
            swapLatLon = true;
          }
          const lon = swapLatLon ? c[1] : c[0];
          const lat = swapLatLon ? c[0] : c[1];
          if (Math.abs(lon) <= 180 && Math.abs(lat) <= 85.06) {
            const p = ol.proj.fromLonLat([lon, lat]);
            if (p && Number.isFinite(p[0]) && Number.isFinite(p[1])) {
              originX = p[0];
              originY = p[1];
              break;
            }
          }
        }
      }
      fastLayer.set('swapLatLon', swapLatLon);
      fastLayer.set('isMercatorInput', isMercatorInput);

      const pts = [];
      const segs = [];
      const polys = [];
      let dataMinX = Infinity, dataMinY = Infinity, dataMaxX = -Infinity, dataMaxY = -Infinity;
      const trackXY = (x, y) => {
        if (x < dataMinX) dataMinX = x;
        if (x > dataMaxX) dataMaxX = x;
        if (y < dataMinY) dataMinY = y;
        if (y > dataMaxY) dataMaxY = y;
      };
      const originFarFromZero = (Math.abs(originX) > 500000 || Math.abs(originY) > 500000);
      const toMercator = (c) => {
        if (!c || !Number.isFinite(c[0]) || !Number.isFinite(c[1])) return null;
        if (originFarFromZero && c[0] === 0 && c[1] === 0) return null;
        if (isMercatorInput) {
          return (Math.abs(c[0]) <= 20037508.35 && Math.abs(c[1]) <= 20037508.35) ? [c[0], c[1]] : null;
        }
        const lon = swapLatLon ? c[1] : c[0];
        const lat = swapLatLon ? c[0] : c[1];
        if (Math.abs(lon) > 180 || Math.abs(lat) > 85.06) return null;
        const p = ol.proj.fromLonLat([lon, lat]);
        return (p && Number.isFinite(p[0]) && Number.isFinite(p[1])) ? p : null;
      };

      const pushRing = (ring) => {
        if (!ring || ring.length < 2) return;
        const step = ring.length > 400 ? Math.ceil(ring.length / 400) : 1;
        let prev = toMercator(ring[0]);
        for (let k = step; k < ring.length; k += step) {
          const cur = toMercator(ring[k]);
          if (prev && cur) {
            const x1 = prev[0] - originX, y1 = prev[1] - originY;
            const x2 = cur[0] - originX, y2 = cur[1] - originY;
            segs.push(x1, y1, x2, y2);
            trackXY(x1, y1);
            trackXY(x2, y2);
          }
          if (cur) prev = cur;
        }
        if (step > 1 && (ring.length - 1) % step !== 0) {
          const last = toMercator(ring[ring.length - 1]);
          if (prev && last) {
            segs.push(prev[0] - originX, prev[1] - originY, last[0] - originX, last[1] - originY);
          }
        }
      };

      const pushPolyRing = (ring, fillColor) => {
        if (!ring || ring.length < 3) return;
        const step = ring.length > 600 ? Math.ceil(ring.length / 600) : 1;
        const coords = [];
        let pMinX = Infinity, pMinY = Infinity, pMaxX = -Infinity, pMaxY = -Infinity;
        for (let k = 0; k < ring.length; k += step) {
          const pt = toMercator(ring[k]);
          if (!pt) continue;
          const x = pt[0] - originX;
          const y = pt[1] - originY;
          coords.push(x, y);
          if (x < pMinX) pMinX = x;
          if (x > pMaxX) pMaxX = x;
          if (y < pMinY) pMinY = y;
          if (y > pMaxY) pMaxY = y;
        }
        if (coords.length >= 6) {
          trackXY(pMinX, pMinY);
          trackXY(pMaxX, pMaxY);
          polys.push({ coords: new Float32Array(coords), minX: pMinX, minY: pMinY, maxX: pMaxX, maxY: pMaxY, color: fillColor });
        }
      };

      const processGeometry = (g, polyColor) => {
        if (!g) return;
        if (g.type === 'GeometryCollection' && Array.isArray(g.geometries)) {
          for (let j = 0; j < g.geometries.length; j++) processGeometry(g.geometries[j], polyColor);
          return;
        }
        if (!g.coordinates) return;
        if (g.type === 'Point') {
          const p = toMercator(g.coordinates);
          if (p) {
            const x = p[0] - originX, y = p[1] - originY;
            pts.push(x, y);
            trackXY(x, y);
          }
        } else if (g.type === 'MultiPoint') {
          for (let m = 0; m < g.coordinates.length; m++) {
            const p = toMercator(g.coordinates[m]);
            if (p) {
              const x = p[0] - originX, y = p[1] - originY;
              pts.push(x, y);
              trackXY(x, y);
            }
          }
        } else if (g.type === 'LineString') {
          pushRing(g.coordinates);
        } else if (g.type === 'MultiLineString') {
          for (let m = 0; m < g.coordinates.length; m++) pushRing(g.coordinates[m]);
        } else if (g.type === 'Polygon') {
          if (g.coordinates[0]) pushPolyRing(g.coordinates[0], polyColor);
        } else if (g.type === 'MultiPolygon') {
          for (let m = 0; m < g.coordinates.length; m++) {
            if (g.coordinates[m] && g.coordinates[m][0]) pushPolyRing(g.coordinates[m][0], polyColor);
          }
        }
      };

      for (let i = 0; i < featureTotal; i++) {
        const feat = feats[i];
        if (!feat || !feat.geometry) continue;
        const props = feat.properties || {};
        const polyColor = props.fillColor || props.color || baseColor;
        processGeometry(feat.geometry, polyColor);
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

      if (!didFitBounds && Number.isFinite(dataMinX) && Number.isFinite(dataMaxX) && dataMaxX > dataMinX && dataMaxY > dataMinY) {
        mapView.fit([dataMinX + originX, dataMinY + originY, dataMaxX + originX, dataMaxY + originY], { padding: [50, 50, 50, 50], duration: 500 });
      }
      if (polys.length === 0 && segs.length === 0 && pts.length === 0) {
        postToHost({ action: 'statusMessage', message: `Warning: No drawable geometries found in ${layerName} (${featureTotal} features)` });
      }

      const renderMs = Math.max(1, Math.round(performance.now() - layerStart));
      postToHost({ action: 'layerBenchmark', id: layerId, name: layerName, pointsCount: featureTotal, fileLoadMs: msg.fileLoadMs || 0, canvasRenderMs: renderMs, totalMs: (msg.fileLoadMs || 0) + renderMs, type: 'Vector' });
      map.render();
    }).catch(err => console.warn('[Fast Heavy Vector Error]', err));
  }
}

window.geoStudioRawFeatureToOlFeature = function (rawFeat, layer, viewProj) {
  if (!rawFeat || !rawFeat.geometry) return null;
  const swapLatLon = !!(layer && layer.get && layer.get('swapLatLon'));
  const isMercatorInput = !!(layer && layer.get && layer.get('isMercatorInput'));
  const proj = viewProj || (typeof mapView !== 'undefined' ? mapView.getProjection() : 'EPSG:3857');
  const fmt = new ol.format.GeoJSON();

  let featToRead = rawFeat;
  if (swapLatLon && !isMercatorInput) {
    const swapCoords = (coords) => {
      if (!Array.isArray(coords)) return coords;
      if (typeof coords[0] === 'number' && typeof coords[1] === 'number') {
        return coords.length > 2 ? [coords[1], coords[0], coords[2]] : [coords[1], coords[0]];
      }
      return coords.map(swapCoords);
    };
    const swapGeom = (g) => {
      if (!g) return g;
      if (g.type === 'GeometryCollection' && Array.isArray(g.geometries)) {
        return Object.assign({}, g, { geometries: g.geometries.map(swapGeom) });
      }
      return Object.assign({}, g, { coordinates: swapCoords(g.coordinates) });
    };
    featToRead = Object.assign({}, rawFeat, { geometry: swapGeom(rawFeat.geometry) });
  }

  try {
    return fmt.readFeature(featToRead, {
      dataProjection: isMercatorInput ? proj : 'EPSG:4326',
      featureProjection: proj
    });
  } catch (e) {
    return null;
  }
};

window.geoStudioRawGeomIntersectsExtent = function (rawGeom, targetExtent, layer) {
  if (!rawGeom || !targetExtent) return false;
  const swapLatLon = !!(layer && layer.get && layer.get('swapLatLon'));
  const isMercatorInput = !!(layer && layer.get && layer.get('isMercatorInput'));
  let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;

  const visit = (coords) => {
    if (!Array.isArray(coords)) return;
    if (typeof coords[0] === 'number' && typeof coords[1] === 'number') {
      let x = coords[0], y = coords[1];
      if (!isMercatorInput) {
        const lon = swapLatLon ? y : x;
        const lat = swapLatLon ? x : y;
        if (Math.abs(lon) > 180 || Math.abs(lat) > 85.06) return;
        const p = ol.proj.fromLonLat([lon, lat]);
        x = p[0]; y = p[1];
      }
      if (x < minX) minX = x;
      if (x > maxX) maxX = x;
      if (y < minY) minY = y;
      if (y > maxY) maxY = y;
      return;
    }
    for (let i = 0; i < coords.length; i++) visit(coords[i]);
  };

  const visitGeom = (g) => {
    if (!g) return;
    if (g.type === 'GeometryCollection' && Array.isArray(g.geometries)) {
      for (let i = 0; i < g.geometries.length; i++) visitGeom(g.geometries[i]);
    } else if (g.coordinates) {
      visit(g.coordinates);
    }
  };

  visitGeom(rawGeom);
  if (!Number.isFinite(minX)) return false;
  return (targetExtent[0] <= maxX && targetExtent[2] >= minX &&
          targetExtent[1] <= maxY && targetExtent[3] >= minY);
};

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
