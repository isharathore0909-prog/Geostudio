// GeoStudio Multi-Viewer Engine: N synchronized side-by-side / grid map panes
(function () {
  'use strict';

  let isMultiViewerActive = false;
  let mvCount = 2;
  let mvLayoutMode = 'auto'; // 'auto' | 'row'
  let mvMaximizedPaneId = null;
  let mvNextPaneUid = 1;
  let mvPanes = []; // { uid, el, mapEl, olMap, view, linked, selectedIds: Set<string>, pcCanvas, pcCtx, crosshairEl, layersBtn, menuEl, badgeEl, emptyEl }
  let mvHostLayers = []; // [{ id, name, type }] synced from WPF MainWindow.Layers
  let mvInitialized = false;
  let mvOpenMenuPaneUid = null;

  function ensureContainer() {
    if (mvInitialized) return document.getElementById('multiViewerContainer');
    mvInitialized = true;

    const container = document.createElement('div');
    container.id = 'multiViewerContainer';
    container.className = 'mv-container';
    container.style.display = 'none';

    container.innerHTML = `
      <div class="mv-toolbar" id="mvToolbar">
        <div class="mv-toolbar-left">
          <span class="mv-brand">⊞ Multi-Viewer</span>
          <div class="mv-count-group" title="Number of viewers (N)">
            <button type="button" class="mv-btn mv-btn-icon" id="mvBtnDec" title="Decrease viewers">−</button>
            <input type="number" id="mvCountInput" class="mv-count-input" min="1" max="25" value="2" title="Enter number of viewers (N)" />
            <button type="button" class="mv-btn mv-btn-icon" id="mvBtnInc" title="Increase viewers">+</button>
          </div>
          <div class="mv-presets">
            <button type="button" class="mv-btn mv-preset" data-n="2">2</button>
            <button type="button" class="mv-btn mv-preset" data-n="3">3</button>
            <button type="button" class="mv-btn mv-preset" data-n="4">4</button>
            <button type="button" class="mv-btn mv-preset" data-n="6">6</button>
          </div>
          <button type="button" class="mv-btn" id="mvBtnLayout" title="Toggle Auto Grid vs Side-by-Side Row">Grid: Auto</button>
        </div>
        <div class="mv-toolbar-right">
          <button type="button" class="mv-btn mv-btn-danger" id="mvBtnExit" title="Exit Multi-Viewer">✕ Exit</button>
        </div>
      </div>
      <div class="mv-grid" id="mvGrid"></div>
    `;

    document.body.appendChild(container);

    const input = document.getElementById('mvCountInput');
    document.getElementById('mvBtnDec').onclick = () => setViewerCount(mvCount - 1);
    document.getElementById('mvBtnInc').onclick = () => setViewerCount(mvCount + 1);
    input.onchange = () => {
      const val = parseInt(input.value, 10);
      if (!isNaN(val) && val >= 1) setViewerCount(val);
      else input.value = String(mvCount);
    };
    input.onkeydown = (e) => {
      if (e.key === 'Enter') {
        const val = parseInt(input.value, 10);
        if (!isNaN(val) && val >= 1) setViewerCount(val);
      }
    };

    container.querySelectorAll('.mv-preset').forEach(btn => {
      btn.onclick = () => {
        const n = parseInt(btn.getAttribute('data-n'), 10);
        if (!isNaN(n)) setViewerCount(n);
      };
    });

    document.getElementById('mvBtnLayout').onclick = () => {
      mvLayoutMode = mvLayoutMode === 'auto' ? 'row' : 'auto';
      updateToolbarState();
      applyGridLayout();
    };

    document.getElementById('mvBtnExit').onclick = () => toggleMultiViewer(false);

    document.addEventListener('pointerdown', (e) => {
      if (mvOpenMenuPaneUid === null) return;
      if (!e.target.closest('.mv-layer-dropdown')) {
        closeAllMenus();
      }
    });

    window.addEventListener('resize', () => {
      if (!isMultiViewerActive) return;
      mvPanes.forEach(p => {
        if (p.olMap) p.olMap.updateSize();
      });
    });

    return container;
  }

  function closeAllMenus() {
    mvOpenMenuPaneUid = null;
    mvPanes.forEach(p => {
      if (p.menuEl) p.menuEl.style.display = 'none';
    });
  }

  function updateToolbarState() {
    const input = document.getElementById('mvCountInput');
    if (input) input.value = String(mvCount);
    const layoutBtn = document.getElementById('mvBtnLayout');
    if (layoutBtn) layoutBtn.textContent = mvLayoutMode === 'row' ? 'Layout: Row (1×N)' : 'Layout: Auto Grid';
    document.querySelectorAll('.mv-preset').forEach(btn => {
      const n = parseInt(btn.getAttribute('data-n'), 10);
      btn.classList.toggle('active', n === mvCount);
    });
  }

  function applyGridLayout() {
    const grid = document.getElementById('mvGrid');
    if (!grid) return;

    if (mvMaximizedPaneId !== null) {
      grid.style.gridTemplateColumns = '1fr';
      grid.style.gridTemplateRows = '1fr';
      mvPanes.forEach(p => {
        p.el.style.display = p.uid === mvMaximizedPaneId ? 'flex' : 'none';
      });
    } else {
      mvPanes.forEach(p => { p.el.style.display = 'flex'; });
      const n = Math.max(1, mvPanes.length);
      let cols, rows;
      if (mvLayoutMode === 'row') {
        cols = n;
        rows = 1;
      } else {
        cols = Math.ceil(Math.sqrt(n));
        rows = Math.ceil(n / cols);
      }
      grid.style.gridTemplateColumns = `repeat(${cols}, minmax(0, 1fr))`;
      grid.style.gridTemplateRows = `repeat(${rows}, minmax(0, 1fr))`;
    }

    requestAnimationFrame(() => {
      mvPanes.forEach(p => {
        if (p.olMap) p.olMap.updateSize();
      });
    });
  }

  function getAvailableLayers() {
    const seen = new Set();
    const result = [];

    // 1. Prefer host-synced layer list (preserves MainWindow.Layers order and exact names/types)
    if (Array.isArray(mvHostLayers) && mvHostLayers.length > 0) {
      mvHostLayers.forEach(l => {
        if (!l || !l.id || seen.has(l.id)) return;
        seen.add(l.id);
        result.push({ id: l.id, name: l.name || l.id, type: l.type || 'Layer' });
      });
    }

    // 2. Fallback / supplement from live OpenLayers map layers
    if (typeof map !== 'undefined' && map) {
      map.getLayers().getArray().forEach(l => {
        if (!l || !l.get) return;
        let lid = l.get('id') || '';
        if (!lid) return;
        if (lid === 'raster_layers' || lid === 'elevation_profile_layer' || lid === 'hires_viewport_layer' || lid === 'raster_hires_layer') return;
        if (lid.startsWith('raster_img_')) lid = lid.substring('raster_img_'.length);
        else if (lid.startsWith('vector_') && lid !== 'vector_active') lid = lid.substring('vector_'.length);
        if (seen.has(lid)) return;

        // Skip empty internal helper layers
        if (lid === 'vector_active' && l.getSource && l.getSource().getFeatures().length === 0) return;

        seen.add(lid);
        result.push({
          id: lid,
          name: l.get('name') || lid,
          type: l.get('type') || 'Layer'
        });
      });
    }

    // 3. Supplement from WebGL vector registry
    if (window.GeoStudioWebGLVector && typeof window.GeoStudioWebGLVector.getLayerIds === 'function') {
      window.GeoStudioWebGLVector.getLayerIds().forEach(id => {
        if (!seen.has(id)) {
          seen.add(id);
          result.push({ id, name: id, type: 'Vector' });
        }
      });
    }

    // 4. Supplement from PointCloud
    if (typeof activePointCloudId !== 'undefined' && activePointCloudId && !seen.has(activePointCloudId)) {
      seen.add(activePointCloudId);
      result.push({ id: activePointCloudId, name: 'Point Cloud', type: 'PointCloud' });
    }

    return result;
  }

  function findMainLayerForId(layerId) {
    if (typeof map === 'undefined' || !map) return null;
    const layers = map.getLayers().getArray();
    for (let i = 0; i < layers.length; i++) {
      const l = layers[i];
      if (!l || !l.get) continue;
      const lid = l.get('id') || '';
      if (lid === layerId || lid === 'raster_img_' + layerId || lid === 'vector_' + layerId) {
        return l;
      }
    }
    return null;
  }

  function buildClonedOlLayer(layerMeta, zIndex) {
    const id = layerMeta.id;
    const mainLayer = findMainLayerForId(id);

    if (mainLayer && mainLayer instanceof ol.layer.Image) {
      return new ol.layer.Image({
        source: mainLayer.getSource(),
        opacity: mainLayer.getOpacity(),
        visible: true,
        zIndex
      });
    }

    if (mainLayer && mainLayer instanceof ol.layer.Vector) {
      return new ol.layer.Vector({
        source: mainLayer.getSource(),
        style: mainLayer.getStyle(),
        opacity: mainLayer.getOpacity(),
        visible: true,
        zIndex
      });
    }

    if (mainLayer && typeof mainLayer.getSource === 'function' && mainLayer.getSource()) {
      if (mainLayer instanceof ol.layer.Tile) {
        return new ol.layer.Tile({
          source: mainLayer.getSource(),
          opacity: mainLayer.getOpacity(),
          visible: true,
          zIndex
        });
      }
    }

    return null;
  }

  function syncPaneMapLayers(pane) {
    if (!pane || !pane.olMap) return;

    // Remove all existing layers from this pane's olMap
    const existing = pane.olMap.getLayers().getArray().slice();
    existing.forEach(l => pane.olMap.removeLayer(l));

    const available = getAvailableLayers();
    const total = available.length;
    const webGlIds = new Set();
    let includePointCloud = false;
    let pointCloudZ = 18;
    let maxWebGlZ = 15;

    available.forEach((meta, idx) => {
      if (!pane.selectedIds.has(meta.id)) return;
      const z = 10 + (total - 1 - idx) * 10;

      if (meta.type === 'PointCloud' || (typeof activePointCloudId !== 'undefined' && meta.id === activePointCloudId)) {
        includePointCloud = true;
        pointCloudZ = z;
        return;
      }

      if (window.GeoStudioWebGLVector && window.GeoStudioWebGLVector.hasLayer(meta.id)) {
        webGlIds.add(meta.id);
        if (z > maxWebGlZ) maxWebGlZ = z;
      }

      const cloned = buildClonedOlLayer(meta, z);
      if (cloned) {
        pane.olMap.addLayer(cloned);
      }

      // Include high-res raster viewport layer if this is the active raster
      if (typeof activeRasterInfo !== 'undefined' && activeRasterInfo && activeRasterInfo.id === meta.id &&
          typeof hiresRasterLayer !== 'undefined' && hiresRasterLayer && hiresRasterLayer.getSource()) {
        pane.olMap.addLayer(new ol.layer.Image({
          source: hiresRasterLayer.getSource(),
          opacity: hiresRasterLayer.getOpacity(),
          visible: true,
          zIndex: z + 1
        }));
      }
    });

    if (webGlIds.size > 0 && window.GeoStudioWebGLVector && typeof window.GeoStudioWebGLVector.createPaneLayer === 'function') {
      const glLayer = window.GeoStudioWebGLVector.createPaneLayer(() => webGlIds);
      glLayer.setZIndex(maxWebGlZ);
      pane.olMap.addLayer(glLayer);
    }

    if (includePointCloud && typeof renderPointCloud === 'function') {
      const pcLayer = new ol.layer.Layer({
        render: function () {
          renderPointCloud(pane.olMap, pane.pcCanvas, pane.pcCtx, true);
          return pane.pcCanvas;
        },
        zIndex: pointCloudZ
      });
      pane.olMap.addLayer(pcLayer);
    }

    // Update UI indicators
    if (pane.badgeEl) {
      pane.badgeEl.textContent = pane.selectedIds.size > 0 ? `${pane.selectedIds.size} selected` : 'Empty';
    }
    if (pane.emptyEl) {
      pane.emptyEl.style.display = pane.selectedIds.size === 0 ? 'flex' : 'none';
    }

    pane.olMap.render();
  }

  function renderPaneLayerMenu(pane) {
    if (!pane || !pane.menuEl) return;
    const available = getAvailableLayers();

    if (available.length === 0) {
      pane.menuEl.innerHTML = `<div class="mv-menu-empty">No layers loaded in workspace</div>`;
      return;
    }

    let html = `
      <div class="mv-menu-actions">
        <button type="button" class="mv-menu-action" data-act="all">Select All</button>
        <button type="button" class="mv-menu-action" data-act="clear">Clear</button>
      </div>
      <div class="mv-menu-list">
    `;

    available.forEach(l => {
      const checked = pane.selectedIds.has(l.id) ? 'checked' : '';
      const safeName = String(l.name || l.id).replace(/</g, '&lt;').replace(/>/g, '&gt;');
      const safeType = String(l.type || 'Layer').replace(/</g, '&lt;');
      html += `
        <label class="mv-menu-item">
          <input type="checkbox" value="${String(l.id).replace(/"/g, '&quot;')}" ${checked} />
          <span class="mv-menu-name" title="${safeName}">${safeName}</span>
          <span class="mv-type-badge mv-type-${safeType.toLowerCase()}">${safeType}</span>
        </label>
      `;
    });
    html += `</div>`;
    pane.menuEl.innerHTML = html;

    pane.menuEl.querySelectorAll('input[type="checkbox"]').forEach(cb => {
      cb.onchange = () => {
        if (cb.checked) pane.selectedIds.add(cb.value);
        else pane.selectedIds.delete(cb.value);
        syncPaneMapLayers(pane);
      };
    });

    pane.menuEl.querySelectorAll('.mv-menu-action').forEach(btn => {
      btn.onclick = (e) => {
        e.stopPropagation();
        const act = btn.getAttribute('data-act');
        if (act === 'all') available.forEach(l => pane.selectedIds.add(l.id));
        else pane.selectedIds.clear();
        renderPaneLayerMenu(pane);
        syncPaneMapLayers(pane);
      };
    });
  }

  function broadcastCrosshair(sourcePane, coordinate) {
    mvPanes.forEach(p => {
      if (!p.crosshairEl) return;
      if (!coordinate || p.uid === sourcePane.uid || !p.olMap) {
        p.crosshairEl.style.display = 'none';
        return;
      }
      const px = p.olMap.getPixelFromCoordinate(coordinate);
      if (!px || px[0] < 0 || px[1] < 0) {
        p.crosshairEl.style.display = 'none';
        return;
      }
      p.crosshairEl.style.left = px[0] + 'px';
      p.crosshairEl.style.top = px[1] + 'px';
      p.crosshairEl.style.display = 'block';
    });
  }

  function createPane(index) {
    const uid = mvNextPaneUid++;
    const el = document.createElement('div');
    el.className = 'mv-pane';
    el.innerHTML = `
      <div class="mv-pane-header">
        <div class="mv-pane-title-group">
          <span class="mv-pane-title">Viewer ${index + 1}</span>
          <span class="mv-pane-badge">Empty</span>
        </div>
        <div class="mv-pane-controls">
          <div class="mv-layer-dropdown">
            <button type="button" class="mv-btn mv-btn-sm mv-layers-btn">Layers ▾</button>
            <div class="mv-layer-menu" style="display:none;"></div>
          </div>
          <button type="button" class="mv-btn mv-btn-sm mv-link-btn active" title="View Synced (click to unlink)">🔗</button>
          <button type="button" class="mv-btn mv-btn-sm mv-max-btn" title="Maximize / Restore">⛶</button>
          <button type="button" class="mv-btn mv-btn-sm mv-close-btn" title="Remove Viewer">✕</button>
        </div>
      </div>
      <div class="mv-pane-body">
        <div class="mv-pane-map"></div>
        <div class="mv-empty-hint">
          <span>No layers selected — click <b>Layers ▾</b> above to choose layers</span>
        </div>
        <div class="mv-crosshair" style="display:none;"></div>
      </div>
    `;

    const mapEl = el.querySelector('.mv-pane-map');
    const pcCanvas = document.createElement('canvas');
    pcCanvas.style.position = 'absolute';
    pcCanvas.style.left = '0';
    pcCanvas.style.top = '0';
    pcCanvas.style.width = '100%';
    pcCanvas.style.height = '100%';
    pcCanvas.style.pointerEvents = 'none';
    const pcCtx = pcCanvas.getContext('2d');

    const olMap = new ol.Map({
      target: mapEl,
      layers: [],
      view: mapView,
      controls: ol.control.defaults.defaults({ attribution: false, zoom: false, rotate: false }).extend([
        new ol.control.ScaleLine({ units: 'metric' })
      ]),
      interactions: ol.interaction.defaults.defaults({ mouseWheelZoom: false }).extend([
        new ol.interaction.MouseWheelZoom({ duration: 0, constrainResolution: true, timeout: 90 })
      ])
    });

    const pane = {
      uid,
      el,
      mapEl,
      olMap,
      view: mapView,
      linked: true,
      selectedIds: new Set(), // Empty by default
      pcCanvas,
      pcCtx,
      crosshairEl: el.querySelector('.mv-crosshair'),
      layersBtn: el.querySelector('.mv-layers-btn'),
      menuEl: el.querySelector('.mv-layer-menu'),
      badgeEl: el.querySelector('.mv-pane-badge'),
      emptyEl: el.querySelector('.mv-empty-hint'),
      titleEl: el.querySelector('.mv-pane-title'),
      linkBtn: el.querySelector('.mv-link-btn'),
      maxBtn: el.querySelector('.mv-max-btn'),
      closeBtn: el.querySelector('.mv-close-btn')
    };

    pane.layersBtn.onclick = (e) => {
      e.stopPropagation();
      const willOpen = pane.menuEl.style.display === 'none';
      closeAllMenus();
      if (willOpen) {
        renderPaneLayerMenu(pane);
        pane.menuEl.style.display = 'flex';
        mvOpenMenuPaneUid = pane.uid;
      }
    };

    pane.linkBtn.onclick = () => {
      pane.linked = !pane.linked;
      pane.linkBtn.classList.toggle('active', pane.linked);
      if (pane.linked) {
        pane.view = mapView;
        pane.olMap.setView(mapView);
        pane.linkBtn.title = 'View Synced (click to unlink)';
      } else {
        pane.view = new ol.View({
          center: mapView.getCenter(),
          zoom: mapView.getZoom(),
          maxZoom: 22,
          constrainResolution: true,
          smoothResolutionConstraint: false
        });
        pane.olMap.setView(pane.view);
        pane.linkBtn.title = 'View Unlinked (click to sync)';
      }
    };

    pane.maxBtn.onclick = () => {
      mvMaximizedPaneId = mvMaximizedPaneId === pane.uid ? null : pane.uid;
      pane.maxBtn.classList.toggle('active', mvMaximizedPaneId === pane.uid);
      applyGridLayout();
    };

    pane.closeBtn.onclick = () => {
      if (mvPanes.length <= 1) return;
      removePane(pane.uid);
    };

    olMap.on('pointermove', (evt) => {
      if (evt.dragging) return;
      broadcastCrosshair(pane, evt.coordinate);
    });
    mapEl.addEventListener('mouseleave', () => {
      mvPanes.forEach(p => { if (p.crosshairEl) p.crosshairEl.style.display = 'none'; });
    });

    return pane;
  }

  function removePane(uid) {
    const idx = mvPanes.findIndex(p => p.uid === uid);
    if (idx < 0) return;
    const [pane] = mvPanes.splice(idx, 1);
    if (mvMaximizedPaneId === uid) mvMaximizedPaneId = null;
    if (pane.olMap) pane.olMap.setTarget(null);
    if (pane.el && pane.el.parentNode) pane.el.parentNode.removeChild(pane.el);
    mvCount = mvPanes.length;
    renumberPanes();
    updateToolbarState();
    applyGridLayout();
  }

  function renumberPanes() {
    mvPanes.forEach((p, idx) => {
      if (p.titleEl) p.titleEl.textContent = `Viewer ${idx + 1}`;
      if (p.closeBtn) p.closeBtn.disabled = mvPanes.length <= 1;
    });
  }

  function setViewerCount(newCount) {
    const n = Math.max(1, Math.min(25, Number(newCount) || 2));
    mvCount = n;
    const grid = document.getElementById('mvGrid');
    if (!grid) return;

    while (mvPanes.length < n) {
      const p = createPane(mvPanes.length);
      mvPanes.push(p);
      grid.appendChild(p.el);
      syncPaneMapLayers(p);
    }
    while (mvPanes.length > n) {
      const p = mvPanes.pop();
      if (mvMaximizedPaneId === p.uid) mvMaximizedPaneId = null;
      if (p.olMap) p.olMap.setTarget(null);
      if (p.el && p.el.parentNode) p.el.parentNode.removeChild(p.el);
    }

    renumberPanes();
    updateToolbarState();
    applyGridLayout();
  }

  function toggleMultiViewer(forceState, count) {
    const container = ensureContainer();
    const nextState = typeof forceState === 'boolean' ? forceState : !isMultiViewerActive;
    if (typeof count === 'number' && count >= 1) mvCount = count;

    isMultiViewerActive = nextState;
    const mapEl = document.getElementById('map');

    if (isMultiViewerActive) {
      if (typeof isSwipeActive !== 'undefined' && isSwipeActive && typeof toggleSwipe === 'function') {
        toggleSwipe(false);
      }
      if (mapEl) mapEl.style.visibility = 'hidden';
      container.style.display = 'flex';
      setViewerCount(mvCount);
    } else {
      closeAllMenus();
      mvMaximizedPaneId = null;
      container.style.display = 'none';
      if (mapEl) mapEl.style.visibility = 'visible';
      if (typeof map !== 'undefined' && map) {
        map.updateSize();
        map.render();
      }
    }
  }

  function syncHostLayers(layers) {
    mvHostLayers = Array.isArray(layers) ? layers : [];
    if (!isMultiViewerActive) return;
    mvPanes.forEach(p => {
      syncPaneMapLayers(p);
      if (mvOpenMenuPaneUid === p.uid) renderPaneLayerMenu(p);
    });
  }

  function refreshAllPanes() {
    if (!isMultiViewerActive) return;
    mvPanes.forEach(p => syncPaneMapLayers(p));
  }

  window.toggleMultiViewer = toggleMultiViewer;
  window.setMultiViewerCount = setViewerCount;
  window.syncMultiViewerLayers = syncHostLayers;
  window.refreshMultiViewerPanes = refreshAllPanes;
})();
