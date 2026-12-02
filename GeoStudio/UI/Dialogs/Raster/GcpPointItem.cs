using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace GeoStudio.UI.Dialogs.Raster
{
    public class GcpPointItem : INotifyPropertyChanged
    {
        private string _name = string.Empty;
        private double _pixelX;
        private double _pixelY;
        private double _groundX;
        private double _groundY;
        private string _dmsLon = string.Empty;
        private string _dmsLat = string.Empty;
        private double _projectedX;
        private double _projectedY;
        private string _error = string.Empty;

        public string Name
        {
            get => _name;
            set { _name = value; OnPropertyChanged(); }
        }

        public double PixelX
        {
            get => _pixelX;
            set { _pixelX = value; OnPropertyChanged(); }
        }

        public double PixelY
        {
            get => _pixelY;
            set { _pixelY = value; OnPropertyChanged(); }
        }

        public double GroundX
        {
            get => _groundX;
            set { _groundX = value; OnPropertyChanged(); }
        }

        public double GroundY
        {
            get => _groundY;
            set { _groundY = value; OnPropertyChanged(); }
        }

        public string DmsLon
        {
            get => _dmsLon;
            set { _dmsLon = value; OnPropertyChanged(); }
        }

        public string DmsLat
        {
            get => _dmsLat;
            set { _dmsLat = value; OnPropertyChanged(); }
        }

        public double ProjectedX
        {
            get => _projectedX;
            set { _projectedX = value; OnPropertyChanged(); }
        }

        public double ProjectedY
        {
            get => _projectedY;
            set { _projectedY = value; OnPropertyChanged(); }
        }

        public string Error
        {
            get => _error;
            set { _error = value; OnPropertyChanged(); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
        }
    }
}
