// Shared UI widget helpers for MapEngine overlays
function bindCollapsibleWidget(headerId, widgetId, toggleId) {
  function setup() {
    const header = document.getElementById(headerId);
    const widget = document.getElementById(widgetId);
    const toggleBtn = document.getElementById(toggleId);
    if (!header || !widget || !toggleBtn) {
      setTimeout(setup, 100);
      return;
    }
    header.addEventListener('click', function () {
      widget.classList.toggle('collapsed');
      toggleBtn.textContent = widget.classList.contains('collapsed') ? '▸' : '▾';
    });
  }
  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', setup);
  } else {
    setup();
  }
}
