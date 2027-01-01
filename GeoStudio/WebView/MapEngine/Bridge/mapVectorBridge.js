// IPC Bridge Handlers for Vector Datasets (Loading & GPU Toggle)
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

  const isLayoutMode = typeof IS_LAYOUT_MODE !== 'undefined' && IS_LAYOUT_MODE;

  let vLayer;
  if (useWebGl && !isLayoutMode) {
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
  } else if (isPointLayer || isLayoutMode) {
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
  if (msg.bounds && !(typeof IS_LAYOUT_MODE !== 'undefined' && IS_LAYOUT_MODE)) applyBoundsFit();

  function applyBoundsFit() {
    if (typeof IS_LAYOUT_MODE !== 'undefined' && IS_LAYOUT_MODE) return;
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
      const skipWebGl = (typeof IS_LAYOUT_MODE !== 'undefined' && IS_LAYOUT_MODE) || !!vLayer.get('customStyled');
      if (!skipWebGl && window.GeoStudioWebGLVector && !isTooLargeForUiEarcut && feats.length > 500 && feats.length <= 20000 && msg.url && !hasPointGeoms && !isContourDataset) {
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
      } else if (!isLayoutMode && !vLayer.get('gpuAccelerated') && feats.length > 300) {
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
