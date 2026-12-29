// Vector Symbology Helpers: Color, Marker Shapes, Rule Evaluator, and Initial Layer Style Builder
function toRgba(colorStr, alpha) {
  if (!colorStr) return `rgba(16, 185, 129, ${alpha})`;
  if (colorStr.startsWith('rgba')) return colorStr;
  if (colorStr.startsWith('rgb(')) return colorStr.replace('rgb(', 'rgba(').replace(')', `, ${alpha})`);
  if (colorStr.startsWith('#')) {
    let c = colorStr.substring(1);
    if (c.length === 3) c = c.split('').map(x => x + x).join('');
    if (c.length >= 6) {
      const r = parseInt(c.substring(0, 2), 16) || 0;
      const g = parseInt(c.substring(2, 4), 16) || 0;
      const b = parseInt(c.substring(4, 6), 16) || 0;
      return `rgba(${r}, ${g}, ${b}, ${alpha})`;
    }
  }
  return colorStr;
}

function createPointImageStyle(shape, radius, fillColor, strokeColor, strokeWidth) {
  const fill = new ol.style.Fill({ color: fillColor || 'rgba(0,0,0,0)' });
  const sw = typeof strokeWidth === 'number' ? strokeWidth : 1.5;
  const stroke = sw > 0 ? new ol.style.Stroke({ color: strokeColor || '#ffffff', width: sw }) : undefined;
  const r = Math.max(2, radius || 6);
  const s = (shape || 'circle').toLowerCase();
  if (s === 'square') return new ol.style.RegularShape({ fill, stroke, points: 4, radius: r * 1.15, angle: Math.PI / 4 });
  if (s === 'diamond') return new ol.style.RegularShape({ fill, stroke, points: 4, radius: r * 1.15, angle: 0 });
  if (s === 'triangle') return new ol.style.RegularShape({ fill, stroke, points: 3, radius: r * 1.2, angle: 0 });
  if (s === 'star') return new ol.style.RegularShape({ fill, stroke, points: 5, radius: r * 1.25, radius2: r * 0.55, angle: 0 });
  if (s === 'cross') return new ol.style.RegularShape({ fill, stroke, points: 4, radius: r * 1.2, radius2: 0, angle: 0 });
  return new ol.style.Circle({ radius: r, fill, stroke });
}

function buildFeatureGeometryStyle(geomType, featColor, pointRadius, strokeWidth, lineDash, fillOpacity, opts) {
  const o = opts || {};
  const sColor = o.strokeColor || featColor;
  const sCap = o.strokeCap || 'round';
  const sJoin = o.strokeJoin || 'round';
  const markerShape = o.markerShape || 'circle';
  const noFill = !!o.noFill || fillOpacity <= 0;

  if (geomType.includes('Point')) {
    return new ol.style.Style({
      image: createPointImageStyle(markerShape, pointRadius, noFill ? 'rgba(0,0,0,0)' : featColor, o.pointStrokeColor || '#ffffff', strokeWidth),
      zIndex: 50
    });
  }
  if (geomType.includes('Line')) {
    return new ol.style.Style({
      stroke: strokeWidth > 0 ? new ol.style.Stroke({ color: featColor, width: strokeWidth, lineDash: lineDash, lineJoin: sJoin, lineCap: sCap }) : undefined,
      zIndex: 25
    });
  }
  return new ol.style.Style({
    stroke: strokeWidth > 0 ? new ol.style.Stroke({ color: sColor, width: strokeWidth, lineDash: lineDash, lineJoin: sJoin, lineCap: sCap }) : undefined,
    fill: noFill ? undefined : new ol.style.Fill({ color: toRgba(featColor, fillOpacity) }),
    zIndex: 12
  });
}

function evaluateRuleClause(feature, clause) {
  const trimmed = (clause || '').trim();
  if (!trimmed) return false;
  if (trimmed.toUpperCase() === 'ELSE' || trimmed === '*') return true;

  const likeMatch = trimmed.match(/^["']?([a-zA-Z0-9_.\- ]+?)["']?\s+LIKE\s+['"](.+?)['"]$/i);
  if (likeMatch) {
    const raw = feature.get(likeMatch[1].trim());
    if (raw === undefined || raw === null) return false;
    const pat = '^' + likeMatch[2].replace(/[.*+?^${}()|[\]\\]/g, '\\$&').replace(/%/g, '.*').replace(/_/g, '.') + '$';
    return new RegExp(pat, 'i').test(String(raw));
  }

  const cmpMatch = trimmed.match(/^["']?([a-zA-Z0-9_.\- ]+?)["']?\s*(>=|<=|!=|<>|==|=|>|<)\s*(.+)$/);
  if (!cmpMatch) return false;

  const fieldName = cmpMatch[1].trim();
  const op = cmpMatch[2];
  let rhsRaw = cmpMatch[3].trim();
  if ((rhsRaw.startsWith("'") && rhsRaw.endsWith("'")) || (rhsRaw.startsWith('"') && rhsRaw.endsWith('"'))) {
    rhsRaw = rhsRaw.slice(1, -1);
  }

  const lhsRaw = feature.get(fieldName);
  if (lhsRaw === undefined || lhsRaw === null) return false;

  const lhsNum = Number(lhsRaw);
  const rhsNum = Number(rhsRaw);
  const bothNumeric = !isNaN(lhsNum) && !isNaN(rhsNum) && rhsRaw !== '';

  if (bothNumeric) {
    switch (op) {
      case '=': case '==': return lhsNum === rhsNum;
      case '!=': case '<>': return lhsNum !== rhsNum;
      case '>': return lhsNum > rhsNum;
      case '>=': return lhsNum >= rhsNum;
      case '<': return lhsNum < rhsNum;
      case '<=': return lhsNum <= rhsNum;
    }
  } else {
    const ls = String(lhsRaw).toLowerCase();
    const rs = rhsRaw.toLowerCase();
    switch (op) {
      case '=': case '==': return ls === rs;
      case '!=': case '<>': return ls !== rs;
      case '>': return ls > rs;
      case '>=': return ls >= rs;
      case '<': return ls < rs;
      case '<=': return ls <= rs;
    }
  }
  return false;
}

function evaluateRuleExpression(feature, expr) {
  const s = (expr || '').trim();
  if (!s) return false;
  if (s.toUpperCase() === 'ELSE' || s === '*') return true;
  const orParts = s.split(/\s+OR\s+/i);
  return orParts.some(orPart => orPart.split(/\s+AND\s+/i).every(andPart => evaluateRuleClause(feature, andPart)));
}

function createInitialVectorStyleFn(baseColor, isContour, intervalVal) {
  const indexStroke = new ol.style.Stroke({ color: '#78350F', width: 2.4, lineJoin: 'round', lineCap: 'round' });
  const intermediateStroke = new ol.style.Stroke({ color: baseColor, width: 1.2, lineJoin: 'round', lineCap: 'round' });
  const indexBaseStyle = new ol.style.Style({ stroke: indexStroke });
  const intermediateStyle = new ol.style.Style({ stroke: intermediateStroke });
  const featureStyleCache = new Map();
  const labelCache = new Map();
  const rawInterval = parseFloat(intervalVal) || 10;
  const indexStep = rawInterval <= 1 ? 5 : (rawInterval <= 2 ? 10 : (rawInterval <= 5 ? 25 : (rawInterval <= 10 ? 50 : rawInterval * 5)));

  return function (feature, resolution) {
    const geom = feature.getGeometry();
    if (!geom) return null;
    const geomType = geom.getType();

    if ((isContour || (geomType.includes('Line') && feature.get('ELEV') !== undefined)) && !geomType.includes('Point')) {
      const elev = feature.get('ELEV');
      if (elev === undefined || elev === null) return intermediateStyle;
      const elevNum = Math.round(Number(elev) * 10) / 10;
      const isIndex = (Math.abs(elevNum % indexStep) < 0.05) || (Math.abs(elevNum % 5) < 0.05);
      const lineLen = geom.getLength ? geom.getLength() : 0;
      const screenLen = resolution > 0 ? (lineLen / resolution) : 0;
      const showLabel = (isIndex && screenLen > 70 && resolution < 50) || (!isIndex && screenLen > 180 && resolution < 4);
      if (showLabel) {
        const cacheKey = (isIndex ? 'idx_' : 'int_') + elevNum;
        let cached = labelCache.get(cacheKey);
        if (!cached) {
          cached = new ol.style.Style({
            stroke: isIndex ? indexStroke : intermediateStroke,
            text: new ol.style.Text({
              text: elevNum + ' m',
              font: isIndex ? 'bold 11px Inter, -apple-system, sans-serif' : '10px Inter, -apple-system, sans-serif',
              fill: new ol.style.Fill({ color: isIndex ? '#451a03' : '#7c2d12' }),
              stroke: new ol.style.Stroke({ color: '#ffffff', width: 2.5 }),
              placement: 'line', repeat: 1000, overflow: false, maxAngle: Math.PI / 4
            })
          });
          labelCache.set(cacheKey, cached);
        }
        return cached;
      }
      return isIndex ? indexBaseStyle : intermediateStyle;
    }

    if (geomType.includes('Point')) {
      if (feature._cachedPointStyle) return feature._cachedPointStyle;
      const featColor = feature.get('color') || baseColor;
      let s = featureStyleCache.get('pt_' + featColor);
      if (!s) {
        s = new ol.style.Style({ image: new ol.style.Circle({ radius: 6, fill: new ol.style.Fill({ color: featColor }), stroke: new ol.style.Stroke({ color: '#ffffff', width: 2.0 }) }), zIndex: 50 });
        featureStyleCache.set('pt_' + featColor, s);
      }
      feature._cachedPointStyle = s;
      return s;
    }

    if (!geomType.includes('Point') && resolution > 1.2) {
      const ext = geom.getExtent();
      if (((ext[2] - ext[0]) / resolution) < 0.9 && ((ext[3] - ext[1]) / resolution) < 0.9) return null;
    }

    if (geomType.includes('Line')) {
      if (feature._cachedLineStyle) return feature._cachedLineStyle;
      const strokeColor = feature.get('strokeColor') || feature.get('color') || baseColor || '#1d4ed8';
      const strokeWidth = Math.max(2.0, parseFloat(feature.get('strokeWidth')) || 2.4);
      const lineKey = 'ln_' + strokeColor + '_' + strokeWidth;
      let s = featureStyleCache.get(lineKey);
      if (!s) {
        s = new ol.style.Style({ stroke: new ol.style.Stroke({ color: strokeColor, width: strokeWidth, lineJoin: 'round', lineCap: 'round' }), zIndex: 25 });
        featureStyleCache.set(lineKey, s);
      }
      feature._cachedLineStyle = s;
      return s;
    }

    if (feature._cachedPolyStyle) return feature._cachedPolyStyle;
    const featColor = feature.get('fillColor') || feature.get('color') || baseColor;
    const strokeColor = feature.get('strokeColor') || '#0f172a';
    const strokeWidth = parseFloat(feature.get('strokeWidth')) || 1.2;
    const polyKey = 'poly_' + featColor + '_' + strokeColor + '_' + strokeWidth;
    let s = featureStyleCache.get(polyKey);
    if (!s) {
      s = new ol.style.Style({
        stroke: new ol.style.Stroke({ color: strokeColor, width: strokeWidth, lineJoin: 'round', lineCap: 'round' }),
        fill: new ol.style.Fill({ color: featColor }),
        zIndex: 12
      });
      featureStyleCache.set(polyKey, s);
    }
    feature._cachedPolyStyle = s;
    return s;
  };
}
