using System.IO;
using System.Windows;

namespace GeoStudio.UI.Dialogs.Raster
{
    public enum ImageLoadAction
    {
        Cancel,
        Rectify,
        ViewOnly
    }

    public partial class ImageLoadChoiceDialog : Window
    {
        public ImageLoadAction SelectedAction { get; private set; } = ImageLoadAction.Cancel;

        public ImageLoadChoiceDialog(string filePath)
        {
            InitializeComponent();
            string fileName = Path.GetFileName(filePath);
            TxtMessage.Text = $"\"{fileName}\" does not contain spatial projection or world-file coordinates. Would you like to manually rectify it or only view the image?";
        }

        private void BtnRectify_Click(object sender, RoutedEventArgs e)
        {
            SelectedAction = ImageLoadAction.Rectify;
            DialogResult = true;
            Close();
        }

        private void BtnViewOnly_Click(object sender, RoutedEventArgs e)
        {
            SelectedAction = ImageLoadAction.ViewOnly;
            DialogResult = true;
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            SelectedAction = ImageLoadAction.Cancel;
            DialogResult = false;
            Close();
        }
    }
}
