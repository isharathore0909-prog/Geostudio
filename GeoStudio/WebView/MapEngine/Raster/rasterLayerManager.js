// Raster Layer Manager (BigTIFF, GeoTIFF, Dynamic Viewport Streaming)
let activeRasterInfo = null;
let hiresRasterLayer = null;
let rasterDebounceTimer = null;

function requestHighResRasterWindow() {
  if (typeof isSwipeActive !== 'undefined' && isSwipeActive) return;
  if (!activeRasterInfo || !activeRasterInfo.filePath || !activeRasterInfo.bounds) return;

  // Never request or show hires raster if the layer is hidden
  if (activeRasterInfo.visible === false) {
    if (hiresRasterLayer) {
      hiresRasterLayer.setVisible(false);
      hiresRasterLayer.setSource(null);
    }
    return;
  }

  const currentZoom = mapView.getZoom();
  if (currentZoom < 12) {
    if (hiresRasterLayer) hiresRasterLayer.setVisible(false);
    return;
  }
  if (hiresRasterLayer && activeRasterInfo.visible !== false) {
    hiresRasterLayer.setVisible(true);
    if (activeRasterInfo && activeRasterInfo.opacity !== undefined) {
      hiresRasterLayer.setOpacity(activeRasterInfo.opacity);
    }
  }

  const mapSize = map.getSize() || [window.innerWidth, window.innerHeight];
  const mapExtent3857 = mapView.calculateExtent(mapSize);
  const rBounds = activeRasterInfo.bounds;
  const isGeo = activeRasterInfo.isGeographicBounds !== false;
  const viewExtent = isGeo
    ? ol.proj.transformExtent(mapExtent3857, 'EPSG:3857', 'EPSG:4326')
    : mapExtent3857;

  if (viewExtent[2] < rBounds[0] || viewExtent[0] > rBounds[2] ||
    viewExtent[3] < rBounds[1] || viewExtent[1] > rBounds[3]) {
    return;
  }

  const spanX = viewExtent[2] - viewExtent[0];
  const spanY = viewExtent[3] - viewExtent[1];
  const padFactor = currentZoom >= 16 ? 0.05 : 0.12;
  const padX = spanX * padFactor;
  const padY = spanY * padFactor;
  const reqMinLon = Math.max(rBounds[0], viewExtent[0] - padX);
  const reqMaxLon = Math.min(rBounds[2], viewExtent[2] + padX);
  const reqMinLat = Math.max(rBounds[1], viewExtent[1] - padY);
  const reqMaxLat = Math.min(rBounds[3], viewExtent[3] + padY);

  const dpr = window.devicePixelRatio || 1;
  const screenW = Math.round((mapSize[0] || window.innerWidth) * dpr);
  const screenH = Math.round((mapSize[1] || window.innerHeight) * dpr);

  postToHost({
    action: 'requestRasterWindow',
    layerId: activeRasterInfo.id,
    filePath: activeRasterInfo.filePath,
    bounds: [reqMinLon, reqMinLat, reqMaxLon, reqMaxLat],
    screenW: screenW,
    screenH: screenH,
    zoom: currentZoom,
    shaderMode: activeRasterInfo.shaderMode || null,
    palette: activeRasterInfo.palette || null
  });
}

function addRasterLayer(data) {
  if (!data || !data.bounds) return;

  const renderStart = performance.now();
  const imgUrl = data.imageUrl || data.imageUri;
  const initOpacity = (data.opacity !== undefined && data.opacity !== null) ? Number(data.opacity) : 1.0;
  const initVisible = (data.visible !== undefined && data.visible !== null) ? !!data.visible : true;

  activeRasterInfo = {
    id: data.id,
    name: data.name,
    filePath: data.filePath,
    bounds: data.bounds,
    width: data.width,
    height: data.height,
    hasOverview: !!imgUrl,
    renderStartTime: renderStart,
    fileLoadMs: data.fileLoadMs || 0,
    shaderMode: data.shaderMode || null,
    palette: data.palette || null,
    minElev: (data.minElev !== undefined && data.minElev !== null) ? Number(data.minElev) : null,
    maxElev: (data.maxElev !== undefined && data.maxElev !== null) ? Number(data.maxElev) : null,
    isElevation: !!data.isElevation,
    opacity: initOpacity,
    visible: initVisible
  };

  const initShaderMode = data.shaderMode || (data.isElevation ? 'atlas' : null);
  if ((data.isElevation || initShaderMode) && typeof updateShaderScaleWidget === 'function') {
    updateShaderScaleWidget(initShaderMode, data.palette, data.minElev, data.maxElev);
  } else if (typeof hideShaderScaleWidget === 'function') {
    hideShaderScaleWidget();
  }

  const minX = data.bounds[0];
  const minY = data.bounds[1];
  const maxX = data.bounds[2];
  const maxY = data.bounds[3];
  const isGeographicBounds =
    Math.abs(minX) <= 180 && Math.abs(maxX) <= 180 &&
    Math.abs(minY) <= 90 && Math.abs(maxY) <= 90;
  activeRasterInfo.isGeographicBounds = isGeographicBounds;

  let extent;
  if (isGeographicBounds) {
    const p1 = ol.proj.fromLonLat([minX, minY]);
    const p2 = ol.proj.fromLonLat([maxX, maxY]);
    extent = [
      Math.min(p1[0], p2[0]),
      Math.min(p1[1], p2[1]),
      Math.max(p1[0], p2[0]),
      Math.max(p1[1], p2[1])
    ];
  } else {
    extent = [
      Math.min(minX, maxX),
      Math.min(minY, maxY),
      Math.max(minX, maxX),
      Math.max(minY, maxY)
    ];
  }

  if (data.zoomTo !== false) {
    mapView.fit(extent, { padding: [50, 50, 50, 50], duration: 800 });
  }

  if (imgUrl) {
    const overviewSource = new ol.source.ImageStatic({
      url: imgUrl,
      imageExtent: extent,
      projection: 'EPSG:3857',
      interpolate: false
    });

    overviewSource.on('imageloadend', function () {
      if (activeRasterInfo && activeRasterInfo.renderStartTime) {
        const canvasMs = Math.max(1, Math.round(performance.now() - activeRasterInfo.renderStartTime));
        const fileMs = activeRasterInfo.fileLoadMs || 0;
        postToHost({
          action: 'layerBenchmark',
          id: data.id,
          name: data.name,
          fileLoadMs: fileMs,
          canvasRenderMs: canvasMs,
          totalMs: fileMs + canvasMs,
          type: 'Raster'
        });
        activeRasterInfo.renderStartTime = null;
      }
      map.render();
    });

    const overviewLayer = new ol.layer.Image({
      source: overviewSource,
      opacity: initOpacity,
      visible: initVisible,
      zIndex: 7
    });
    overviewLayer.set('id', 'raster_img_' + data.id);
    overviewLayer.set('name', data.name);
    overviewLayer.set('type', 'Raster');
    overviewLayer.setVisible(initVisible);
    map.addLayer(overviewLayer);
  }

  const overviewRef = map.getLayers().getArray().find(l => l.get('id') === 'raster_img_' + data.id);
  const hiresZ = overviewRef && typeof overviewRef.getZIndex() === 'number' ? overviewRef.getZIndex() + 1 : 8;

  if (!hiresRasterLayer) {
    hiresRasterLayer = new ol.layer.Image({
      zIndex: hiresZ,
      opacity: initOpacity,
      visible: initVisible
    });
    hiresRasterLayer.set('id', 'raster_hires_layer');
    hiresRasterLayer.set('name', 'High-Res Dynamic Viewport');
    hiresRasterLayer.set('type', 'Raster');
    hiresRasterLayer.set('ownerLayerId', data.id);
    hiresRasterLayer.setVisible(initVisible);
    map.addLayer(hiresRasterLayer);
  } else {
    hiresRasterLayer.set('ownerLayerId', data.id);
    hiresRasterLayer.setZIndex(hiresZ);
    hiresRasterLayer.setOpacity(initOpacity);
    hiresRasterLayer.setVisible(initVisible);
  }

  map.on('moveend', function () {
    clearTimeout(rasterDebounceTimer);
    rasterDebounceTimer = setTimeout(requestHighResRasterWindow, 80);
  });
}

function updateRasterLayerStyle(data) {
  if (!data || !data.id) return;
  const targetId = 'raster_img_' + data.id;
  const layer = map.getLayers().getArray().find(l => l.get('id') === targetId);
  if (!layer) return;

  const useInterpolate = data.interpolate === true;
  const newUrl = data.imageUrl || data.imageUri;
  if (newUrl) {
    const src = layer.getSource();
    const extent = src.getImageExtent();
    const newSource = new ol.source.ImageStatic({
      url: newUrl + '?t=' + performance.now(),
      imageExtent: extent,
      projection: 'EPSG:3857',
      interpolate: useInterpolate
    });
    newSource.on('imageloadend', function () {
      map.render();
    });
    layer.setSource(newSource);
  }

  if (data.opacity !== undefined) {
    layer.setOpacity(Number(data.opacity));
  }

  if (data.blendMode !== undefined || data.filter !== undefined) {
    updateRasterLayerRendering(data);
  }

  if (activeRasterInfo && activeRasterInfo.id === data.id) {
    activeRasterInfo.shaderMode = data.shaderMode;
    activeRasterInfo.palette = data.palette;
    if (data.minElev !== undefined && data.minElev !== null) activeRasterInfo.minElev = Number(data.minElev);
    if (data.maxElev !== undefined && data.maxElev !== null) activeRasterInfo.maxElev = Number(data.maxElev);
    if (data.isElevation !== undefined) {
      activeRasterInfo.isElevation = !!data.isElevation;
    }
    if (activeRasterInfo.visible !== false && typeof updateShaderScaleWidget === 'function') {
      updateShaderScaleWidget(activeRasterInfo.shaderMode, activeRasterInfo.palette, activeRasterInfo.minElev, activeRasterInfo.maxElev);
    }
    if (hiresRasterLayer && activeRasterInfo.visible !== false) {
      requestHighResRasterWindow();
    }
  }
}

function applyTerrainShader(shaderMode) {
  const mode = (shaderMode || 'atlas').toLowerCase();
  const filters = {
    'slope': 'hue-rotate(90deg) saturate(220%) contrast(140%)',
    'aspect': 'invert(25%) hue-rotate(180deg) saturate(200%)',
    'hypsometric': 'saturate(250%) contrast(120%)'
  };
  updateRasterLayerRendering({ filter: filters[mode] || '' });
}

// ── Layer Compositing, Filters & Blend Modes (QGIS Layer Rendering) ──
function updateRasterLayerRendering(data) {
  if (!data) return;
  const blendMap = { normal: 'source-over', multiply: 'multiply', screen: 'screen', overlay: 'overlay', darken: 'darken', lighten: 'lighten', colordodge: 'color-dodge', colorburn: 'color-burn', hardlight: 'hard-light', softlight: 'soft-light', difference: 'difference', exclusion: 'exclusion' };
  let blendMode = null;
  if (data.blendMode) {
    const k = data.blendMode.toLowerCase().replace(/\s+/g, '');
    blendMode = blendMap[k] || 'source-over';
  }
  const hasFilter = data.filter !== undefined;
  const filterVal = (data.filter && data.filter !== 'none') ? data.filter : '';

  const targetId = data.layerId || data.id;
  const allLayers = map.getLayers().getArray();
  const targets = targetId
    ? allLayers.filter(l => {
        const lid = l.get('id') || '';
        return lid === 'raster_img_' + targetId || (lid === 'raster_hires_layer' && activeRasterInfo && activeRasterInfo.id === targetId);
      })
    : allLayers.filter(l => {
        const lid = l.get('id') || '';
        return lid.startsWith('raster_img_') || lid === 'raster_hires_layer';
      });

  targets.forEach(l => {
    if (blendMode !== null) l._rasterBlendMode = blendMode;
    if (hasFilter) l._rasterFilter = filterVal;

    if (l._preRenderFn) l.un('prerender', l._preRenderFn);
    if (l._postRenderFn) l.un('postrender', l._postRenderFn);

    const b = l._rasterBlendMode || 'source-over';
    const f = l._rasterFilter || '';
    if (b !== 'source-over' || f) {
      l._preRenderFn = function (event) {
        const ctx = event.context;
        if (!ctx) return;
        ctx.save();
        if (b !== 'source-over') ctx.globalCompositeOperation = b;
        if (f) {
          try { ctx.filter = f; } catch (e) {}
        }
      };
      l._postRenderFn = function (event) {
        const ctx = event.context;
        if (ctx) ctx.restore();
      };
      l.on('prerender', l._preRenderFn);
      l.on('postrender', l._postRenderFn);
    }
  });

  map.render();
}

function applyLayerBlendMode(modeName) {
  updateRasterLayerRendering({ blendMode: modeName });
}
