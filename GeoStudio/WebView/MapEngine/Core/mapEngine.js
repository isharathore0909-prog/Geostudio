// GeoStudio Core Map Engine Lifecycle & Viewport
const IS_LAYOUT_MODE = new URLSearchParams(window.location.search).get('layoutMode') === '1';

const mapView = new ol.View({
  center: ol.proj.fromLonLat([76.515, 24.762]),
  zoom: 5,
  maxZoom: 22,
  constrainResolution: !IS_LAYOUT_MODE,
  smoothResolutionConstraint: false
});

function hasHeavyVectorLayers() {
  if (typeof map === 'undefined' || !map) return false;
  return map.getLayers().getArray().some(l => {
    if (!l || !l.get || l.get('type') !== 'Vector') return false;
    const src = l.getSource && l.getSource();
    const count = src && src.getFeatures ? src.getFeatures().length : 0;
    return count > 500 || l.get('gpuAccelerated') === true;
  });
}

const mapPopupElement = document.getElementById('mapPopup');
const mapPopupContent = document.getElementById('mapPopupContent');
const mapPopupCloser = document.getElementById('mapPopupCloser');

let mapPopupOverlay = null;
if (mapPopupElement) {
  mapPopupOverlay = new ol.Overlay({
    element: mapPopupElement,
    autoPan: {
      animation: {
        duration: 250
      }
    }
  });
  if (mapPopupCloser) {
    mapPopupCloser.onclick = function () {
      if (mapPopupOverlay) mapPopupOverlay.setPosition(undefined);
      mapPopupCloser.blur();
      return false;
    };
  }
}

let webGlVectorLayer = null;

let pointCloudOlLayer = null;
if (typeof pcCanvas !== 'undefined' && pcCanvas) {
  pcCanvas.style.position = 'absolute';
  pcCanvas.style.left = '0';
  pcCanvas.style.top = '0';
  pcCanvas.style.width = '100%';
  pcCanvas.style.height = '100%';
  pcCanvas.style.pointerEvents = 'none';
  pointCloudOlLayer = new ol.layer.Layer({
    properties: { id: 'pointcloud_layer', type: 'PointCloud', name: 'Point Cloud' },
    render: function () {
      if (typeof renderPointCloud === 'function') {
        renderPointCloud();
      }
      return pcCanvas;
    },
    zIndex: 18
  });
}

const map = new ol.Map({
  target: 'map',
  layers: [
    rasterLayer,
    vectorLayer,
    ...(webGlVectorLayer ? [webGlVectorLayer] : []),
    ...(pointCloudOlLayer ? [pointCloudOlLayer] : []),
    measureLayer,
    profileLayer,
    clipMaskLayer,
    selectionLayer,
    markerLayer
  ],
  overlays: mapPopupOverlay ? [mapPopupOverlay] : [],
  view: mapView,
  controls: IS_LAYOUT_MODE
    ? []
    : ol.control.defaults.defaults().extend([
        new ol.control.ScaleLine({ units: 'metric' })
      ]),
  interactions: ol.interaction.defaults.defaults({
    mouseWheelZoom: false
  }).extend([
    new ol.interaction.MouseWheelZoom({
      duration: 0,
      constrainResolution: !IS_LAYOUT_MODE,
      timeout: 90
    })
  ])
});

function postToHost(message) {
  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.postMessage(message);
  } else {
    console.log('[MapEngine -> Host]', message);
  }
}

let lastPointerMoveTime = 0;
map.on('pointermove', function (evt) {
  if (evt.dragging) return;
  const now = performance.now();
  if (now - lastPointerMoveTime < 60) return;
  lastPointerMoveTime = now;

  const coord = ol.proj.toLonLat(evt.coordinate);
  const lon = coord[0];
  const lat = coord[1];
  let elev = null;

  // Ultra-fast filtered hit test: ONLY test contour layers for elevation.
  // Never run hit-detection on 26,000+ heavy watershed/drainage polygons on pointer move!
  map.forEachFeatureAtPixel(evt.pixel, function (feature) {
    if (feature && feature.get('ELEV') !== undefined && feature.get('ELEV') !== null) {
      elev = Math.round(Number(feature.get('ELEV')));
      return true;
    }
  }, {
    hitTolerance: 3,
    layerFilter: function (layer) {
      return layer && layer.get && layer.get('isContour') === true;
    }
  });

  if (elev === null) {
    elev = Math.round(Math.abs(Math.sin(lon * 0.05) * Math.cos(lat * 0.05)) * 1250 + 120);
  }

  const resolution = mapView.getResolution();
  const scale = Math.round(resolution * 39.37 * 96 * 3.5);

  postToHost({
    action: 'pointerMove',
    lon: lon.toFixed(6),
    lat: lat.toFixed(6),
    elev: elev,
    scale: scale.toLocaleString()
  });
});

// Map Viewport Extent History (Undo / Redo)
const extentUndoStack = [];
const extentRedoStack = [];
let isNavigatingExtent = false;
let lastRecordedExtent = {
  center: [8517616.5, 2846875.5],
  zoom: 5
};

map.on('moveend', function () {
  const currentCenter = mapView.getCenter();
  const currentZoom = mapView.getZoom();
  if (!currentCenter) return;

  if (!isNavigatingExtent && lastRecordedExtent) {
    const distSq = Math.pow(currentCenter[0] - lastRecordedExtent.center[0], 2) + Math.pow(currentCenter[1] - lastRecordedExtent.center[1], 2);
    const zoomDiff = Math.abs(currentZoom - lastRecordedExtent.zoom);

    if (distSq > 10000 || zoomDiff > 0.15) {
      extentUndoStack.push({
        center: lastRecordedExtent.center.slice(),
        zoom: lastRecordedExtent.zoom
      });
      if (extentUndoStack.length > 50) extentUndoStack.shift();
      extentRedoStack.length = 0;
    }
  }

  lastRecordedExtent = {
    center: currentCenter.slice(),
    zoom: currentZoom
  };
  isNavigatingExtent = false;
});

// Map Edit History (Undo / Redo)
const editUndoStack = [];
const editRedoStack = [];

function pushEditAction(action) {
  if (!action) return;
  editUndoStack.push(action);
  if (editUndoStack.length > 100) editUndoStack.shift();
  editRedoStack.length = 0;
}

function applyEditAction(action, isUndo) {
  if (!action) return;
  if (action.type === 'add') {
    if (isUndo) {
      if (action.source && action.source.hasFeature(action.feature)) {
        action.source.removeFeature(action.feature);
      }
      if (typeof selectionSource !== 'undefined') selectionSource.removeFeature(action.feature);
    } else {
      if (action.source && !action.source.hasFeature(action.feature)) {
        action.source.addFeature(action.feature);
      }
    }
    postToHost({ action: 'statusMessage', message: isUndo ? 'Undid digitized feature' : 'Redid digitized feature' });
  } else if (action.type === 'delete') {
    (action.items || []).forEach(item => {
      if (!item.source || !item.feature) return;
      if (isUndo) {
        if (!item.source.hasFeature(item.feature)) item.source.addFeature(item.feature);
      } else {
        if (item.source.hasFeature(item.feature)) item.source.removeFeature(item.feature);
        if (typeof selectionSource !== 'undefined') selectionSource.removeFeature(item.feature);
      }
    });
    postToHost({ action: 'statusMessage', message: isUndo ? 'Restored deleted feature(s)' : 'Re-deleted feature(s)' });
  } else if (action.type === 'modify') {
    (action.changes || []).forEach(ch => {
      const geom = isUndo ? ch.beforeGeom : ch.afterGeom;
      if (ch.feature && geom) {
        ch.feature.setGeometry(geom.clone());
      }
    });
    postToHost({ action: 'statusMessage', message: isUndo ? 'Undid vertex edit' : 'Redid vertex edit' });
  }
}

function undoExtentAction() {
  if (extentUndoStack.length > 0) {
    isNavigatingExtent = true;
    const curCenter = mapView.getCenter().slice();
    const curZoom = mapView.getZoom();
    extentRedoStack.push({
      center: curCenter,
      zoom: curZoom
    });
    const target = extentUndoStack.pop();
    lastRecordedExtent = {
      center: target.center.slice(),
      zoom: target.zoom
    };
    mapView.animate({
      center: target.center,
      zoom: target.zoom,
      duration: 350
    }, () => {
      isNavigatingExtent = false;
    });
    const cLonLat = ol.proj.toLonLat(target.center);
    postToHost({
      action: 'statusMessage',
      message: `Navigated to previous extent: Lat ${cLonLat[1].toFixed(4)}°, Lon ${cLonLat[0].toFixed(4)}° (Zoom ${target.zoom.toFixed(1)}x)`
    });
  } else {
    postToHost({ action: 'statusMessage', message: 'No previous map extent in history' });
  }
}

function redoExtentAction() {
  if (extentRedoStack.length > 0) {
    isNavigatingExtent = true;
    const curCenter = mapView.getCenter().slice();
    const curZoom = mapView.getZoom();
    extentUndoStack.push({
      center: curCenter,
      zoom: curZoom
    });
    const target = extentRedoStack.pop();
    lastRecordedExtent = {
      center: target.center.slice(),
      zoom: target.zoom
    };
    mapView.animate({
      center: target.center,
      zoom: target.zoom,
      duration: 350
    }, () => {
      isNavigatingExtent = false;
    });
    const cLonLat = ol.proj.toLonLat(target.center);
    postToHost({
      action: 'statusMessage',
      message: `Navigated to next extent: Lat ${cLonLat[1].toFixed(4)}°, Lon ${cLonLat[0].toFixed(4)}° (Zoom ${target.zoom.toFixed(1)}x)`
    });
  } else {
    postToHost({ action: 'statusMessage', message: 'No forward map extent in history' });
  }
}

function undoMapAction() {
  if (typeof drawInteraction !== 'undefined' && drawInteraction && typeof drawInteraction.removeLastPoint === 'function' && typeof isDrawingSketch !== 'undefined' && isDrawingSketch) {
    if (typeof handleUndoVertex === 'function') {
      handleUndoVertex();
    } else {
      drawInteraction.removeLastPoint();
    }
    return;
  }

  if (editUndoStack.length > 0) {
    const action = editUndoStack.pop();
    applyEditAction(action, true);
    editRedoStack.push(action);
    return;
  }

  undoExtentAction();
}

function redoMapAction() {
  if (editRedoStack.length > 0) {
    const action = editRedoStack.pop();
    applyEditAction(action, false);
    editUndoStack.push(action);
    return;
  }

  redoExtentAction();
}

if (typeof initTelemetryHandlers === 'function') {
  initTelemetryHandlers();
}

// Standalone Multi-Viewer child window sync (when ?viewerMode=1)
window.IS_MULTI_VIEWER_CHILD = new URLSearchParams(window.location.search).get('viewerMode') === '1';
window._applyingRemoteCamera = false;

if (window.IS_MULTI_VIEWER_CHILD) {
  let lastCamPost = 0;
  function notifyCameraChanged() {
    if (window._applyingRemoteCamera) return;
    const now = performance.now();
    if (now - lastCamPost < 25) return;
    lastCamPost = now;
    postToHost({
      action: 'viewerCameraChanged',
      center: mapView.getCenter(),
      resolution: mapView.getResolution(),
      zoom: mapView.getZoom()
    });
  }

  mapView.on('change:center', notifyCameraChanged);
  mapView.on('change:resolution', notifyCameraChanged);
  map.on('moveend', () => {
    if (window._applyingRemoteCamera) return;
    postToHost({
      action: 'viewerCameraChanged',
      center: mapView.getCenter(),
      resolution: mapView.getResolution(),
      zoom: mapView.getZoom()
    });
  });

  map.on('pointermove', (evt) => {
    if (evt.dragging) return;
    postToHost({ action: 'viewerPointerMove', coordinate: evt.coordinate });
  });

  const mapEl = document.getElementById('map');
  if (mapEl) {
    mapEl.addEventListener('mouseleave', () => {
      postToHost({ action: 'viewerPointerLeave' });
    });
  }

  if (IS_LAYOUT_MODE) {
    let layoutRenderTimer = null;
    let suppressLayoutRenderComplete = false;
    map.on('rendercomplete', () => {
      if (suppressLayoutRenderComplete) return;
      if (layoutRenderTimer) clearTimeout(layoutRenderTimer);
      layoutRenderTimer = setTimeout(() => {
        if (!suppressLayoutRenderComplete) {
          postToHost({ action: 'layoutRenderComplete' });
        }
      }, 60);
    });

    window.captureHighResMapDataUrl = function (scale) {
      const s = Math.max(1, Math.min(4, Number(scale) || 1));
      const size = map.getSize();
      if (!size || size[0] <= 0 || size[1] <= 0) return null;
      const origRatio = map.pixelRatio_;
      const needsRescale = s > 1.05;
      suppressLayoutRenderComplete = true;
      try {
        map.updateSize();
        if (needsRescale) {
          map.pixelRatio_ = s;
        }
        map.renderSync();

        const outCanvas = document.createElement('canvas');
        outCanvas.width = Math.round(size[0] * s);
        outCanvas.height = Math.round(size[1] * s);
        const ctx = outCanvas.getContext('2d');
        ctx.fillStyle = '#ffffff';
        ctx.fillRect(0, 0, outCanvas.width, outCanvas.height);

        const canvases = document.querySelectorAll('#map .ol-layers canvas');
        let drawn = 0;
        for (let i = 0; i < canvases.length; i++) {
          const c = canvases[i];
          if (c.width <= 0 || c.height <= 0) continue;
          if (c.style.display === 'none') continue;
          const parent = c.parentElement;
          if (parent && parent.classList && parent.classList.contains('ol-layer') && parent.style.display === 'none') continue;
          const rawOpacity = c.style.opacity !== '' ? c.style.opacity : (parent && parent.classList && parent.classList.contains('ol-layer') ? parent.style.opacity : '');
          const parentOpacity = rawOpacity !== '' ? Number(rawOpacity) : 1;
          if (parentOpacity <= 0) continue;

          ctx.save();
          ctx.globalAlpha = isNaN(parentOpacity) ? 1 : parentOpacity;
          ctx.setTransform(1, 0, 0, 1, 0, 0);
          ctx.drawImage(c, 0, 0, outCanvas.width, outCanvas.height);
          ctx.restore();
          drawn++;
        }
        return outCanvas.toDataURL('image/png');
      } catch (e) {
        return null;
      } finally {
        if (needsRescale) {
          map.pixelRatio_ = origRatio;
          map.renderSync();
        }
        setTimeout(() => { suppressLayoutRenderComplete = false; }, 100);
      }
    };
  }
}

function boundsToExtent3857(bounds) {
  const minX = Math.min(bounds[0], bounds[2]);
  const maxX = Math.max(bounds[0], bounds[2]);
  const minY = Math.min(bounds[1], bounds[3]);
  const maxY = Math.max(bounds[1], bounds[3]);
  if (minX >= -180 && maxX <= 180 && minY >= -90 && maxY <= 90) {
    const p1 = ol.proj.fromLonLat([minX, minY]);
    const p2 = ol.proj.fromLonLat([maxX, maxY]);
    return [Math.min(p1[0], p2[0]), Math.min(p1[1], p2[1]), Math.max(p1[0], p2[0]), Math.max(p1[1], p2[1])];
  }
  return [minX, minY, maxX, maxY];
}

function removeLayersById(...ids) {
  if (typeof map === 'undefined' || !map) return;
  const idSet = new Set(ids);
  map.getLayers().getArray().filter(l => idSet.has(l.get('id'))).forEach(l => map.removeLayer(l));
}
