// Vector Labeling Helpers: Text Formatting, Sizing, Anchor & Heavy GeoJSON Source Builder
function formatLabelText(rawVal, cfg) {
  if (rawVal === undefined || rawVal === null) return '';
  let text = String(rawVal);
  if (!text) return '';

  if (!cfg.allowHtml) text = text.replace(/<[^>]*>/g, '');

  if (cfg.caseTransform === 'Uppercase') text = text.toUpperCase();
  else if (cfg.caseTransform === 'Lowercase') text = text.toLowerCase();
  else if (cfg.caseTransform === 'Title Case') {
    text = text.replace(/\w\S*/g, w => w.charAt(0).toUpperCase() + w.substr(1).toLowerCase());
  }

  if (cfg.wrapOnChar && cfg.wrapOnChar.length > 0) {
    text = text.split(cfg.wrapOnChar).join('\n');
  }

  const maxLen = parseInt(cfg.maxLineLength, 10) || 0;
  if (maxLen > 0) {
    const lines = [];
    text.split('\n').forEach(paragraph => {
      if (paragraph.length <= maxLen) { lines.push(paragraph); return; }
      const words = paragraph.split(/\s+/);
      let cur = '';
      words.forEach(w => {
        if (!cur) cur = w;
        else if (cur.length + 1 + w.length <= maxLen) cur += ' ' + w;
        else { lines.push(cur); cur = w; }
      });
      if (cur) lines.push(cur);
    });
    text = lines.join('\n');
  }
  return text;
}

function resolveLabelSizePx(fontSize, sizeUnit, resolution) {
  const base = parseFloat(fontSize) || 10.0;
  if (sizeUnit === 'Map Units') {
    const r = resolution > 0 ? resolution : 1;
    return Math.max(4, Math.min(96, base / r));
  }
  if (sizeUnit === 'Pixels') return Math.max(4, base);
  return Math.max(4, base * 1.333);
}

function getFeatureLabelAnchor(geom) {
  if (!geom) return null;
  const t = geom.getType();
  if (t === 'Point') return geom.getCoordinates();
  if (t === 'MultiPoint') { const c = geom.getCoordinates(); return c && c.length > 0 ? c[0] : null; }
  if (t === 'LineString') return geom.getCoordinateAt(0.5);
  if (t === 'MultiLineString') { const ls = geom.getLineStrings(); return ls && ls.length > 0 ? ls[0].getCoordinateAt(0.5) : null; }
  if (t === 'Polygon' && typeof geom.getInteriorPoint === 'function') return geom.getInteriorPoint().getCoordinates();
  if (t === 'MultiPolygon' && typeof geom.getInteriorPoints === 'function') {
    const pts = geom.getInteriorPoints().getCoordinates();
    return pts && pts.length > 0 ? pts[0] : null;
  }
  return ol.extent.getCenter(geom.getExtent());
}

function toLabelMapCoord(c, isMercator, swapLatLon) {
  if (!c || !Number.isFinite(c[0]) || !Number.isFinite(c[1])) return null;
  if (isMercator) return [c[0], c[1]];
  const lon = swapLatLon ? c[1] : c[0];
  const lat = swapLatLon ? c[0] : c[1];
  return (Math.abs(lon) <= 180 && Math.abs(lat) <= 85.06) ? ol.proj.fromLonLat([lon, lat]) : null;
}

function buildLabelSourceFromGeoJson(rawFeats) {
  const src = new ol.source.Vector();
  if (!Array.isArray(rawFeats) || rawFeats.length === 0) return src;
  let isMercator = false, swapLatLon = false;
  for (let i = 0; i < Math.min(rawFeats.length, 20); i++) {
    const g = rawFeats[i] && rawFeats[i].geometry;
    if (!g || !g.coordinates) continue;
    const c = g.type === 'Point' ? g.coordinates : (g.type === 'LineString' || g.type === 'MultiPoint' ? g.coordinates[0] :
      (g.type === 'Polygon' || g.type === 'MultiLineString' ? (g.coordinates[0] && g.coordinates[0][0]) :
      (g.type === 'MultiPolygon' && g.coordinates[0] && g.coordinates[0][0] ? g.coordinates[0][0][0] : null)));
    if (c && Number.isFinite(c[0]) && Number.isFinite(c[1])) {
      if (Math.abs(c[0]) > 180 || Math.abs(c[1]) > 180) { isMercator = true; break; }
      if ((Math.abs(c[1]) > 90 && Math.abs(c[0]) <= 90) || (c[1] > 65 && c[1] <= 98 && c[0] >= 6 && c[0] <= 38)) swapLatLon = true;
      break;
    }
  }
  const olFeats = [];
  for (let i = 0; i < rawFeats.length; i++) {
    const f = rawFeats[i];
    const g = f && f.geometry;
    if (!g || !g.coordinates) continue;
    let olGeom = null;
    if (g.type === 'Point') {
      const p = toLabelMapCoord(g.coordinates, isMercator, swapLatLon);
      if (p) olGeom = new ol.geom.Point(p);
    } else if (g.type === 'LineString' || g.type === 'MultiLineString') {
      const ring = g.type === 'LineString' ? g.coordinates : g.coordinates[0];
      if (ring && ring.length >= 2) {
        const step = ring.length > 16 ? Math.ceil(ring.length / 16) : 1;
        const pts = [];
        for (let k = 0; k < ring.length; k += step) { const p = toLabelMapCoord(ring[k], isMercator, swapLatLon); if (p) pts.push(p); }
        const last = toLabelMapCoord(ring[ring.length - 1], isMercator, swapLatLon);
        if (last && pts.length > 0) pts.push(last);
        if (pts.length >= 2) olGeom = new ol.geom.LineString(pts);
      }
    } else {
      const ring = g.type === 'MultiPoint' ? g.coordinates :
        (g.type === 'Polygon' ? g.coordinates[0] : (g.type === 'MultiPolygon' && g.coordinates[0] ? g.coordinates[0][0] : null));
      if (ring && ring.length > 0) {
        let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
        const step = ring.length > 40 ? Math.ceil(ring.length / 40) : 1;
        for (let k = 0; k < ring.length; k += step) {
          const p = toLabelMapCoord(ring[k], isMercator, swapLatLon);
          if (!p) continue;
          if (p[0] < minX) minX = p[0]; if (p[0] > maxX) maxX = p[0];
          if (p[1] < minY) minY = p[1]; if (p[1] > maxY) maxY = p[1];
        }
        if (Number.isFinite(minX)) olGeom = new ol.geom.Point([(minX + maxX) * 0.5, (minY + maxY) * 0.5]);
      }
    }
    if (olGeom) {
      const feat = new ol.Feature(olGeom);
      if (f.properties) feat.setProperties(f.properties, true);
      olFeats.push(feat);
    }
  }
  if (olFeats.length > 0) src.addFeatures(olFeats);
  return src;
}
