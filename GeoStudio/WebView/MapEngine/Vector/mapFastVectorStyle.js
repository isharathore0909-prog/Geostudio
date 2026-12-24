// Fast Heavy Vector Layer Symbology Batcher (Categorized, Graduated, Rule, Single, Inverted, 2.5D)
function buildDefaultFastBatches(state) {
  const batchMap = new Map();
  for (let i = 0; i < state.rawPolys.length; i++) {
    const p = state.rawPolys[i];
    let arr = batchMap.get(p.color);
    if (!arr) { arr = []; batchMap.set(p.color, arr); }
    arr.push(p);
  }
  state.polyBatches = Array.from(batchMap, ([color, items]) => ({
    color,
    strokeColor: null,
    useUniformFill: true,
    items
  }));
  state.lineBatches = [];
  state.ptBatches = [];
}

function applyFastVectorStyle(fastLayer, state, styleMsg) {
  if (!styleMsg) return;
  fastLayer.set('_pendingStyleMsg', styleMsg);
  if (state.rawPolys.length === 0 &&
      (!state.lineBuf || state.lineBuf.length === 0) &&
      (!state.ptBuf || state.ptBuf.length === 0)) {
    return;
  }

  const mode = styleMsg.mode || 'single';
  const dashPattern = styleMsg.dashPattern || 'solid';
  let lineDash = [];
  if (dashPattern === 'dashed' || dashPattern === 'dash') lineDash = [8, 6];
  else if (dashPattern === 'dotted' || dashPattern === 'dot') lineDash = [2, 5];
  else if (dashPattern === 'dashdot') lineDash = [8, 4, 2, 4];
  fastLayer.set('lineDash', lineDash);

  const blendMap = { normal: 'source-over', multiply: 'multiply', screen: 'screen', overlay: 'overlay', darken: 'darken', lighten: 'lighten', difference: 'difference' };
  const blendKey = (styleMsg.blendMode || 'Normal').toLowerCase().replace(/\s+/g, '');
  fastLayer.set('blendGco', blendMap[blendKey] || 'source-over');
  fastLayer.set('strokeCap', styleMsg.strokeCap || 'round');
  fastLayer.set('strokeJoin', styleMsg.strokeJoin || 'round');
  fastLayer.set('maskColor', styleMsg.maskColor || '#1E293B');
  fastLayer.set('maskOpacity', typeof styleMsg.maskOpacity === 'number' ? styleMsg.maskOpacity : 0.65);
  fastLayer.set('roofColor', styleMsg.roofColor || '#3B82F6');
  fastLayer.set('wallColor', styleMsg.wallColor || '#1E3A8A');
  fastLayer.set('angle25D', typeof styleMsg.angle === 'number' ? styleMsg.angle : 70);

  if (mode === 'nosymbol') {
    state.polyBatches = [];
    state.lineBatches = [];
    state.ptBatches = [];
    if (typeof map !== 'undefined' && map.render) map.render();
    return;
  }

  let resolveColor = null;
  if (mode === 'categorized' && styleMsg.attributeField && Array.isArray(styleMsg.categories) && styleMsg.categories.length > 0) {
    const catMap = new Map();
    const catNumMap = new Map();
    for (let i = 0; i < styleMsg.categories.length; i++) {
      const c = styleMsg.categories[i];
      if (c && c.value !== undefined) {
        const keyStr = String(c.value).trim().toLowerCase();
        const entry = { color: c.color || '#10B981', visible: c.visible !== false };
        catMap.set(keyStr, entry);
        const asNum = Number(keyStr);
        if (keyStr !== '' && !isNaN(asNum)) catNumMap.set(asNum, entry);
      }
    }
    const field = styleMsg.attributeField;
    resolveColor = (fIdx) => {
      const props = state.rawFeatsRef[fIdx] && state.rawFeatsRef[fIdx].properties;
      const val = props ? props[field] : undefined;
      const strKey = (val !== undefined && val !== null ? String(val) : '').trim().toLowerCase();
      let match = catMap.get(strKey);
      if (!match && strKey !== '') {
        const asNum = Number(strKey);
        if (!isNaN(asNum)) match = catNumMap.get(asNum);
      }
      return (match && match.visible !== false) ? match.color : null;
    };
  } else if (mode === 'graduated' && styleMsg.attributeField && Array.isArray(styleMsg.ranges) && styleMsg.ranges.length > 0) {
    const gradRanges = styleMsg.ranges.map((r, idx) => ({
      min: typeof r.min === 'number' ? r.min : (parseFloat(r.min) || 0),
      max: typeof r.max === 'number' ? r.max : (parseFloat(r.max) || 0),
      color: r.color || '#3B82F6',
      visible: r.visible !== false,
      isLast: idx === styleMsg.ranges.length - 1
    }));
    const field = styleMsg.attributeField;
    resolveColor = (fIdx) => {
      const props = state.rawFeatsRef[fIdx] && state.rawFeatsRef[fIdx].properties;
      const numVal = parseFloat(props ? props[field] : undefined);
      if (isNaN(numVal)) return null;
      const match = gradRanges.find(r => numVal >= r.min && (r.isLast ? numVal <= r.max : numVal < r.max));
      return (match && match.visible !== false) ? match.color : null;
    };
  } else if (mode === 'rule' && Array.isArray(styleMsg.rules) && styleMsg.rules.length > 0 && typeof evaluateRuleExpression === 'function') {
    const activeRules = styleMsg.rules.filter(r => r && r.visible !== false);
    const featProxy = { _p: null, get(k) { return this._p ? this._p[k] : undefined; } };
    resolveColor = (fIdx) => {
      featProxy._p = state.rawFeatsRef[fIdx] && state.rawFeatsRef[fIdx].properties;
      const matched = activeRules.find(r => evaluateRuleExpression(featProxy, r.expression));
      return matched ? (matched.color || '#F59E0B') : null;
    };
  }

  if (resolveColor) {
    const featColorCache = new Array(state.rawFeatsRef.length);
    for (let i = 0; i < state.rawFeatsRef.length; i++) {
      featColorCache[i] = resolveColor(i);
    }

    const pMap = new Map();
    for (let i = 0; i < state.rawPolys.length; i++) {
      const p = state.rawPolys[i];
      const col = featColorCache[p.fIdx];
      if (!col) continue;
      let arr = pMap.get(col);
      if (!arr) { arr = []; pMap.set(col, arr); }
      arr.push(p);
    }
    state.polyBatches = Array.from(pMap, ([color, items]) => ({ color, strokeColor: color, useUniformFill: false, items }));

    if (state.lineBuf && state.lineFeatIdx && state.lineFeatIdx.length > 0) {
      const lMap = new Map();
      for (let i = 0; i < state.lineFeatIdx.length; i++) {
        const col = featColorCache[state.lineFeatIdx[i]];
        if (!col) continue;
        let arr = lMap.get(col);
        if (!arr) { arr = []; lMap.set(col, arr); }
        const base = i * 4;
        arr.push(state.lineBuf[base], state.lineBuf[base + 1], state.lineBuf[base + 2], state.lineBuf[base + 3]);
      }
      state.lineBatches = Array.from(lMap, ([color, arr]) => ({ color, coords: new Float32Array(arr) }));
    } else {
      state.lineBatches = [];
    }

    if (state.ptBuf && state.ptFeatIdx && state.ptFeatIdx.length > 0) {
      const ptMap = new Map();
      for (let i = 0; i < state.ptFeatIdx.length; i++) {
        const col = featColorCache[state.ptFeatIdx[i]];
        if (!col) continue;
        let arr = ptMap.get(col);
        if (!arr) { arr = []; ptMap.set(col, arr); }
        const base = i * 2;
        arr.push(state.ptBuf[base], state.ptBuf[base + 1]);
      }
      state.ptBatches = Array.from(ptMap, ([color, arr]) => ({ color, coords: new Float32Array(arr) }));
    } else {
      state.ptBatches = [];
    }
  } else {
    buildDefaultFastBatches(state);
  }

  if (typeof map !== 'undefined' && map.render) map.render();
}
