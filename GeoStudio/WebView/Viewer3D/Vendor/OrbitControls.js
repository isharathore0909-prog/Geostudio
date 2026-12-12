/* Compact Three.js OrbitControls (Orbit, Pan, Smooth Zoom, Damping) */
(function () {
  function OrbitControls(camera, domElement) {
    this.camera = camera;
    this.domElement = domElement;
    this.target = new THREE.Vector3();
    this.enableDamping = true;
    this.dampingFactor = 0.08;

    const spherical = new THREE.Spherical();
    const sphericalDelta = new THREE.Spherical();
    const panOffset = new THREE.Vector3();
    let scale = 1;
    let state = 0; // 0: none, 1: rotate, 2: pan
    let prevX = 0, prevY = 0;

    const offset = new THREE.Vector3();
    const quat = new THREE.Quaternion().setFromUnitVectors(camera.up, new THREE.Vector3(0, 1, 0));
    const quatInv = quat.clone().invert();
    const panLeftVec = new THREE.Vector3();
    const panUpVec = new THREE.Vector3();

    const panLeft = (dist, m) => {
      panLeftVec.setFromMatrixColumn(m, 0).multiplyScalar(-dist);
      panOffset.add(panLeftVec);
    };

    const panUp = (dist, m) => {
      panUpVec.setFromMatrixColumn(m, 1).multiplyScalar(dist);
      panOffset.add(panUpVec);
    };

    const pan = (dx, dy) => {
      const el = this.domElement;
      const dist = offset.copy(camera.position).sub(this.target).length();
      const fovScale = dist * Math.tan((camera.fov * 0.5) * Math.PI / 180) * 2.0 / Math.max(1, el.clientHeight);
      panLeft(dx * fovScale, camera.matrix);
      panUp(dy * fovScale, camera.matrix);
    };

    domElement.addEventListener("contextmenu", (e) => e.preventDefault());

    domElement.addEventListener("pointerdown", (e) => {
      prevX = e.clientX;
      prevY = e.clientY;
      if (e.button === 0 && !e.shiftKey) state = 1;
      else if (e.button === 2 || e.button === 1 || (e.button === 0 && e.shiftKey)) state = 2;
      domElement.setPointerCapture(e.pointerId);
    });

    domElement.addEventListener("pointermove", (e) => {
      if (state === 0) return;
      const dx = e.clientX - prevX;
      const dy = e.clientY - prevY;
      prevX = e.clientX;
      prevY = e.clientY;

      if (state === 1) {
        const h = Math.max(1, domElement.clientHeight);
        sphericalDelta.theta -= (2 * Math.PI * dx) / h;
        sphericalDelta.phi -= (2 * Math.PI * dy) / h;
      } else if (state === 2) {
        pan(dx, dy);
      }
    });

    const endDrag = (e) => {
      state = 0;
      try { domElement.releasePointerCapture(e.pointerId); } catch (_) {}
    };
    domElement.addEventListener("pointerup", endDrag);
    domElement.addEventListener("pointercancel", endDrag);

    domElement.addEventListener("wheel", (e) => {
      e.preventDefault();
      const factor = Math.pow(0.95, 1.0);
      scale *= e.deltaY < 0 ? factor : 1 / factor;
    }, { passive: false });

    this.update = () => {
      offset.copy(camera.position).sub(this.target).applyQuaternion(quat);
      spherical.setFromVector3(offset);

      if (this.enableDamping) {
        spherical.theta += sphericalDelta.theta * this.dampingFactor;
        spherical.phi += sphericalDelta.phi * this.dampingFactor;
        sphericalDelta.theta *= 1 - this.dampingFactor;
        sphericalDelta.phi *= 1 - this.dampingFactor;
        this.target.addScaledVector(panOffset, this.dampingFactor);
        panOffset.multiplyScalar(1 - this.dampingFactor);
      } else {
        spherical.theta += sphericalDelta.theta;
        spherical.phi += sphericalDelta.phi;
        sphericalDelta.set(0, 0, 0);
        this.target.add(panOffset);
        panOffset.set(0, 0, 0);
      }

      spherical.phi = Math.max(0.01, Math.min(Math.PI - 0.01, spherical.phi));
      spherical.radius = Math.max(0.5, spherical.radius * scale);
      scale = 1;

      offset.setFromSpherical(spherical).applyQuaternion(quatInv);
      camera.position.copy(this.target).add(offset);
      camera.lookAt(this.target);
    };

    this.update();
  }

  THREE.OrbitControls = OrbitControls;
})();
