// IPC Bridge Handlers for General Layer Management & Point Cloud Loading
function handleLoadPointCloud(msg) {
  const pcStart = performance.now();
  activePointCloudId = msg.id || 'pointcloud_layer';
  if (typeof pointCloudOlLayer !== 'undefined' && pointCloudOlLayer) {
    pointCloudOlLayer.set('id', activePointCloudId);
    if (typeof map !== 'undefined' && map && !map.getLayers().getArray().includes(pointCloudOlLayer)) {
      map.addLayer(pointCloudOlLayer);
    }
  }
  isPointCloudVisible = true;
  pcCanvas.style.opacity = '1.0';
  if (msg.colorMode) lidarColorMode = msg.colorMode;
  if (msg.pointSize) userPointSize = parseFloat(msg.pointSize) || 4.5;
  if (msg.batch) {
    pointCloudBatch = msg.batch;
    const keys = ['r', 'g', 'b', 'c', 'i', 'rn', 'nr', 'sa', 'ps', 'fl', 'nir', 't'];
    for (let k = 0; k < keys.length; k++) {
      const key = keys[k];
      if (pointCloudBatch[key]) pointCloudBatch[key] = decodeBuffer(pointCloudBatch[key]);
    }
    window.initialLidarBatch = pointCloudBatch;
    pointCloudData = [];
  }
  else if (msg.points) { pointCloudData = msg.points; pointCloudBatch = null; }
  if (msg.minZ !== undefined && msg.maxZ !== undefined) { pcMinZ = msg.minZ; pcMaxZ = msg.maxZ; }

  if (msg.bounds) {
    const minX = Math.min(msg.bounds[0], msg.bounds[2]), maxX = Math.max(msg.bounds[0], msg.bounds[2]);
    const minY = Math.min(msg.bounds[1], msg.bounds[3]), maxY = Math.max(msg.bounds[1], msg.bounds[3]);
    if (Math.abs(minX) <= 180 && Math.abs(maxX) <= 180 && Math.abs(minY) <= 90 && Math.abs(maxY) <= 90) {
      const p1 = ol.proj.fromLonLat([minX, minY]), p2 = ol.proj.fromLonLat([maxX, maxY]);
      mapView.fit([Math.min(p1[0], p2[0]), Math.min(p1[1], p2[1]), Math.max(p1[0], p2[0]), Math.max(p1[1], p2[1])], { padding: [50, 50, 50, 50], duration: 400 });
    } else {
      mapView.fit([minX, minY, maxX, maxY], { padding: [50, 50, 50, 50], duration: 400 });
    }
  } else if (msg.center) {
    const isDeg = Math.abs(msg.center.x) <= 180 && Math.abs(msg.center.y) <= 90;
    mapView.animate({ center: isDeg ? ol.proj.fromLonLat([msg.center.x, msg.center.y]) : [msg.center.x, msg.center.y], zoom: 17, duration: 400 });
  }

  renderPointCloud();
  if (typeof map !== 'undefined' && map) map.render();
  setTimeout(renderPointCloud, 100);
  setTimeout(renderPointCloud, 450);
  const pcCanvasMs = Math.max(1, Math.round(performance.now() - pcStart));
  const pcFileMs = msg.fileLoadMs || 0;
  const totalPoints = msg.totalPoints || (pointCloudBatch ? pointCloudBatch.count : (pointCloudData ? pointCloudData.length : 0));
  postToHost({
    action: 'layerBenchmark', id: msg.id || 'pointcloud_layer', name: msg.name || 'ASPRS Point Cloud',
    fileLoadMs: pcFileMs, canvasRenderMs: pcCanvasMs, totalMs: pcFileMs + pcCanvasMs, pointsCount: totalPoints, type: 'PointCloud'
  });
}

function handleClearAllLayers() {
  pointCloudBatch = null; pointCloudData = []; activePointCloudId = null;
  clearTimeout(pointCloudDebounceTimer);
  pcCtx.clearRect(0, 0, pcCanvas.width, pcCanvas.height);
  activeRasterInfo = null;
  clearTimeout(rasterDebounceTimer);
  if (hiresRasterLayer) { hiresRasterLayer.setVisible(false); hiresRasterLayer.setSource(null); }
  rasterSource.clear();
  if (window.GeoStudioWebGLVector && typeof window.GeoStudioWebGLVector.clearAll === 'function') {
    window.GeoStudioWebGLVector.clearAll();
  }
  const keepLayers = new Set([
    typeof cartoLayer !== 'undefined' ? cartoLayer : null,
    typeof satelliteLayer !== 'undefined' ? satelliteLayer : null,
    typeof rasterLayer !== 'undefined' ? rasterLayer : null,
    typeof hiresRasterLayer !== 'undefined' ? hiresRasterLayer : null,
    typeof vectorLayer !== 'undefined' ? vectorLayer : null,
    typeof measureLayer !== 'undefined' ? measureLayer : null,
    typeof pointCloudOlLayer !== 'undefined' ? pointCloudOlLayer : null
  ].filter(Boolean));
  map.getLayers().getArray().slice().forEach(l => {
    if (!keepLayers.has(l)) map.removeLayer(l);
  });
  vectorSource.clear();
  measureSource.clear();
  document.querySelectorAll('.ol-tooltip-static').forEach(el => el.remove());
  if (typeof hideShaderScaleWidget === 'function') hideShaderScaleWidget();
  const lWidget = document.getElementById('lidarLegendWidget');
  if (lWidget) lWidget.style.display = 'none';
  if (typeof clearProfileLine === 'function') clearProfileLine();
  map.render();
}

function handleRemoveLayer(msg) {
  if (msg.id === activePointCloudId || msg.type === 'PointCloud') {
    pointCloudBatch = null; pointCloudData = []; activePointCloudId = null;
    window.initialLidarBatch = null;
    clearTimeout(pointCloudDebounceTimer);
    pcCtx.clearRect(0, 0, pcCanvas.width, pcCanvas.height);
    if (typeof pointCloudOlLayer !== 'undefined' && pointCloudOlLayer) {
      pointCloudOlLayer.set('id', 'pointcloud_layer');
    }
    const lWidget = document.getElementById('lidarLegendWidget');
    if (lWidget) lWidget.style.display = 'none';
  }
  const isPcLayer = l => typeof pointCloudOlLayer !== 'undefined' && l === pointCloudOlLayer;
  map.getLayers().getArray().filter(l => !isPcLayer(l) && (l.get('id') === 'raster_img_' + msg.id || l.get('id') === msg.id)).forEach(l => map.removeLayer(l));
  if (activeRasterInfo && (activeRasterInfo.id === msg.id || msg.type === 'Raster')) {
    activeRasterInfo = null;
    clearTimeout(rasterDebounceTimer);
    if (hiresRasterLayer) { hiresRasterLayer.setVisible(false); hiresRasterLayer.setSource(null); }
    rasterSource.clear();
    if (typeof hideShaderScaleWidget === 'function') hideShaderScaleWidget();
  }
  if (msg.id === 'vector_active' || msg.type === 'Vector') {
    vectorSource.clear();
    map.getLayers().getArray().filter(l => l.get('id') === msg.id || l.get('id') === 'vector_' + msg.id || l.get('id') === 'labels_' + msg.id).forEach(l => map.removeLayer(l));
  }
  if (window.GeoStudioWebGLVector) window.GeoStudioWebGLVector.removeLayer(msg.id);
  map.getLayers().getArray().filter(l => !isPcLayer(l) && l.get('id') === msg.id).forEach(l => map.removeLayer(l));
  map.render();
}

function handleToggleLayer(msg) {
  const isVis = !!msg.visible;
  if (msg.id === 'osm_basemap' || msg.type === 'Basemap') {
    if (typeof cartoLayer !== 'undefined' && cartoLayer) cartoLayer.setVisible(isVis);
    if (typeof satelliteLayer !== 'undefined' && satelliteLayer) satelliteLayer.setVisible(isVis);
  } else if (msg.id === activePointCloudId || msg.type === 'PointCloud' || (msg.id && msg.id.startsWith('pc_'))) {
    isPointCloudVisible = isVis;
    const lWidget = document.getElementById('lidarLegendWidget');
    if (!isPointCloudVisible) {
      pcCtx.clearRect(0, 0, pcCanvas.width, pcCanvas.height);
      if (lWidget) lWidget.style.display = 'none';
    } else {
      renderPointCloud();
      if (typeof updateLidarLegendWidget === 'function') {
        updateLidarLegendWidget(lidarColorMode);
      }
    }
  } else if (msg.id === 'vector_active' || msg.type === 'Vector') {
    if (msg.id === 'vector_active' && typeof vectorLayer !== 'undefined' && vectorLayer) {
      vectorLayer.setVisible(isVis);
    }
    map.getLayers().getArray().filter(l => l.get('id') === msg.id || l.get('id') === 'vector_' + msg.id || l.get('id') === 'webgl_' + msg.id || l.get('id') === 'labels_' + msg.id).forEach(l => l.setVisible(isVis));
    if (window.GeoStudioWebGLVector) window.GeoStudioWebGLVector.setLayerVisibility(msg.id, isVis);
  } else {
    if (window.GeoStudioWebGLVector) window.GeoStudioWebGLVector.setLayerVisibility(msg.id, isVis);
    const isRasterTarget = activeRasterInfo && (msg.id === activeRasterInfo.id || msg.type === 'Raster');

    // Raster / DEM / DSM layers
    if (isRasterTarget) {
      activeRasterInfo.visible = isVis;
      clearTimeout(rasterDebounceTimer);
      if (hiresRasterLayer) {
        hiresRasterLayer.setVisible(isVis);
        if (!isVis) {
          hiresRasterLayer.setSource(null);
        }
      }
    }

    map.getLayers().getArray().forEach(l => {
      const lid = l.get('id') || '';
      if (lid === msg.id || lid === 'raster_img_' + msg.id || lid === 'webgl_' + msg.id) {
        l.setVisible(isVis);
      } else if ((lid === 'hires_viewport_layer' || lid === 'raster_hires_layer') &&
                 ((activeRasterInfo && activeRasterInfo.id === msg.id) || l.get('ownerLayerId') === msg.id)) {
        l.setVisible(isVis);
        if (!isVis && typeof l.setSource === 'function') {
          l.setSource(null);
        }
      }
    });

    if (!isVis) {
      if (isRasterTarget && typeof hideShaderScaleWidget === 'function') hideShaderScaleWidget();
    } else {
      if (isRasterTarget) {
        if (typeof updateShaderScaleWidget === 'function') {
          updateShaderScaleWidget(activeRasterInfo.shaderMode, activeRasterInfo.palette, activeRasterInfo.minElev, activeRasterInfo.maxElev);
        }
        if (mapView.getZoom() >= 12) {
          clearTimeout(rasterDebounceTimer);
          rasterDebounceTimer = setTimeout(requestHighResRasterWindow, 60);
        }
      }
    }

    // Refresh LiDAR legend position if both or one are visible
    if (isPointCloudVisible && typeof updateLidarLegendWidget === 'function') {
      updateLidarLegendWidget(lidarColorMode);
    }
  }
  map.render();
}

function handleSetLayerOpacity(msg) {
  const opacity = parseFloat(msg.opacity);
  if (isNaN(opacity)) return;
  const clampedOpacity = Math.max(0, Math.min(1, opacity));

  const isRaster = (msg.type === 'Raster' || msg.type === 'Elevation' || (activeRasterInfo && activeRasterInfo.id === msg.id));
  if (isRaster) {
    if (activeRasterInfo) {
      activeRasterInfo.opacity = clampedOpacity;
    }
    if (typeof hiresRasterLayer !== 'undefined' && hiresRasterLayer) {
      hiresRasterLayer.setOpacity(clampedOpacity);
    }
  }

  if (msg.id === 'osm_basemap' || msg.id === 'satellite_basemap' || msg.type === 'Basemap') {
    return;
  } else if (msg.id === activePointCloudId || msg.type === 'PointCloud' || (msg.id && msg.id.startsWith('pc_'))) {
    if (typeof pcCanvas !== 'undefined' && pcCanvas) {
      pcCanvas.style.opacity = String(clampedOpacity);
    }
  } else {
    if (msg.id === 'vector_active' || (!msg.id && msg.type === 'Vector')) {
      if (typeof vectorLayer !== 'undefined' && vectorLayer) vectorLayer.setOpacity(clampedOpacity);
    }
    if (window.GeoStudioWebGLVector && msg.id) window.GeoStudioWebGLVector.setLayerOpacity(msg.id, clampedOpacity);
    map.getLayers().getArray().forEach(l => {
      const lid = l.get('id') || '';
      const lType = l.get('type') || '';
      if (lid === msg.id ||
          lid === 'raster_img_' + msg.id ||
          lid === 'vector_' + msg.id ||
          lid === 'webgl_' + msg.id ||
          lid === 'labels_' + msg.id ||
          (isRaster && activeRasterInfo && activeRasterInfo.id === msg.id && (lid === 'hires_viewport_layer' || lid === 'raster_hires_layer')) ||
          (!msg.id && msg.type && lType === msg.type)) {
        l.setOpacity(clampedOpacity);
        if (typeof l.changed === 'function') l.changed();
      }
    });
  }
  map.render();
}

function handleSetLayerOrder(msg) {
  if (!msg || !Array.isArray(msg.order) || typeof map === 'undefined' || !map) return;

  const order = msg.order;
  window._lastLayerOrder = order.slice();
  const total = order.length;
  const layers = map.getLayers().getArray();
  let maxWebGlZ = null;

  for (let i = 0; i < total; i++) {
    const id = order[i];
    if (!id) continue;

    // Index 0 is top of layer panel -> highest zIndex
    const z = 10 + (total - 1 - i) * 10;

    for (let j = 0; j < layers.length; j++) {
      const l = layers[j];
      if (!l || !l.get) continue;
      const lid = l.get('id') || '';
      if (lid === id || lid === 'raster_img_' + id || lid === 'vector_' + id || lid === 'webgl_' + id) {
        l.setZIndex(z);
      } else if (lid === 'labels_' + id) {
        l.setZIndex(z + 100);
      }
    }

    if (typeof activeRasterInfo !== 'undefined' && activeRasterInfo && activeRasterInfo.id === id &&
        typeof hiresRasterLayer !== 'undefined' && hiresRasterLayer) {
      hiresRasterLayer.setZIndex(z + 1);
    }

    if (window.GeoStudioWebGLVector && window.GeoStudioWebGLVector.hasLayer(id)) {
      window.GeoStudioWebGLVector.setLayerZIndex(id, z);
    }
  }

  map.render();
}
