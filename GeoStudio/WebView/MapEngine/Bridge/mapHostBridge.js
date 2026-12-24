// Host IPC Bridge: Receives messages from WPF C# and dispatches to map components
function isUserVectorLayer(l, includeIdFallback) {
  if (!l || l === selectionLayer || l === markerLayer || l === measureLayer || l === profileLayer) return false;
  if (l instanceof ol.layer.Vector) return true;
  if (typeof ol.layer.VectorImage === 'function' && l instanceof ol.layer.VectorImage) return true;
  if (typeof ol.layer.BaseVector === 'function' && l instanceof ol.layer.BaseVector) return true;
  return !!(l.get && (l.get('type') === 'Vector' || (includeIdFallback && l.get('id'))));
}

function matchesAttributeFilter(props, key, op, rawVal) {
  if (!props) return false;
  let val = props[key];
  if (val === undefined || val === null) {
    const lowerKey = key.toLowerCase();
    const matchedKey = Object.keys(props).find(k => k.toLowerCase() === lowerKey);
    if (matchedKey) val = props[matchedKey];
  }
  if (val === undefined || val === null) return false;

  const sVal = String(val).trim().toLowerCase();
  const sRaw = rawVal.toLowerCase();
  if (op === '=') return sVal === sRaw;
  if (op === '!=') return sVal !== sRaw;
  if (op === 'contains') return sVal.includes(sRaw);
  if (op === '>') return Number(val) > Number(rawVal);
  if (op === '<') return Number(val) < Number(rawVal);
  if (op === '>=') return Number(val) >= Number(rawVal);
  if (op === '<=') return Number(val) <= Number(rawVal);
  return false;
}

function handleHostMessage(msg) {
  if (!msg) return;
  if (typeof msg === 'string') {
    try { msg = JSON.parse(msg); } catch (e) { }
  }

  switch (msg.action) {
    case 'setTool':
      setTool(msg.tool);
      break;
    case 'zoomIn': {
      const targetZoom = Math.round(mapView.getZoom()) + 1;
      const isHeavy = typeof hasHeavyVectorLayers === 'function' && hasHeavyVectorLayers();
      mapView.animate({ zoom: targetZoom, duration: isHeavy ? 0 : 200 });
      break;
    }
    case 'zoomOut': {
      const targetZoom = Math.round(mapView.getZoom()) - 1;
      const isHeavy = typeof hasHeavyVectorLayers === 'function' && hasHeavyVectorLayers();
      mapView.animate({ zoom: targetZoom, duration: isHeavy ? 0 : 200 });
      break;
    }
    case 'undo':
      if (typeof undoMapAction === 'function') undoMapAction();
      break;
    case 'redo':
      if (typeof redoMapAction === 'function') redoMapAction();
      break;
    case 'previousExtent':
      if (typeof undoExtentAction === 'function') undoExtentAction();
      else if (typeof undoMapAction === 'function') undoMapAction();
      break;
    case 'nextExtent':
      if (typeof redoExtentAction === 'function') redoExtentAction();
      else if (typeof redoMapAction === 'function') redoMapAction();
      break;
    case 'zoomFull':
      mapView.animate({ center: ol.proj.fromLonLat([76.515, 24.762]), zoom: 6, duration: 400 });
      break;
    case 'zoomToExtent':
      if (msg.bounds) {
        mapView.fit(boundsToExtent3857(msg.bounds), { padding: [50, 50, 50, 50], duration: 800 });
      }
      break;
    case 'refresh':
      map.render();
      renderPointCloud();
      break;
    case 'addRasterLayer':
      addRasterLayer(msg);
      break;
    case 'updateRasterLayerStyle':
      if (typeof updateRasterLayerStyle === 'function') {
        updateRasterLayerStyle(msg);
      }
      break;
    case 'updateRasterLayerRendering':
      if (typeof updateRasterLayerRendering === 'function') {
        updateRasterLayerRendering(msg);
      }
      break;
    case 'setTerrainShader':
      applyTerrainShader(msg.shader);
      break;
    case 'toggleSwipe':
      if (typeof toggleSwipe === 'function') {
        toggleSwipe(msg.active);
      }
      break;
    case 'syncCamera':
      if (typeof mapView !== 'undefined' && mapView && Array.isArray(msg.center) && typeof msg.resolution === 'number') {
        window._applyingRemoteCamera = true;
        if (window._remoteCameraTimer) {
          clearTimeout(window._remoteCameraTimer);
          window._remoteCameraTimer = null;
        }
        const clearRemoteFlag = () => {
          window._applyingRemoteCamera = false;
          if (window._remoteCameraTimer) {
            clearTimeout(window._remoteCameraTimer);
            window._remoteCameraTimer = null;
          }
        };
        if (typeof map !== 'undefined' && map) {
          map.once('moveend', clearRemoteFlag);
        }
        window._remoteCameraTimer = setTimeout(clearRemoteFlag, 150);
        mapView.setCenter(msg.center);
        mapView.setResolution(msg.resolution);
      }
      break;
    case 'syncCrosshair':
      if (typeof map !== 'undefined' && map && Array.isArray(msg.coordinate)) {
        let ch = document.getElementById('mvChildCrosshair');
        if (!ch) {
          ch = document.createElement('div');
          ch.id = 'mvChildCrosshair';
          ch.className = 'mv-crosshair';
          const mapEl = document.getElementById('map');
          if (mapEl) mapEl.appendChild(ch);
        }
        const px = map.getPixelFromCoordinate(msg.coordinate);
        if (px && px[0] >= 0 && px[1] >= 0) {
          ch.style.left = px[0] + 'px';
          ch.style.top = px[1] + 'px';
          ch.style.display = 'block';
        } else {
          ch.style.display = 'none';
        }
      }
      break;
    case 'hideCrosshair': {
      const ch = document.getElementById('mvChildCrosshair');
      if (ch) ch.style.display = 'none';
      break;
    }
    case 'setBlendMode':
      if (typeof applyLayerBlendMode === 'function') {
        applyLayerBlendMode(msg.mode);
      }
      break;
    case 'setLidarColorBy':
      lidarColorMode = msg.colorBy;
      if (window.initialLidarBatch && (!pointCloudBatch || !pointCloudBatch.sa || !pointCloudBatch.rn)) {
        pointCloudBatch = window.initialLidarBatch;
      }
      renderPointCloud();
      if (typeof updateLidarLegendWidget === 'function') {
        updateLidarLegendWidget(lidarColorMode);
      }
      break;
    case 'filterLidarClasses':
      if (Array.isArray(msg.classes)) {
        window.activeLidarClasses = new Set(msg.classes.map(c => Number(c)));
      } else {
        window.activeLidarClasses = null;
      }
      renderPointCloud();
      if (typeof updateLidarLegendWidget === 'function') {
        updateLidarLegendWidget(lidarColorMode);
      }
      break;
    case 'updateClassification':
      const decodedClasses = decodeBuffer(msg.classes);
      if (pointCloudBatch && decodedClasses) {
        if (decodedClasses.length === pointCloudBatch.count) {
          pointCloudBatch.c = decodedClasses;
        } else if (window.initialLidarBatch && decodedClasses.length === window.initialLidarBatch.count) {
          window.initialLidarBatch.c = decodedClasses;
          pointCloudBatch.c = decodedClasses.slice(0, pointCloudBatch.count);
        } else {
          pointCloudBatch.c = decodedClasses;
        }
      }
      if (window.initialLidarBatch && decodedClasses && decodedClasses.length === window.initialLidarBatch.count) {
        window.initialLidarBatch.c = decodedClasses;
      }
      if (msg.colorBy) {
        lidarColorMode = msg.colorBy;
      }
      renderPointCloud();
      if (typeof updateLidarLegendWidget === 'function') {
        updateLidarLegendWidget(lidarColorMode);
      }
      break;
    case 'loadPointCloud':
      handleLoadPointCloud(msg);
      break;
    case 'updatePointCloud':
      if (msg.batch && msg.batch.count > 0) {
        const keys = ['r', 'g', 'b', 'c', 'i', 'rn', 'nr', 'sa', 'ps', 'fl', 'nir', 't'];
        for (let k = 0; k < keys.length; k++) {
          const key = keys[k];
          if (msg.batch[key]) msg.batch[key] = decodeBuffer(msg.batch[key]);
        }
        pointCloudBatch = msg.batch;
        pointCloudData = [];
      } else if (msg.points) {
        pointCloudData = msg.points;
        pointCloudBatch = null;
      }
      renderPointCloud();
      if (typeof updateLidarLegendWidget === 'function') {
        updateLidarLegendWidget(lidarColorMode);
      }
      break;
    case 'setPointSize':
      userPointSize = parseFloat(msg.size) || 4.5;
      renderPointCloud();
      break;
    case 'clearMeasurements':
      measureSource.clear();
      document.querySelectorAll('.ol-tooltip-static').forEach(el => el.remove());
      break;
    case 'clearDigitized':
      vectorSource.clear();
      break;
    case 'toggleEditing':
      if (typeof handleToggleEditing === 'function') handleToggleEditing(msg.active);
      break;
    case 'setSnappingTolerance':
      if (typeof handleSetSnappingTolerance === 'function') handleSetSnappingTolerance(msg.tolerance);
      break;
    case 'getCanvasExtent':
      if (map && map.getView) {
        const curExt = map.getView().calculateExtent(map.getSize());
        const curExt4326 = ol.proj.transformExtent(curExt, map.getView().getProjection(), 'EPSG:4326');
        postToHost({
          action: 'canvasExtentReady',
          bbox: curExt4326
        });
      }
      break;
    case 'clearClipMask':
      if (typeof clipMaskSource !== 'undefined') clipMaskSource.clear();
      break;
    case 'showClipMask':
      if (typeof clipMaskSource !== 'undefined' && msg.geojson) {
        clipMaskSource.clear();
        const format = new ol.format.GeoJSON();
        const features = format.readFeatures(msg.geojson, {
          dataProjection: 'EPSG:4326',
          featureProjection: map.getView().getProjection()
        });
        clipMaskSource.addFeatures(features);
      }
      break;
    case 'undoVertex':
      if (typeof handleUndoVertex === 'function') handleUndoVertex();
      break;
    case 'deleteSelectedFeature':
      if (typeof handleDeleteSelectedFeature === 'function') handleDeleteSelectedFeature();
      break;
    case 'clearAllLayers':
      handleClearAllLayers();
      break;
    case 'removeLayer':
      handleRemoveLayer(msg);
      break;
    case 'updateRasterOverview':
      handleUpdateRasterOverview(msg);
      break;
    case 'updateRasterWindow':
      handleUpdateRasterWindow(msg);
      break;
    case 'toggleLayer':
      handleToggleLayer(msg);
      break;
    case 'setLayerOpacity':
      handleSetLayerOpacity(msg);
      break;
    case 'setLayerOrder':
      if (typeof handleSetLayerOrder === 'function') handleSetLayerOrder(msg);
      break;
    case 'addVectorLayer':
      handleAddVectorLayer(msg);
      break;
    case 'updateVectorLayerStyle':
      if (typeof handleUpdateVectorLayerStyle === 'function') handleUpdateVectorLayerStyle(msg);
      break;
    case 'updateVectorLayerLabels':
      if (typeof handleUpdateVectorLayerLabels === 'function') handleUpdateVectorLayerLabels(msg);
      break;
    case 'toggleLayerGpu':
      if (typeof handleToggleLayerGpu === 'function') handleToggleLayerGpu(msg);
      break;
    case 'clearProfileLine':
      if (typeof clearProfileLine === 'function') clearProfileLine();
      break;
    case 'goToCoord':
      if (typeof msg.lon === 'number' && typeof msg.lat === 'number') {
        const c = ol.proj.fromLonLat([msg.lon, msg.lat]);
        mapView.animate({ center: c, zoom: msg.zoom || 13, duration: 600 });
        markerSource.clear();
        const pin = new ol.Feature({
          geometry: new ol.geom.Point(c),
          label: msg.label || `(${msg.lat.toFixed(4)}°, ${msg.lon.toFixed(4)}°)`
        });
        markerSource.addFeature(pin);
      }
      break;
    case 'setCenterZoom':
      if (typeof msg.lon === 'number' && typeof msg.lat === 'number') {
        mapView.animate({
          center: ol.proj.fromLonLat([msg.lon, msg.lat]),
          zoom: msg.zoom || mapView.getZoom(),
          duration: 350
        });
      }
      break;
    case 'clearSelection':
      if (typeof selectionSource !== 'undefined') selectionSource.clear();
      if (mapPopupOverlay) mapPopupOverlay.setPosition(undefined);
      break;
    case 'zoomToSelected':
      if (typeof selectionSource !== 'undefined' && selectionSource.getFeatures().length > 0) {
        mapView.fit(selectionSource.getExtent(), { padding: [60, 60, 60, 60], duration: 500 });
      }
      break;
    case 'clearMarkers':
      if (typeof markerSource !== 'undefined') markerSource.clear();
      if (mapPopupOverlay) mapPopupOverlay.setPosition(undefined);
      break;
    case 'selectByAttribute':
      if (typeof selectionSource !== 'undefined') {
        selectionSource.clear();
        const key = (msg.key || '').trim();
        const op = msg.op || '=';
        const rawVal = (msg.value !== undefined && msg.value !== null) ? String(msg.value).trim() : '';
        const targetLayerId = msg.layerId;
        const vectorLayers = map.getLayers().getArray().filter(l =>
          isUserVectorLayer(l, true) &&
          (!targetLayerId || l.get('id') === targetLayerId || l.get('id') === 'vector_' + targetLayerId)
        );
        const matchedFeatures = [];
        let geoJsonFormat = null;

        vectorLayers.forEach(l => {
          const src = l.getSource();
          const lid = l.get ? (l.get('id') || '') : '';
          if (src && src.getFeatures) {
            src.getFeatures().forEach(f => {
              if (matchesAttributeFilter(f.getProperties(), key, op, rawVal)) {
                const cloned = f.clone();
                cloned.set('_sourceLayerId', lid);
                matchedFeatures.push(cloned);
              }
            });
          } else if (l.get) {
            const rawFeats = l.get('rawGeoJsonFeatures');
            if (Array.isArray(rawFeats) && rawFeats.length > 0) {
              const viewProj = mapView.getProjection();
              for (let i = 0; i < rawFeats.length; i++) {
                const feat = rawFeats[i];
                if (feat && matchesAttributeFilter(feat.properties, key, op, rawVal)) {
                  try {
                    let olFeat = null;
                    if (typeof window.geoStudioRawFeatureToOlFeature === 'function') {
                      olFeat = window.geoStudioRawFeatureToOlFeature(feat, l, viewProj);
                    } else {
                      if (!geoJsonFormat) geoJsonFormat = new ol.format.GeoJSON();
                      olFeat = geoJsonFormat.readFeature(feat, {
                        dataProjection: 'EPSG:4326',
                        featureProjection: viewProj
                      });
                    }
                    if (olFeat) {
                      olFeat.set('_sourceLayerId', lid);
                      matchedFeatures.push(olFeat);
                    }
                  } catch (e) { }
                }
              }
            }
          }
        });

        if (matchedFeatures.length > 0) {
          selectionSource.addFeatures(matchedFeatures);
          mapView.fit(selectionSource.getExtent(), { padding: [60, 60, 60, 60], duration: 500 });
        }
        postToHost({ action: 'selectByAttributeResult', count: matchedFeatures.length, key: key, value: rawVal });
      }
      break;
    case 'getVectorFeatures':
      const featList = [];
      const vLayers = map.getLayers().getArray().filter(l => isUserVectorLayer(l, false));
      vLayers.forEach(l => {
        const src = l.getSource();
        const lName = (l.get && (l.get('name') || (l.get('properties') && l.get('properties').name))) || 'Vector Layer';
        if (src && src.getFeatures) {
          src.getFeatures().forEach((f, idx) => {
            const p = Object.assign({}, f.getProperties());
            delete p.geometry;
            p['_id'] = idx + 1;
            p['_layer'] = lName;
            featList.push(p);
          });
        } else if (l.get) {
          const rawFeats = l.get('rawGeoJsonFeatures');
          if (Array.isArray(rawFeats)) {
            rawFeats.forEach((feat, idx) => {
              const p = Object.assign({}, (feat && feat.properties) || {});
              p['_id'] = idx + 1;
              p['_layer'] = lName;
              featList.push(p);
            });
          }
        }
      });
      postToHost({ action: 'vectorFeaturesData', features: featList });
      break;
  }
}

window.addEventListener('message', function (e) { handleHostMessage(e.data); });
if (window.chrome && window.chrome.webview) {
  window.chrome.webview.addEventListener('message', function (e) { handleHostMessage(e.data); });
}

let isReadyNotified = false;
function notifyReady() {
  if (isReadyNotified) return;
  isReadyNotified = true;
  postToHost({ action: 'ready' });
}

if (typeof map !== 'undefined' && map && map.once) {
  map.once('rendercomplete', function () {
    requestAnimationFrame(() => {
      notifyReady();
    });
  });
  setTimeout(notifyReady, 250);
} else {
  setTimeout(notifyReady, 100);
}
