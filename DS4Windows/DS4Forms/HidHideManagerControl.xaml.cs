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
using System.Windows.Controls;
using DS4WinWPF.DS4Forms.ViewModels;
using Microsoft.Win32;

namespace DS4WinWPF.DS4Forms
{
    /// <summary>
    /// Embedded, in-app replacement for the external HidHide Configuration
    /// Client. Lives directly in the main tab strip (same as Log,
    /// OutputSlots, etc.) instead of opening as a separate window, and
    /// talks to the HidHide driver directly via <see cref="DS4Control.HidHideAPIDevice"/>
    /// so it automatically follows the app's light/dark theme and accent color.
    /// </summary>
    public partial class HidHideManagerControl : UserControl
    {
        private readonly HidHideManagerViewModel hidHideVM = new HidHideManagerViewModel();
        private bool loaded;

        public HidHideManagerControl()
        {
            InitializeComponent();

            DataContext = hidHideVM;
            Loaded += HidHideManagerControl_Loaded;
        }

        private void HidHideManagerControl_Loaded(object sender, RoutedEventArgs e)
        {
            // Only need to read driver state the first time the tab is shown
            if (!loaded)
            {
                loaded = true;
                hidHideVM.LoadCurrentState();
            }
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
    }
}
