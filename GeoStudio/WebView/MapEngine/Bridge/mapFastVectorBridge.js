// IPC Bridge Loader for Fast Heavy Vector Datasets (> 15 MB or > 10,000 features)
function createFastHeavyVectorLayer(msg, layerId, layerName, baseColor, layerZIndex, layerStart) {
  const initVis = msg.visible !== undefined ? !!msg.visible : true;
  const initOpac = msg.opacity !== undefined ? parseFloat(msg.opacity) : 1.0;

  const state = {
    originX: 0,
    originY: 0,
    ptBuf: null,
    ptFeatIdx: null,
    ptBatches: [],
    rawLines: [],
    lineBatches: [],
    rawPolys: [],
    polyBatches: [],
    rawFeatsRef: []
  };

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
    render: (frameState) => renderFastVectorLayer(ctx, canvas, frameState, fastLayer, state, baseColor)
  });

  fastLayer.set('id', layerId);
  fastLayer.set('name', layerName);
  fastLayer.set('type', 'Vector');
  fastLayer.set('isContour', !!msg.isContour);
  fastLayer.set('baseColor', baseColor);
  fastLayer.set('gpuAccelerated', true);
  fastLayer.set('renderMode', 'fast-canvas');
  fastLayer._applyFastStyle = (styleMsg) => applyFastVectorStyle(fastLayer, state, styleMsg);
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

  if (!msg.url) return;

  fetch(msg.url).then(r => r.json()).then(geoJson => {
    const feats = (geoJson && geoJson.features) ? geoJson.features : [];
    const featureTotal = feats.length;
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

    for (let i = 0; i < featureTotal; i++) {
      const c = extractFirstCoord(feats[i] && feats[i].geometry);
      if (c) {
        if (c[0] === 0 && c[1] === 0) continue;
        if (Math.abs(c[0]) > 180 || Math.abs(c[1]) > 180) {
          if (Math.abs(c[0]) <= 20037508.35 && Math.abs(c[1]) <= 20037508.35) {
            isMercatorInput = true;
            state.originX = c[0];
            state.originY = c[1];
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
            state.originX = p[0];
            state.originY = p[1];
            break;
          }
        }
      }
    }
    fastLayer.set('swapLatLon', swapLatLon);
    fastLayer.set('isMercatorInput', isMercatorInput);

    const pts = [], ptsFeat = [], lines = [], polys = [];
    let dataMinX = Infinity, dataMinY = Infinity, dataMaxX = -Infinity, dataMaxY = -Infinity;
    const trackXY = (x, y) => {
      if (x < dataMinX) dataMinX = x;
      if (x > dataMaxX) dataMaxX = x;
      if (y < dataMinY) dataMinY = y;
      if (y > dataMaxY) dataMaxY = y;
    };
    const originFarFromZero = (Math.abs(state.originX) > 500000 || Math.abs(state.originY) > 500000);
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

    const pushRing = (ring, fIdx) => {
      if (!ring || ring.length < 2) return;
      const step = ring.length > 600 ? Math.ceil(ring.length / 600) : 1;
      let coords = [];
      let lMinX = Infinity, lMinY = Infinity, lMaxX = -Infinity, lMaxY = -Infinity;
      const flushLine = () => {
        if (coords.length >= 4) {
          trackXY(lMinX, lMinY);
          trackXY(lMaxX, lMaxY);
          lines.push({ coords: new Float32Array(coords), minX: lMinX, minY: lMinY, maxX: lMaxX, maxY: lMaxY, fIdx });
        }
        coords = [];
        lMinX = Infinity; lMinY = Infinity; lMaxX = -Infinity; lMaxY = -Infinity;
      };
      for (let k = 0; k < ring.length; k += step) {
        const pt = toMercator(ring[k]);
        if (!pt) { flushLine(); continue; }
        const x = pt[0] - state.originX;
        const y = pt[1] - state.originY;
        coords.push(x, y);
        if (x < lMinX) lMinX = x;
        if (x > lMaxX) lMaxX = x;
        if (y < lMinY) lMinY = y;
        if (y > lMaxY) lMaxY = y;
      }
      if (step > 1 && (ring.length - 1) % step !== 0) {
        const last = toMercator(ring[ring.length - 1]);
        if (last) {
          const x = last[0] - state.originX;
          const y = last[1] - state.originY;
          coords.push(x, y);
          if (x < lMinX) lMinX = x;
          if (x > lMaxX) lMaxX = x;
          if (y < lMinY) lMinY = y;
          if (y > lMaxY) lMaxY = y;
        }
      }
      flushLine();
    };

    const pushPolyRing = (ring, fillColor, fIdx) => {
      if (!ring || ring.length < 3) return;
      const step = ring.length > 600 ? Math.ceil(ring.length / 600) : 1;
      const coords = [];
      let pMinX = Infinity, pMinY = Infinity, pMaxX = -Infinity, pMaxY = -Infinity;
      for (let k = 0; k < ring.length; k += step) {
        const pt = toMercator(ring[k]);
        if (!pt) continue;
        const x = pt[0] - state.originX;
        const y = pt[1] - state.originY;
        coords.push(x, y);
        if (x < pMinX) pMinX = x;
        if (x > pMaxX) pMaxX = x;
        if (y < pMinY) pMinY = y;
        if (y > pMaxY) pMaxY = y;
      }
      if (coords.length >= 6) {
        trackXY(pMinX, pMinY);
        trackXY(pMaxX, pMaxY);
        polys.push({ coords: new Float32Array(coords), minX: pMinX, minY: pMinY, maxX: pMaxX, maxY: pMaxY, color: fillColor, fIdx });
      }
    };

    const processGeometry = (g, polyColor, fIdx) => {
      if (!g) return;
      if (g.type === 'GeometryCollection' && Array.isArray(g.geometries)) {
        for (let j = 0; j < g.geometries.length; j++) processGeometry(g.geometries[j], polyColor, fIdx);
        return;
      }
      if (!g.coordinates) return;
      if (g.type === 'Point') {
        const p = toMercator(g.coordinates);
        if (p) {
          const x = p[0] - state.originX, y = p[1] - state.originY;
          pts.push(x, y);
          ptsFeat.push(fIdx);
          trackXY(x, y);
        }
      } else if (g.type === 'MultiPoint') {
        for (let m = 0; m < g.coordinates.length; m++) {
          const p = toMercator(g.coordinates[m]);
          if (p) {
            const x = p[0] - state.originX, y = p[1] - state.originY;
            pts.push(x, y);
            ptsFeat.push(fIdx);
            trackXY(x, y);
          }
        }
      } else if (g.type === 'LineString') {
        pushRing(g.coordinates, fIdx);
      } else if (g.type === 'MultiLineString') {
        for (let m = 0; m < g.coordinates.length; m++) pushRing(g.coordinates[m], fIdx);
      } else if (g.type === 'Polygon') {
        if (g.coordinates[0]) pushPolyRing(g.coordinates[0], polyColor, fIdx);
      } else if (g.type === 'MultiPolygon') {
        for (let m = 0; m < g.coordinates.length; m++) {
          if (g.coordinates[m] && g.coordinates[m][0]) pushPolyRing(g.coordinates[m][0], polyColor, fIdx);
        }
      }
    };

    for (let i = 0; i < featureTotal; i++) {
      const feat = feats[i];
      if (!feat || !feat.geometry) continue;
      const props = feat.properties || {};
      processGeometry(feat.geometry, props.fillColor || props.color || baseColor, i);
    }

    state.rawFeatsRef = feats;
    state.rawPolys = polys;
    state.rawLines = lines;
    if (pts.length > 0) { state.ptBuf = new Float32Array(pts); state.ptFeatIdx = new Int32Array(ptsFeat); }
    buildDefaultFastBatches(state);
    const pendingStyle = fastLayer.get('_pendingStyleMsg');
    if (pendingStyle) applyFastVectorStyle(fastLayer, state, pendingStyle);

    if (!didFitBounds && Number.isFinite(dataMinX) && Number.isFinite(dataMaxX) && dataMaxX > dataMinX && dataMaxY > dataMinY) {
      mapView.fit([dataMinX + state.originX, dataMinY + state.originY, dataMaxX + state.originX, dataMaxY + state.originY], { padding: [50, 50, 50, 50], duration: 500 });
    }
    if (polys.length === 0 && lines.length === 0 && pts.length === 0) {
      postToHost({ action: 'statusMessage', message: `Warning: No drawable geometries found in ${layerName} (${featureTotal} features)` });
    }

    const renderMs = Math.max(1, Math.round(performance.now() - layerStart));
    postToHost({ action: 'layerBenchmark', id: layerId, name: layerName, pointsCount: featureTotal, fileLoadMs: msg.fileLoadMs || 0, canvasRenderMs: renderMs, totalMs: (msg.fileLoadMs || 0) + renderMs, type: 'Vector' });
    map.render();
  }).catch(err => console.warn('[Fast Heavy Vector Error]', err));
}
