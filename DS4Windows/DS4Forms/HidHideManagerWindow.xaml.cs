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

using System.Linq;
using System.Windows;
using DS4WinWPF.DS4Forms.ViewModels;
using Microsoft.Win32;

namespace DS4WinWPF.DS4Forms
{
    /// <summary>
    /// In-app replacement for the external HidHide Configuration Client.
    /// Talks to the HidHide driver directly so it always matches the
    /// current app theme (light/dark + accent color) instead of shelling
    /// out to a separately themed executable.
    /// </summary>
    public partial class HidHideManagerWindow : Window
    {
        private readonly HidHideManagerViewModel hidHideVM = new HidHideManagerViewModel();

        public HidHideManagerWindow()
        {
            InitializeComponent();

            DataContext = hidHideVM;
            hidHideVM.LoadCurrentState();
        }

        protected override void OnSourceInitialized(System.EventArgs e)
        {
            base.OnSourceInitialized(e);
            TitleBarHelper.ApplyCurrentAppTheme(this);
        }

        private void RefreshDevicesBtn_Click(object sender, RoutedEventArgs e)
        {
            hidHideVM.RefreshDeviceList();
        }

        private void AddAppBtn_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog
            {
                Filter = "Executable (*.exe)|*.exe|All files (*.*)|*.*",
                CheckFileExists = true,
            };

            if (dialog.ShowDialog() == true)
            {
                hidHideVM.AddWhitelistApp(dialog.FileName);
            }
        }

        private void RemoveAppBtn_Click(object sender, RoutedEventArgs e)
        {
            var selected = whitelistListBox.SelectedItems.Cast<string>().ToList();
            foreach (string app in selected)
            {
                hidHideVM.WhitelistedApps.Remove(app);
            }
        }

        private void ApplyBtn_Click(object sender, RoutedEventArgs e)
        {
            hidHideVM.ApplyChanges();
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
