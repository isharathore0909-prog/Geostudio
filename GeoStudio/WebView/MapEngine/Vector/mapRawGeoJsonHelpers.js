// Raw GeoJSON Feature Conversion & Extent Intersection Helpers
window.geoStudioRawFeatureToOlFeature = function (rawFeat, layer, viewProj) {
  if (!rawFeat || !rawFeat.geometry) return null;
  const swapLatLon = !!(layer && layer.get && layer.get('swapLatLon'));
  const isMercatorInput = !!(layer && layer.get && layer.get('isMercatorInput'));
  const proj = viewProj || (typeof mapView !== 'undefined' ? mapView.getProjection() : 'EPSG:3857');
  const fmt = new ol.format.GeoJSON();

  let featToRead = rawFeat;
  if (swapLatLon && !isMercatorInput) {
    const swapCoords = (coords) => {
      if (!Array.isArray(coords)) return coords;
      if (typeof coords[0] === 'number' && typeof coords[1] === 'number') {
        return coords.length > 2 ? [coords[1], coords[0], coords[2]] : [coords[1], coords[0]];
      }
      return coords.map(swapCoords);
    };
    const swapGeom = (g) => {
      if (!g) return g;
      if (g.type === 'GeometryCollection' && Array.isArray(g.geometries)) {
        return Object.assign({}, g, { geometries: g.geometries.map(swapGeom) });
      }
      return Object.assign({}, g, { coordinates: swapCoords(g.coordinates) });
    };
    featToRead = Object.assign({}, rawFeat, { geometry: swapGeom(rawFeat.geometry) });
  }

  try {
    return fmt.readFeature(featToRead, {
      dataProjection: isMercatorInput ? proj : 'EPSG:4326',
      featureProjection: proj
    });
  } catch (e) {
    return null;
  }
};

window.geoStudioRawGeomIntersectsExtent = function (rawGeom, targetExtent, layer) {
  if (!rawGeom || !targetExtent) return false;
  const swapLatLon = !!(layer && layer.get && layer.get('swapLatLon'));
  const isMercatorInput = !!(layer && layer.get && layer.get('isMercatorInput'));
  let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;

  const visit = (coords) => {
    if (!Array.isArray(coords)) return;
    if (typeof coords[0] === 'number' && typeof coords[1] === 'number') {
      let x = coords[0], y = coords[1];
      if (!isMercatorInput) {
        const lon = swapLatLon ? y : x;
        const lat = swapLatLon ? x : y;
        if (Math.abs(lon) > 180 || Math.abs(lat) > 85.06) return;
        const p = ol.proj.fromLonLat([lon, lat]);
        x = p[0]; y = p[1];
      }
      if (x < minX) minX = x;
      if (x > maxX) maxX = x;
      if (y < minY) minY = y;
      if (y > maxY) maxY = y;
      return;
    }
    for (let i = 0; i < coords.length; i++) visit(coords[i]);
  };

  const visitGeom = (g) => {
    if (!g) return;
    if (g.type === 'GeometryCollection' && Array.isArray(g.geometries)) {
      for (let i = 0; i < g.geometries.length; i++) visitGeom(g.geometries[i]);
    } else if (g.coordinates) {
      visit(g.coordinates);
    }
  };

  visitGeom(rawGeom);
  if (!Number.isFinite(minX)) return false;
  return (targetExtent[0] <= maxX && targetExtent[2] >= minX &&
          targetExtent[1] <= maxY && targetExtent[3] >= minY);
};
