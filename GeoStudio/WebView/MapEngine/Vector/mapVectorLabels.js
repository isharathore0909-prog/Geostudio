// Vector Layer Labeling Renderer (Single Labels, Rule-based Labeling, Blocking)
function handleUpdateVectorLayerLabels(msg) {
  if (!msg || !msg.id || typeof map === 'undefined' || !map) return;

  const labelLayerId = 'labels_' + msg.id;
  const existingLabelLayer = map.getLayers().getArray().find(l => l && l.get && l.get('id') === labelLayerId);

  const mode = (msg.mode || 'none').toLowerCase();
  if (mode === 'none' || mode === 'blocking') {
    if (existingLabelLayer) map.removeLayer(existingLabelLayer);
    map.render();
    return;
  }

  const parentLayer = map.getLayers().getArray().find(l =>
    l && l.get && (l.get('id') === msg.id || l.get('id') === 'vector_' + msg.id || l.get('id') === 'webgl_' + msg.id)
  );
  if (!parentLayer) return;

  let src = typeof parentLayer.getSource === 'function' ? parentLayer.getSource() : null;
  if (!src) {
    if (!parentLayer._labelVectorSource) {
      const rawFeats = parentLayer.get('rawGeoJsonFeatures');
      if (Array.isArray(rawFeats) && rawFeats.length > 0) {
        parentLayer._labelVectorSource = buildLabelSourceFromGeoJson(rawFeats);
      }
    }
    src = parentLayer._labelVectorSource;
  }
  if (!src) return;

  let labelLayer = existingLabelLayer;
  if (!labelLayer || labelLayer.getSource() !== src || labelLayer.get('declutterFlag') !== !msg.allowOverlap) {
    if (labelLayer) map.removeLayer(labelLayer);
    const parentZ = typeof parentLayer.getZIndex === 'function' ? (parentLayer.getZIndex() || 20) : 20;
    labelLayer = new ol.layer.Vector({
      source: src,
      declutter: !msg.allowOverlap,
      renderOrder: null,
      zIndex: parentZ + 100
    });
    labelLayer.set('id', labelLayerId);
    labelLayer.set('ownerLayerId', msg.id);
    labelLayer.set('type', 'VectorLabels');
    labelLayer.set('declutterFlag', !msg.allowOverlap);
    map.addLayer(labelLayer);
  }

  // Sync visibility and opacity
  const parentVisible = typeof parentLayer.getVisible === 'function' ? parentLayer.getVisible() : (msg.visible !== false);
  labelLayer.setVisible(parentVisible);
  if (msg.opacity !== undefined) {
    labelLayer.setOpacity(Math.max(0, Math.min(1, parseFloat(msg.opacity))));
  }

  // Shadow pre/post render hooks
  if (labelLayer._lblPreRender) labelLayer.un('prerender', labelLayer._lblPreRender);
  if (labelLayer._lblPostRender) labelLayer.un('postrender', labelLayer._lblPostRender);
  if (msg.shadowEnabled) {
    const shColor = toRgba(msg.shadowColor || '#000000', msg.shadowOpacity !== undefined ? msg.shadowOpacity : 0.45);
    const shBlur = parseFloat(msg.shadowBlur) || 2.5;
    const shOx = parseFloat(msg.shadowOffsetX) || 1.5;
    const shOy = parseFloat(msg.shadowOffsetY) || 1.5;
    labelLayer._lblPreRender = e => {
      if (e.context) {
        e.context.save();
        e.context.shadowColor = shColor;
        e.context.shadowBlur = shBlur;
        e.context.shadowOffsetX = shOx;
        e.context.shadowOffsetY = shOy;
      }
    };
    labelLayer._lblPostRender = e => {
      if (e.context) e.context.restore();
    };
    labelLayer.on('prerender', labelLayer._lblPreRender);
    labelLayer.on('postrender', labelLayer._lblPostRender);
  }

  const activeRules = (mode === 'rule' && Array.isArray(msg.rules))
    ? msg.rules.filter(r => r && r.visible !== false)
    : [];

  const textOpacity = msg.textOpacity !== undefined ? msg.textOpacity : 1.0;
  const bufOpacity = msg.bufferOpacity !== undefined ? msg.bufferOpacity : 1.0;
  const bgOpacity = msg.backgroundOpacity !== undefined ? msg.backgroundOpacity : 0.9;
  const rotationRad = ((parseFloat(msg.rotationDeg) || 0) * Math.PI) / 180.0;
  const offsetX = parseFloat(msg.offsetX) || 0;
  const offsetY = parseFloat(msg.offsetY) || 0;
  const repeatDist = Math.max(20, parseFloat(msg.repeatDistancePx) || 250);
  const alignMap = { left: 'left', right: 'right', center: 'center' };
  const textAlign = alignMap[(msg.alignment || 'center').toLowerCase()] || 'center';

  const bufferStroke = msg.bufferEnabled
    ? new ol.style.Stroke({
        color: toRgba(msg.bufferColor || '#FFFFFF', bufOpacity),
        width: Math.max(0.5, (parseFloat(msg.bufferSize) || 2.0) * 2.0)
      })
    : undefined;

  const bgFill = msg.backgroundEnabled
    ? new ol.style.Fill({ color: toRgba(msg.backgroundFillColor || '#FFFFFF', bgOpacity) })
    : undefined;
  const bgStroke = msg.backgroundEnabled
    ? new ol.style.Stroke({
        color: toRgba(msg.backgroundStrokeColor || '#CBD5E1', bgOpacity),
        width: Math.max(0.5, parseFloat(msg.backgroundStrokeWidth) || 1.0)
      })
    : undefined;
  const padX = parseFloat(msg.backgroundPaddingX) || 4;
  const padY = parseFloat(msg.backgroundPaddingY) || 2;
  const bgPadding = msg.backgroundEnabled ? [padY, padX, padY, padX] : undefined;

  const calloutStroke = (msg.calloutEnabled && (offsetX !== 0 || offsetY !== 0))
    ? new ol.style.Stroke({
        color: msg.calloutColor || '#475569',
        width: Math.max(0.5, parseFloat(msg.calloutWidth) || 1.0)
      })
    : null;

  const labelStyleFn = function (feature, resolution) {
    if (!feature) return null;
    const geom = feature.getGeometry();
    if (!geom) return null;

    // Scale-dependent visibility
    if (msg.scaleVisibilityEnabled && resolution > 0) {
      const scaleDenom = resolution * 3779.527559;
      const minScale = parseFloat(msg.minScaleDenominator) || 1000000;
      const maxScale = parseFloat(msg.maxScaleDenominator) || 1;
      if (scaleDenom > minScale || scaleDenom < maxScale) return null;
    }

    // Minimum feature size in pixels
    const minPx = parseFloat(msg.minFeatureSizePx) || 0;
    if (minPx > 0 && resolution > 0) {
      const ext = geom.getExtent();
      const wPx = (ext[2] - ext[0]) / resolution;
      const hPx = (ext[3] - ext[1]) / resolution;
      if (wPx < minPx && hPx < minPx) return null;
    }

    let rawVal = null;
    let featColor = msg.color || '#1E293B';
    let featSize = msg.fontSize || 10.0;
    let featBold = !!msg.isBold;
    let featItalic = !!msg.isItalic;

    if (mode === 'rule') {
      if (activeRules.length === 0) return null;
      const matched = activeRules.find(r =>
        typeof evaluateRuleExpression === 'function' ? evaluateRuleExpression(feature, r.expression) : false
      );
      if (!matched) return null;
      const fld = matched.fieldName || msg.fieldName;
      if (!fld) return null;
      rawVal = feature.get(fld);
      featColor = matched.color || featColor;
      featSize = matched.fontSize || featSize;
      featBold = matched.isBold !== undefined ? !!matched.isBold : featBold;
      featItalic = matched.isItalic !== undefined ? !!matched.isItalic : featItalic;
    } else {
      if (!msg.fieldName) return null;
      rawVal = feature.get(msg.fieldName);
    }

    const labelText = formatLabelText(rawVal, msg);
    if (!labelText) return null;

    const geomType = geom.getType();
    const isLineGeom = geomType.includes('Line');
    const placementMode = (msg.placementMode || 'Auto').toLowerCase();
    const olPlacement = (placementMode === 'line' || (placementMode === 'auto' && isLineGeom)) ? 'line' : 'point';

    const sizePx = resolveLabelSizePx(featSize, msg.sizeUnit || 'Points', resolution);
    const fontFamily = msg.fontFamily || 'Segoe UI';
    const fontStr = `${featItalic ? 'italic ' : ''}${featBold ? 'bold ' : ''}${sizePx.toFixed(1)}px "${fontFamily}", sans-serif`;

    const textStyle = new ol.style.Text({
      text: labelText,
      font: fontStr,
      fill: new ol.style.Fill({ color: toRgba(featColor, textOpacity) }),
      stroke: bufferStroke,
      backgroundFill: bgFill,
      backgroundStroke: bgStroke,
      padding: bgPadding,
      placement: olPlacement,
      textAlign: olPlacement === 'point' ? textAlign : undefined,
      offsetX: olPlacement === 'point' ? offsetX : 0,
      offsetY: olPlacement === 'point' ? offsetY : 0,
      rotation: olPlacement === 'point' ? rotationRad : 0,
      repeat: olPlacement === 'line' ? repeatDist : undefined,
      maxAngle: olPlacement === 'line' ? Math.PI / 4 : undefined,
      overflow: !!msg.allowOverlap
    });

    if (calloutStroke && olPlacement === 'point') {
      const anchor = getFeatureLabelAnchor(geom);
      if (anchor && resolution > 0) {
        const endPt = [anchor[0] + offsetX * resolution, anchor[1] - offsetY * resolution];
        return [
          new ol.style.Style({
            geometry: new ol.geom.LineString([anchor, endPt]),
            stroke: calloutStroke,
            zIndex: 99
          }),
          new ol.style.Style({ text: textStyle, zIndex: 100 })
        ];
      }
    }

    return new ol.style.Style({ text: textStyle, zIndex: 100 });
  };

  labelLayer.setStyle(labelStyleFn);
  if (typeof labelLayer.changed === 'function') labelLayer.changed();
  map.render();
}
