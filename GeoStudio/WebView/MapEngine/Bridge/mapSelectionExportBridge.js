window.geoStudioGetSelectionCount = function (layerId) {
  if (typeof selectionSource === 'undefined') return 0;
  const feats = selectionSource.getFeatures();
  if (!feats || feats.length === 0) return 0;
  if (!layerId) return feats.length;
  let count = 0;
  for (let i = 0; i < feats.length; i++) {
    const sid = feats[i].get('_sourceLayerId');
    if (!sid || sid === layerId || sid === 'vector_' + layerId) count++;
  }
  return count;
};

window.geoStudioGetSelectedGeoJson = function (layerId) {
  if (typeof selectionSource === 'undefined' || typeof mapView === 'undefined') return '';
  const feats = selectionSource.getFeatures();
  if (!feats || feats.length === 0) return '';
  const filtered = [];
  for (let i = 0; i < feats.length; i++) {
    const sid = feats[i].get('_sourceLayerId');
    if (!layerId || !sid || sid === layerId || sid === 'vector_' + layerId) {
      const clone = feats[i].clone();
      clone.unset('_sourceLayerId');
      filtered.push(clone);
    }
  }
  if (filtered.length === 0) return '';
  const fmt = new ol.format.GeoJSON();
  return fmt.writeFeatures(filtered, {
    dataProjection: 'EPSG:4326',
    featureProjection: mapView.getProjection()
  });
};

window.geoStudioGetLayerGeoJson = function (layerId) {
  if (typeof map === 'undefined' || typeof mapView === 'undefined') return '';
  const target = map.getLayers().getArray().find(l =>
    l && l.get && (l.get('id') === layerId || l.get('id') === 'vector_' + layerId)
  );
  if (!target) return '';
  const src = target.getSource ? target.getSource() : null;
  if (src && src.getFeatures) {
    const feats = src.getFeatures();
    if (!feats || feats.length === 0) return '';
    const fmt = new ol.format.GeoJSON();
    return fmt.writeFeatures(feats, {
      dataProjection: 'EPSG:4326',
      featureProjection: mapView.getProjection()
    });
  }
  const raw = target.get('rawGeoJsonFeatures');
  if (Array.isArray(raw) && raw.length > 0) {
    return JSON.stringify({ type: 'FeatureCollection', features: raw });
  }
  return '';
};

window.geoStudioGetMapExtent4326 = function () {
  if (typeof map === 'undefined' || typeof mapView === 'undefined') return null;
  const extent = mapView.calculateExtent(map.getSize());
  return ol.proj.transformExtent(extent, mapView.getProjection(), 'EPSG:4326');
};
