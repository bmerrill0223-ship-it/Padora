using System;
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Media.Imaging;

using QRCoder;

using DS4WinWPF.DS4Forms.Remote;
using DS4WinWPF.DS4Forms.ViewModels;

namespace DS4WinWPF.DS4Forms
{
    /// <summary>
    /// Interaction logic for RemoteControlWindow.xaml
    ///
    /// Starts (or reuses) a RemoteControlServer bound to this machine's
    /// LAN IP, shows the address as both text and a QR code, and stops
    /// the server again when this window closes.
    /// </summary>
    public partial class RemoteControlWindow : Window
    {

        protected override void OnSourceInitialized(System.EventArgs e)
        {
            base.OnSourceInitialized(e);
            TitleBarHelper.ApplyCurrentAppTheme(this);
        }
        // Kept alive across window closes on purpose - closing this window
        // (the X button, Alt+F4, etc.) should NOT disconnect the phone.
        // Only the "Stop Remote Control" button should actually stop the
        // server; see StopBtn_Click / Window_Closed below.
        private static RemoteControlServer sharedServer;

        private readonly RemoteControlServer server;
        private bool stoppedByUser;

        public RemoteControlWindow(ProfileSettingsViewModel vm, Action applyCallback = null)
        {
            InitializeComponent();

            bool reusingRunningServer = sharedServer != null && sharedServer.IsRunning;
            server = sharedServer ?? new RemoteControlServer();
            sharedServer = server;

            try
            {
                if (reusingRunningServer)
                {
                    // Already running from before this window was last
                    // closed - just point it at the current profile and
                    // reuse the same address/QR code instead of trying to
                    // bind the port again (which would throw).
                    server.RebindViewModel(vm, applyCallback);
                }
                else
                {
                    server.Start(vm, applyCallback);
                }

                urlText.Text = server.LanUrl;
                qrImage.Source = BuildQrImage(server.LanUrl);

                if (server.FirewallRuleConfirmed)
                {
                    statusText.Text = "Server running - waiting for a phone to connect";
                }
                else
                {
                    // The server still started and works fine for the PC's
                    // own browser - it's specifically OTHER devices (like a
                    // phone) that may be silently blocked by Windows
                    // Firewall until this rule is in place. Most often
                    // fixed by running Padora as Administrator once so the
                    // rule can be added; after that it persists and future
                    // runs don't need elevation for this.
                    statusText.Foreground = System.Windows.Media.Brushes.Orange;
                    statusText.Text = "Server running, but couldn't confirm a firewall rule - "
                        + "your phone may not be able to connect. Try running Padora as "
                        + "Administrator once to fix this permanently.";
                }
            }
            catch (HttpListenerException ex) when (ex.ErrorCode == 5) // ERROR_ACCESS_DENIED
            {
                statusText.Foreground = System.Windows.Media.Brushes.OrangeRed;
                statusText.Text = "Access denied starting the server.";
                urlText.Text = "Try running Padora as Administrator, then reopen this window.";
            }
            catch (Exception ex)
            {
                statusText.Foreground = System.Windows.Media.Brushes.OrangeRed;
                statusText.Text = "Couldn't start the remote control server.";
                urlText.Text = ex.Message;
            }
        }

        private static BitmapImage BuildQrImage(string url)
        {
            using var generator = new QRCodeGenerator();
            using var qrData = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);
            using var pngQrCode = new PngByteQRCode(qrData);
            byte[] pngBytes = pngQrCode.GetGraphic(20);

            var image = new BitmapImage();
            using (var stream = new MemoryStream(pngBytes))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
            }
            image.Freeze();
            return image;
        }

        private void StopBtn_Click(object sender, RoutedEventArgs e)
        {
            stoppedByUser = true;
            server.Stop();
            sharedServer = null;
            Close();
        }

        private void Window_Closed(object sender, EventArgs e)
        {
            // Deliberately not stopping the server here - see sharedServer
            // comment above. Only StopBtn_Click stops it.
            if (stoppedByUser)
                return;
        }
    }
}
