// Vector Symbology Renderer: Single, Categorized, Graduated, Rule-based, Inverted, 2.5D, Merged, No Symbols
function handleUpdateVectorLayerStyle(msg) {
  if (!msg.id) return;
  const layer = map.getLayers().getArray().find(l => l && l.get && (l.get('id') === msg.id || l.get('id') === 'vector_' + msg.id));
  if (!layer) return;

  const mode = msg.mode || 'single';
  layer.set('renderMode', mode);

  if (mode === 'nosymbol') {
    layer._styleFn = () => null;
    layer.set('customStyled', true);
    if (typeof layer._applyFastStyle === 'function') {
      layer._applyFastStyle(msg);
      return;
    }
    if (typeof layer.setStyle === 'function') layer.setStyle(() => null);
    if (typeof layer.changed === 'function') layer.changed();
    if (typeof map !== 'undefined' && map.render) map.render();
    return;
  }

  const color = msg.color || layer.get('baseColor') || '#10B981';
  const strokeColor = msg.strokeColor || color;
  const fillColor = msg.fillColor || color;
  const strokeWidth = typeof msg.strokeWidth === 'number' ? msg.strokeWidth : (parseFloat(msg.strokeWidth) || 2.0);
  const noFill = !!msg.noFill || (typeof msg.fillOpacity === 'number' && msg.fillOpacity <= 0);
  const fillOpacity = noFill ? 0 : (typeof msg.fillOpacity === 'number' ? msg.fillOpacity : (parseFloat(msg.fillOpacity) || 0.35));
  const pointRadius = typeof msg.pointRadius === 'number' ? msg.pointRadius : (parseFloat(msg.pointRadius) || 6.0);
  const dashPattern = msg.dashPattern || 'solid';
  const markerShape = msg.markerShape || 'circle';
  const strokeCap = msg.strokeCap || 'round';
  const strokeJoin = msg.strokeJoin || 'round';
  const blendMode = msg.blendMode || 'Normal';
  const styleOpts = { markerShape, strokeCap, strokeJoin, strokeColor, pointStrokeColor: strokeColor, noFill };

  layer.set('baseColor', color);
  layer.set('strokeColor', strokeColor);
  layer.set('fillColor', fillColor);
  layer.set('strokeWidth', strokeWidth);
  layer.set('fillOpacity', fillOpacity);
  layer.set('noFill', noFill);
  layer.set('pointRadius', pointRadius);
  layer.set('dashPattern', dashPattern);
  layer.set('markerShape', markerShape);
  layer.set('customStyled', true);
  if (msg.opacity !== undefined) layer.setOpacity(parseFloat(msg.opacity));

  if (typeof layer._applyFastStyle === 'function') {
    layer._applyFastStyle(msg);
    if (typeof layer.changed === 'function') layer.changed();
    if (typeof map !== 'undefined' && map.render) map.render();
    return;
  }

  if (layer._vecPreRender) layer.un('prerender', layer._vecPreRender);
  if (layer._vecPostRender) layer.un('postrender', layer._vecPostRender);
  const blendMap = { normal: 'source-over', multiply: 'multiply', screen: 'screen', overlay: 'overlay', darken: 'darken', lighten: 'lighten', difference: 'difference' };
  const gco = blendMap[blendMode.toLowerCase().replace(/\s+/g, '')] || 'source-over';
  if (gco !== 'source-over') {
    layer._vecPreRender = e => { if (e.context) { e.context.save(); e.context.globalCompositeOperation = gco; } };
    layer._vecPostRender = e => { if (e.context) e.context.restore(); };
    layer.on('prerender', layer._vecPreRender);
    layer.on('postrender', layer._vecPostRender);
  }

  let lineDash = undefined;
  if (dashPattern === 'dashed' || dashPattern === 'dash') lineDash = [8, 6];
  else if (dashPattern === 'dotted' || dashPattern === 'dot') lineDash = [2, 5];
  else if (dashPattern === 'dashdot') lineDash = [8, 4, 2, 4];

  let updatedStyleFn = null;

  if (mode === 'categorized' && msg.attributeField && Array.isArray(msg.categories) && msg.categories.length > 0) {
    const catMap = new Map();
    const catNumMap = new Map();
    msg.categories.forEach(c => {
      if (c && c.value !== undefined) {
        const keyStr = String(c.value).trim().toLowerCase();
        const entry = { color: c.color || '#10B981', visible: c.visible !== false };
        catMap.set(keyStr, entry);
        const asNum = Number(keyStr);
        if (keyStr !== '' && !isNaN(asNum)) {
          catNumMap.set(asNum, entry);
        }
      }
    });
    const catCache = new Map();
    updatedStyleFn = function (feature) {
      const val = feature.get(msg.attributeField);
      const strKey = (val !== undefined && val !== null ? String(val) : '').trim().toLowerCase();
      let match = catMap.get(strKey);
      if (!match && strKey !== '') {
        const asNum = Number(strKey);
        if (!isNaN(asNum)) match = catNumMap.get(asNum);
      }
      if (!match || match.visible === false) return null;
      const geom = feature.getGeometry();
      if (!geom) return null;
      const geomType = geom.getType();
      const key = geomType + '_' + match.color + '_' + markerShape;
      let s = catCache.get(key);
      if (!s) {
        s = buildFeatureGeometryStyle(geomType, match.color, pointRadius, strokeWidth, lineDash, fillOpacity, { ...styleOpts, strokeColor: match.color });
        catCache.set(key, s);
      }
      return s;
    };
  } else if (mode === 'graduated' && msg.attributeField && Array.isArray(msg.ranges) && msg.ranges.length > 0) {
    const gradRanges = msg.ranges.map((r, idx) => ({
      min: typeof r.min === 'number' ? r.min : (parseFloat(r.min) || 0),
      max: typeof r.max === 'number' ? r.max : (parseFloat(r.max) || 0),
      color: r.color || '#3B82F6',
      visible: r.visible !== false,
      isLast: idx === msg.ranges.length - 1
    }));
    const gradCache = new Map();
    updatedStyleFn = function (feature) {
      const numVal = parseFloat(feature.get(msg.attributeField));
      if (isNaN(numVal)) return null;
      const match = gradRanges.find(r => numVal >= r.min && (r.isLast ? numVal <= r.max : numVal < r.max));
      if (!match || match.visible === false) return null;
      const geom = feature.getGeometry();
      if (!geom) return null;
      const geomType = geom.getType();
      const key = geomType + '_' + match.color + '_' + markerShape;
      let s = gradCache.get(key);
      if (!s) {
        s = buildFeatureGeometryStyle(geomType, match.color, pointRadius, strokeWidth, lineDash, fillOpacity, { ...styleOpts, strokeColor: match.color });
        gradCache.set(key, s);
      }
      return s;
    };
  } else if (mode === 'rule' && Array.isArray(msg.rules) && msg.rules.length > 0) {
    const activeRules = msg.rules.filter(r => r && r.visible !== false);
    const ruleCache = new Map();
    updatedStyleFn = function (feature) {
      const matched = activeRules.find(r => evaluateRuleExpression(feature, r.expression));
      if (!matched) return null;
      const featColor = matched.color || '#F59E0B';
      const geom = feature.getGeometry();
      if (!geom) return null;
      const geomType = geom.getType();
      const key = geomType + '_' + featColor + '_' + markerShape;
      let s = ruleCache.get(key);
      if (!s) {
        s = buildFeatureGeometryStyle(geomType, featColor, pointRadius, strokeWidth, lineDash, fillOpacity, { ...styleOpts, strokeColor: featColor });
        ruleCache.set(key, s);
      }
      return s;
    };
  } else if (mode === 'inverted') {
    const maskColor = msg.maskColor || '#1E293B';
    const maskOpacity = typeof msg.maskOpacity === 'number' ? msg.maskOpacity : 0.65;
    const src = layer.getSource && layer.getSource();
    const holes = [];
    if (src && typeof src.getFeatures === 'function') {
      src.getFeatures().forEach(f => {
        const g = f.getGeometry();
        if (!g) return;
        const t = g.getType();
        if (t === 'Polygon') { const rings = g.getCoordinates(); if (rings && rings.length > 0) holes.push(rings[0]); }
        else if (t === 'MultiPolygon') { g.getCoordinates().forEach(p => { if (p && p.length > 0) holes.push(p[0]); }); }
      });
    }
    const worldRing = [[-20037508.34, -20037508.34], [20037508.34, -20037508.34], [20037508.34, 20037508.34], [-20037508.34, 20037508.34], [-20037508.34, -20037508.34]];
    const maskGeom = holes.length > 0 ? new ol.geom.Polygon([worldRing, ...holes]) : null;
    const maskStyle = maskGeom ? new ol.style.Style({ geometry: maskGeom, fill: new ol.style.Fill({ color: toRgba(maskColor, maskOpacity) }), zIndex: 11 }) : null;
    const borderStyle = new ol.style.Style({ stroke: new ol.style.Stroke({ color: strokeColor, width: strokeWidth, lineDash: lineDash }), zIndex: 12 });
    let drewMask = false;
    updatedStyleFn = () => (maskStyle && !drewMask) ? (drewMask = true, [maskStyle, borderStyle]) : borderStyle;
    layer.on('prerender', () => { drewMask = false; });
  } else if (mode === '2.5d') {
    const roofColor = msg.roofColor || '#3B82F6';
    const wallColor = msg.wallColor || '#1E3A8A';
    const heightField = msg.heightField;
    const angleRad = ((typeof msg.angle === 'number' ? msg.angle : 70) * Math.PI) / 180.0;
    const dxFactor = Math.cos(angleRad), dyFactor = Math.sin(angleRad);
    updatedStyleFn = function (feature, resolution) {
      const geom = feature.getGeometry();
      if (!geom) return null;
      let h = heightField ? parseFloat(feature.get(heightField)) : 12;
      if (isNaN(h) || h <= 0) h = 10;
      const offsetDist = Math.min(h * 1.5, 120 * (resolution || 1));
      const roofGeom = geom.clone();
      roofGeom.translate(offsetDist * dxFactor, offsetDist * dyFactor);
      return [
        new ol.style.Style({ geometry: geom, stroke: new ol.style.Stroke({ color: wallColor, width: Math.max(1.5, strokeWidth) }), fill: new ol.style.Fill({ color: toRgba(wallColor, 0.8) }), zIndex: 10 }),
        new ol.style.Style({ geometry: roofGeom, stroke: new ol.style.Stroke({ color: '#FFFFFF', width: 1.0 }), fill: new ol.style.Fill({ color: toRgba(roofColor, Math.max(0.45, fillOpacity)) }), zIndex: 15 })
      ];
    };
  } else if (mode === 'merged') {
    const mergedFill = new ol.style.Style({ fill: new ol.style.Fill({ color: toRgba(fillColor, fillOpacity) }), zIndex: 12 });
    const mergedStroke = new ol.style.Style({ stroke: new ol.style.Stroke({ color: strokeColor, width: strokeWidth, lineJoin: strokeJoin, lineCap: strokeCap }), zIndex: 11 });
    updatedStyleFn = () => [mergedStroke, mergedFill];
  } else {
    const ptFill = noFill ? 'rgba(0,0,0,0)' : fillColor;
    const ptStyle = new ol.style.Style({ image: createPointImageStyle(markerShape, pointRadius, ptFill, strokeColor, strokeWidth), zIndex: 50 });
    const lnStyle = new ol.style.Style({ stroke: strokeWidth > 0 ? new ol.style.Stroke({ color: strokeColor, width: strokeWidth, lineDash, lineJoin: strokeJoin, lineCap: strokeCap }) : undefined, zIndex: 25 });
    const polyStyle = new ol.style.Style({
      stroke: strokeWidth > 0 ? new ol.style.Stroke({ color: strokeColor, width: strokeWidth, lineDash, lineJoin: strokeJoin, lineCap: strokeCap }) : undefined,
      fill: noFill ? undefined : new ol.style.Fill({ color: toRgba(fillColor, fillOpacity) }),
      zIndex: 12
    });
    updatedStyleFn = function (feature) {
      const geom = feature.getGeometry();
      if (!geom) return null;
      const t = geom.getType();
      return t.includes('Point') ? ptStyle : (t.includes('Line') ? lnStyle : polyStyle);
    };
  }

  const src = layer.getSource && layer.getSource();
  if (src && typeof src.getFeatures === 'function') {
    src.getFeatures().forEach(f => { delete f._cachedPointStyle; delete f._cachedLineStyle; delete f._cachedPolyStyle; });
  }
  layer._styleFn = updatedStyleFn;
  if (typeof layer.setStyle === 'function') layer.setStyle(updatedStyleFn);
  if (typeof layer.changed === 'function') layer.changed();

  // Disable/remove static WebGL overlay if present so styled OpenLayers vector layer renders cleanly
  const glLayers = map.getLayers().getArray().filter(l => l && l.get && l.get('id') === 'webgl_' + msg.id);
  let wasGlVisible = false;
  glLayers.forEach(glLayer => {
    if (glLayer.getVisible()) wasGlVisible = true;
    map.removeLayer(glLayer);
  });
  if (window.GeoStudioWebGLVector && typeof window.GeoStudioWebGLVector.removeLayer === 'function') {
    window.GeoStudioWebGLVector.removeLayer(msg.id);
  }
  if (!layer.getVisible() && wasGlVisible) {
    layer.setVisible(true);
  }
  if (msg.opacity !== undefined) layer.setOpacity(parseFloat(msg.opacity));
  if (src && typeof src.changed === 'function') src.changed();
  if (typeof layer.changed === 'function') layer.changed();
  if (typeof map !== 'undefined' && map.render) map.render();
}
