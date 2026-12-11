// GeoStudio Core Map Engine Lifecycle & Viewport
const mapView = new ol.View({
  center: ol.proj.fromLonLat([76.515, 24.762]),
  zoom: 5,
  maxZoom: 22,
  constrainResolution: true,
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
if (typeof window.GeoStudioWebGLVector !== 'undefined' && typeof window.GeoStudioWebGLVector.createLayer === 'function') {
  webGlVectorLayer = window.GeoStudioWebGLVector.createLayer();
}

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

const IS_LAYOUT_MODE = new URLSearchParams(window.location.search).get('layoutMode') === '1';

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
      constrainResolution: true,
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

function undoMapAction() {
  if (typeof vectorSource !== 'undefined' && vectorSource.getFeatures().length > 0 && typeof activeTool !== 'undefined' && activeTool.startsWith('digitize')) {
    const feats = vectorSource.getFeatures();
    vectorSource.removeFeature(feats[feats.length - 1]);
    postToHost({ action: 'statusMessage', message: `Undid digitized feature (${feats.length - 1} remaining)` });
    return;
  }

  if (extentUndoStack.length > 0) {
    isNavigatingExtent = true;
    extentRedoStack.push({
      center: mapView.getCenter().slice(),
      zoom: mapView.getZoom()
    });
    const target = extentUndoStack.pop();
    lastRecordedExtent = target;
    mapView.animate({
      center: target.center,
      zoom: target.zoom,
      duration: 350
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

function redoMapAction() {
  if (extentRedoStack.length > 0) {
    isNavigatingExtent = true;
    extentUndoStack.push({
      center: mapView.getCenter().slice(),
      zoom: mapView.getZoom()
    });
    const target = extentRedoStack.pop();
    lastRecordedExtent = target;
    mapView.animate({
      center: target.center,
      zoom: target.zoom,
      duration: 350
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
