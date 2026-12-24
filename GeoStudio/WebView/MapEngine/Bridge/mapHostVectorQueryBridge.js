// Host IPC Bridge Helpers: Vector Attribute Queries, Selection, and Camera/Crosshair Sync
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

function handleSyncCamera(msg) {
  if (typeof mapView === 'undefined' || !mapView || !Array.isArray(msg.center) || typeof msg.resolution !== 'number') return;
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

function handleSyncCrosshair(msg) {
  if (typeof map === 'undefined' || !map || !Array.isArray(msg.coordinate)) return;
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

function handleSelectByAttribute(msg) {
  if (typeof selectionSource === 'undefined') return;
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

function handleGetVectorFeatures() {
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
}
