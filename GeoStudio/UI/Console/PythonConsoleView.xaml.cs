using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Windows.Controls;
using GeoStudio.Models;

namespace GeoStudio.UI.Console
{
    public partial class PythonConsoleView : UserControl
    {
        private readonly ConsoleSessionController _controller;

        public event EventHandler? CloseRequested { add => HeaderBar.CloseRequested += value; remove => HeaderBar.CloseRequested -= value; }
        public event EventHandler? PopOutRequested { add => HeaderBar.PopOutRequested += value; remove => HeaderBar.PopOutRequested -= value; }
        public event Action<JsonElement>? UiActionRequested { add => _controller.UiActionRequested += value; remove => _controller.UiActionRequested -= value; }

        public PythonConsoleView()
        {
            InitializeComponent();
            _controller = new ConsoleSessionController(Dispatcher, SidebarPanel, WorkspacePanel, ProgressBorder, TaskProgressBar, TxtProgressMessage);
        }

        public void BindLayersProvider(Func<IEnumerable<LayerItem>> provider) => _controller.BindLayersProvider(provider);
        public void EnsureSessionStarted() => _controller.EnsureSessionStarted();
        public void SyncLayers(IEnumerable<LayerItem> layers) => _controller.SyncLayers(layers);
        public void SetPopOutState(bool poppedOut) => HeaderBar.SetPopOutState(poppedOut);
        public bool ConfirmCanClose() => _controller.ConfirmCanClose();
        public void Shutdown() => _controller.Shutdown();
    }
}
