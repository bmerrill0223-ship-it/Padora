using System.Windows;

namespace DS4WinWPF.DS4Forms
{
    /// <summary>
    /// Informational popup explaining Moonlight virtual controller support's
    /// Simple vs Advanced modes. Replaces the previous external hyperlink
    /// (which opened a GitHub doc page in the browser) with an in-app window
    /// so the info is available without leaving Padora or needing internet
    /// access. Opened modally and centered over the main app window, matching
    /// the same Owner + ShowDialog() convention used by every other popup in
    /// the app so it locks input to itself until closed.
    /// </summary>
    public partial class MoonlightSupportInfoWindow : Window
    {
        public MoonlightSupportInfoWindow()
        {
            InitializeComponent();
        }

        protected override void OnSourceInitialized(System.EventArgs e)
        {
            base.OnSourceInitialized(e);
            TitleBarHelper.ApplyCurrentAppTheme(this);
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
