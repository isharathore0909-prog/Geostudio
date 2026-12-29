// Fast Heavy Vector Layer Canvas Renderer (Polygons, Inverted, 2.5D, Lines, Points)
function renderFastVectorLayer(ctx, canvas, frameState, fastLayer, state, baseColor) {
  const w = Math.max(1, Math.round(frameState.size[0] * frameState.pixelRatio));
  const h = Math.max(1, Math.round(frameState.size[1] * frameState.pixelRatio));
  if (canvas.width !== w || canvas.height !== h) {
    canvas.width = w;
    canvas.height = h;
  }
  ctx.clearRect(0, 0, w, h);
  if ((!state.ptBuf || state.ptBuf.length === 0) &&
      (!state.rawLines || state.rawLines.length === 0) &&
      state.polyBatches.length === 0) {
    return canvas;
  }

  const dpr = frameState.pixelRatio || 1;
  const res = frameState.viewState.resolution;
  const center = frameState.viewState.center;
  const ext = frameState.extent;
  const halfW = w * 0.5;
  const halfH = h * 0.5;
  const invResDpr = dpr / res;
  const dxOrigin = state.originX - center[0];
  const dyOrigin = state.originY - center[1];
  const minX = ext[0] - state.originX, minY = ext[1] - state.originY;
  const maxX = ext[2] - state.originX, maxY = ext[3] - state.originY;

  ctx.save();
  const layerOpacity = fastLayer.getOpacity();
  const activeRenderMode = fastLayer.get('renderMode') || 'fast-canvas';
  if (activeRenderMode === 'nosymbol') {
    ctx.restore();
    return canvas;
  }

  const isCustomStyled = !!fastLayer.get('customStyled');
  const customFillColor = fastLayer.get('fillColor');
  const customFillOpacity = fastLayer.get('fillOpacity');
  const isNoFill = !!fastLayer.get('noFill') || (isCustomStyled && typeof customFillOpacity === 'number' && customFillOpacity <= 0);
  const activeStrokeColor = fastLayer.get('strokeColor') || fastLayer.get('baseColor') || baseColor;
  const rawStrokeWidth = fastLayer.get('strokeWidth');
  const activeStrokeWidth = typeof rawStrokeWidth === 'number' ? rawStrokeWidth : 1.3;
  const activeLineCap = fastLayer.get('strokeCap') || 'round';
  const activeLineJoin = fastLayer.get('strokeJoin') || 'round';
  const activeDash = fastLayer.get('lineDash') || [];
  const activeBlend = fastLayer.get('blendGco') || 'source-over';
  const activePointRadius = fastLayer.get('pointRadius') || 6.0;
  const activeMarkerShape = (fastLayer.get('markerShape') || 'circle').toLowerCase();

  if (activeBlend !== 'source-over') {
    ctx.globalCompositeOperation = activeBlend;
  }
  ctx.lineCap = activeLineCap;
  ctx.lineJoin = activeLineJoin;
  if (activeDash.length > 0 && typeof ctx.setLineDash === 'function') {
    ctx.setLineDash(activeDash.map(d => d * dpr));
  }

  if (activeRenderMode === 'inverted' && state.rawPolys.length > 0) {
    const maskColor = fastLayer.get('maskColor') || '#1E293B';
    const maskOpacity = typeof fastLayer.get('maskOpacity') === 'number' ? fastLayer.get('maskOpacity') : 0.65;
    ctx.beginPath();
    ctx.rect(0, 0, w, h);
    for (let pIdx = 0; pIdx < state.rawPolys.length; pIdx++) {
      const poly = state.rawPolys[pIdx];
      if (poly.maxX < minX || poly.minX > maxX || poly.maxY < minY || poly.minY > maxY) continue;
      const c = poly.coords;
      if (c.length < 6) continue;
      ctx.moveTo(halfW + (c[0] + dxOrigin) * invResDpr, halfH - (c[1] + dyOrigin) * invResDpr);
      for (let k = 2; k < c.length; k += 2) {
        ctx.lineTo(halfW + (c[k] + dxOrigin) * invResDpr, halfH - (c[k + 1] + dyOrigin) * invResDpr);
      }
      ctx.closePath();
    }
    ctx.globalAlpha = layerOpacity * maskOpacity;
    ctx.fillStyle = maskColor;
    ctx.fill('evenodd');
  }

  if (state.polyBatches.length > 0 && activeRenderMode !== 'inverted') {
    const fillAlpha = isNoFill ? 0 : ((isCustomStyled && typeof customFillOpacity === 'number') ? customFillOpacity : 0.45);
    const minSpanPx = 0.4 * dpr;
    const minVertStepPx = 0.5 * dpr;
    const is25D = activeRenderMode === '2.5d';
    const roofColor = fastLayer.get('roofColor') || '#3B82F6';
    const wallColor = fastLayer.get('wallColor') || '#1E3A8A';
    const angleRad = ((typeof fastLayer.get('angle25D') === 'number' ? fastLayer.get('angle25D') : 70) * Math.PI) / 180.0;
    const offsetPx = 10 * dpr;
    const dx25 = Math.cos(angleRad) * offsetPx;
    const dy25 = -Math.sin(angleRad) * offsetPx;

    ctx.lineWidth = Math.max(0.8, activeStrokeWidth * 0.75 * dpr);
    for (let bIdx = 0; bIdx < state.polyBatches.length; bIdx++) {
      const batch = state.polyBatches[bIdx];
      const items = batch.items;
      const batchFill = is25D ? wallColor : (batch.useUniformFill && customFillColor ? customFillColor : batch.color);
      const batchStroke = is25D ? wallColor : (batch.strokeColor || activeStrokeColor);
      ctx.fillStyle = batchFill;
      ctx.strokeStyle = batchStroke;
      const CHUNK = 200;
      for (let start = 0; start < items.length; start += CHUNK) {
        const end = Math.min(items.length, start + CHUNK);
        ctx.beginPath();
        let hasPath = false;
        for (let pIdx = start; pIdx < end; pIdx++) {
          const poly = items[pIdx];
          if (poly.maxX < minX || poly.minX > maxX || poly.maxY < minY || poly.minY > maxY) continue;
          if ((poly.maxX - poly.minX) * invResDpr < minSpanPx && (poly.maxY - poly.minY) * invResDpr < minSpanPx) continue;
          const c = poly.coords;
          if (c.length < 6) continue;
          let lastPx = halfW + (c[0] + dxOrigin) * invResDpr;
          let lastPy = halfH - (c[1] + dyOrigin) * invResDpr;
          ctx.moveTo(lastPx, lastPy);
          for (let k = 2; k < c.length; k += 2) {
            const px = halfW + (c[k] + dxOrigin) * invResDpr;
            const py = halfH - (c[k + 1] + dyOrigin) * invResDpr;
            if (Math.abs(px - lastPx) + Math.abs(py - lastPy) < minVertStepPx && k + 2 < c.length) continue;
            ctx.lineTo(px, py);
            lastPx = px;
            lastPy = py;
          }
          ctx.closePath();
          hasPath = true;
        }
        if (hasPath) {
          if (is25D || fillAlpha > 0) {
            ctx.globalAlpha = layerOpacity * (is25D ? 0.8 : fillAlpha);
            ctx.fill();
          }
          if (activeStrokeWidth > 0) {
            ctx.globalAlpha = layerOpacity * 0.9;
            ctx.stroke();
          }

          if (is25D) {
            ctx.save();
            ctx.translate(dx25, dy25);
            ctx.fillStyle = roofColor;
            ctx.strokeStyle = '#FFFFFF';
            ctx.lineWidth = 1.0 * dpr;
            ctx.globalAlpha = layerOpacity * Math.max(0.45, fillAlpha);
            ctx.fill();
            ctx.globalAlpha = layerOpacity * 0.9;
            ctx.stroke();
            ctx.restore();
            ctx.fillStyle = batchFill;
            ctx.strokeStyle = batchStroke;
          }
        }
      }
    }
  } else if (activeRenderMode === 'inverted' && state.polyBatches.length > 0) {
    ctx.strokeStyle = activeStrokeColor;
    ctx.lineWidth = Math.max(0.8, activeStrokeWidth * 0.75 * dpr);
    ctx.globalAlpha = layerOpacity * 0.9;
    for (let bIdx = 0; bIdx < state.polyBatches.length; bIdx++) {
      const items = state.polyBatches[bIdx].items;
      ctx.beginPath();
      for (let pIdx = 0; pIdx < items.length; pIdx++) {
        const poly = items[pIdx];
        if (poly.maxX < minX || poly.minX > maxX || poly.maxY < minY || poly.minY > maxY) continue;
        const c = poly.coords;
        if (c.length < 6) continue;
        ctx.moveTo(halfW + (c[0] + dxOrigin) * invResDpr, halfH - (c[1] + dyOrigin) * invResDpr);
        for (let k = 2; k < c.length; k += 2) {
          ctx.lineTo(halfW + (c[k] + dxOrigin) * invResDpr, halfH - (c[k + 1] + dyOrigin) * invResDpr);
        }
        ctx.closePath();
      }
      ctx.stroke();
    }
  }

  ctx.globalAlpha = layerOpacity;

  const drawLineItems = (items, strokeCol) => {
    if (!items || items.length === 0) return;
    ctx.strokeStyle = strokeCol;
    ctx.lineWidth = Math.max(1, activeStrokeWidth * dpr);
    const minVertStepPx = 0.75 * dpr;
    const CHUNK = 400;
    for (let start = 0; start < items.length; start += CHUNK) {
      const end = Math.min(items.length, start + CHUNK);
      ctx.beginPath();
      let hasPath = false;
      for (let lIdx = start; lIdx < end; lIdx++) {
        const line = items[lIdx];
        if (line.maxX < minX || line.minX > maxX || line.maxY < minY || line.minY > maxY) continue;
        const c = line.coords;
        if (c.length < 4) continue;
        let lastPx = halfW + (c[0] + dxOrigin) * invResDpr;
        let lastPy = halfH - (c[1] + dyOrigin) * invResDpr;
        ctx.moveTo(lastPx, lastPy);
        for (let k = 2; k < c.length; k += 2) {
          const px = halfW + (c[k] + dxOrigin) * invResDpr;
          const py = halfH - (c[k + 1] + dyOrigin) * invResDpr;
          const isLast = (k + 2 >= c.length);
          if (!isLast && Math.abs(px - lastPx) + Math.abs(py - lastPy) < minVertStepPx) continue;
          ctx.lineTo(px, py);
          lastPx = px;
          lastPy = py;
        }
        hasPath = true;
      }
      if (hasPath) ctx.stroke();
    }
  };
  if (state.lineBatches.length > 0) {
    for (let b = 0; b < state.lineBatches.length; b++) {
      drawLineItems(state.lineBatches[b].items, state.lineBatches[b].color);
    }
  } else if (state.rawLines && state.rawLines.length > 0) {
    drawLineItems(state.rawLines, activeStrokeColor);
  }

  const drawPointArray = (buf, fillCol) => {
    if (!buf || buf.length === 0) return;
    const cell = Math.max(2, Math.round(3 * dpr));
    const gw = Math.ceil(w / cell) + 1;
    const gh = Math.ceil(h / cell) + 1;
    const seen = new Uint8Array(gw * gh);
    const r = Math.max(2, (isCustomStyled ? activePointRadius : 3) * dpr);
    ctx.fillStyle = fillCol;
    ctx.strokeStyle = activeStrokeColor;
    ctx.lineWidth = Math.max(0.8, activeStrokeWidth * dpr);
    const paintShape = () => {
      if (!isNoFill) ctx.fill();
      if (isCustomStyled && activeStrokeWidth > 0) ctx.stroke();
    };
    for (let i = 0; i < buf.length; i += 2) {
      const x = buf[i], y = buf[i + 1];
      if (x < minX || x > maxX || y < minY || y > maxY) continue;
      const px = halfW + (x + dxOrigin) * invResDpr;
      const py = halfH - (y + dyOrigin) * invResDpr;
      const gx = (px / cell) | 0;
      const gy = (py / cell) | 0;
      if (gx < 0 || gy < 0 || gx >= gw || gy >= gh) continue;
      const idx = gy * gw + gx;
      if (seen[idx]) continue;
      seen[idx] = 1;
      if (activeMarkerShape === 'square') {
        ctx.beginPath();
        ctx.rect(px - r * 0.5, py - r * 0.5, r, r);
        paintShape();
      } else if (activeMarkerShape === 'diamond') {
        ctx.beginPath();
        ctx.moveTo(px, py - r * 0.7);
        ctx.lineTo(px + r * 0.7, py);
        ctx.lineTo(px, py + r * 0.7);
        ctx.lineTo(px - r * 0.7, py);
        ctx.closePath();
        paintShape();
      } else if (activeMarkerShape === 'triangle') {
        ctx.beginPath();
        ctx.moveTo(px, py - r * 0.7);
        ctx.lineTo(px + r * 0.65, py + r * 0.55);
        ctx.lineTo(px - r * 0.65, py + r * 0.55);
        ctx.closePath();
        paintShape();
      } else if (activeMarkerShape === 'star') {
        ctx.beginPath();
        for (let k = 0; k < 10; k++) {
          const rad = (k % 2 === 0) ? r * 0.75 : r * 0.34;
          const ang = -Math.PI / 2 + k * Math.PI / 5;
          const sx = px + rad * Math.cos(ang), sy = py + rad * Math.sin(ang);
          if (k === 0) ctx.moveTo(sx, sy); else ctx.lineTo(sx, sy);
        }
        ctx.closePath();
        paintShape();
      } else if (activeMarkerShape === 'cross') {
        ctx.beginPath();
        ctx.moveTo(px - r * 0.65, py); ctx.lineTo(px + r * 0.65, py);
        ctx.moveTo(px, py - r * 0.65); ctx.lineTo(px, py + r * 0.65);
        ctx.stroke();
      } else {
        ctx.beginPath();
        ctx.arc(px, py, r * 0.55, 0, Math.PI * 2);
        paintShape();
      }
    }
  };
  if (state.ptBatches.length > 0) {
    for (let b = 0; b < state.ptBatches.length; b++) {
      drawPointArray(state.ptBatches[b].coords, state.ptBatches[b].color);
    }
  } else if (state.ptBuf && state.ptBuf.length > 0) {
    drawPointArray(state.ptBuf, isCustomStyled ? (customFillColor || activeStrokeColor) : activeStrokeColor);
  }

  ctx.restore();
  return canvas;
}
