/*
DS4Windows
Copyright (C) 2023  Travis Nickles

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with this program.  If not, see <https://www.gnu.org/licenses/>.
*/

using System;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace DS4WinWPF.DS4Forms
{
    /// <summary>
    /// Interaction logic for ShareProfileWindow.xaml
    ///
    /// Flow: user types a name -> we save the currently-configured profile
    /// + special actions to XML (via ProfileShareHelper, which reuses the
    /// app's existing save logic), zip them, then hand the zip off to the
    /// native Windows Share popup so the user can pick Discord, Nearby
    /// Sharing, etc. themselves.
    /// </summary>
    public partial class ShareProfileWindow : Window
    {

        protected override void OnSourceInitialized(System.EventArgs e)
        {
            base.OnSourceInitialized(e);
            TitleBarHelper.ApplyCurrentAppTheme(this);
        }
        private readonly int deviceNum;
        private string pendingZipPath;

        // Kept alive for the lifetime of this window - DataTransferManager
        // only fires DataRequested for share attempts tied to the window
        // handle it was created for, so this has to be set up once and
        // held onto rather than re-created per share attempt.
        private DataTransferManager dataTransferManager;

        public ShareProfileWindow(int deviceNum)
        {
            InitializeComponent();
            this.deviceNum = deviceNum;
        }

        private void Window_Loaded_SetupShare()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            dataTransferManager = DataTransferManagerHelper.GetForWindow(hwnd);
            dataTransferManager.DataRequested += DataTransferManager_DataRequested;
        }

        private async void DataTransferManager_DataRequested(DataTransferManager sender, DataRequestedEventArgs args)
        {
            if (string.IsNullOrEmpty(pendingZipPath) || !File.Exists(pendingZipPath))
            {
                args.Request.FailWithDisplayText("The shared file couldn't be found.");
                return;
            }

            DataRequest request = args.Request;
            DataRequestDeferral deferral = request.GetDeferral();

            try
            {
                request.Data.Properties.Title = Path.GetFileNameWithoutExtension(pendingZipPath);
                request.Data.Properties.Description = "Padora shared profile + special actions";

                var storageFile = await StorageFile.GetFileFromPathAsync(pendingZipPath);
                request.Data.SetStorageItems(new[] { storageFile });
            }
            catch (Exception ex)
            {
                request.FailWithDisplayText($"Couldn't prepare the file to share: {ex.Message}");
            }
            finally
            {
                deferral.Complete();
            }
        }

        private void ShareBtn_Click(object sender, RoutedEventArgs e)
        {
            string shareName = shareNameTxt.Text?.Trim();

            if (string.IsNullOrEmpty(shareName))
            {
                statusText.Text = "Please enter a name.";
                return;
            }

            if (shareName.IndexOfAny(Path.GetInvalidFileNameChars()) != -1)
            {
                statusText.Text = "Name has invalid characters.";
                return;
            }

            try
            {
                statusText.Text = "";
                pendingZipPath = ProfileShareHelper.CreateShareZip(deviceNum, shareName);

                // Set up the DataTransferManager on first successful save,
                // now that the window is guaranteed to have a live HWND.
                if (dataTransferManager == null)
                {
                    Window_Loaded_SetupShare();
                }

                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                DataTransferManagerHelper.ShowShareUIForWindow(hwnd);
            }
            catch (Exception ex)
            {
                statusText.Text = "Couldn't create the share file.";
                MessageBox.Show($"Failed to save/share this profile:\n\n{ex.Message}",
                    "Share Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CancelBtn_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void ImportBtn_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                AddExtension = true,
                DefaultExt = ".zip",
                Filter = "Padora Shared Config (*.zip)|*.zip",
                Title = "Select a shared config to import",
            };

            if (dialog.ShowDialog() != true)
            {
                return;
            }

            try
            {
                statusText.Foreground = System.Windows.Media.Brushes.OrangeRed;
                statusText.Text = "";

                ProfileImportHelper.ImportShareZip(dialog.FileName, deviceNum, App.rootHub);

                statusText.Foreground = System.Windows.Media.Brushes.LimeGreen;
                statusText.Text = "Imported! Profile and special actions are now active.";
            }
            catch (Exception ex)
            {
                statusText.Foreground = System.Windows.Media.Brushes.OrangeRed;
                statusText.Text = "Couldn't import that file.";
                MessageBox.Show($"Failed to import config:\n\n{ex.Message}",
                    "Import Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Window_Closed(object sender, EventArgs e)
        {
            if (dataTransferManager != null)
            {
                dataTransferManager.DataRequested -= DataTransferManager_DataRequested;
            }
        }
    }
}
