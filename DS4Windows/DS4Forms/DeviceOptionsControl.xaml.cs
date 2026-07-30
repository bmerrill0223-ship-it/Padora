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
using System.Windows;
using System.Windows.Controls;
using DS4WinWPF.DS4Forms.ViewModels;
using DS4Windows;

namespace DS4WinWPF.DS4Forms
{
    /// <summary>
    /// Interaction logic for DeviceOptionsControl.xaml.
    ///
    /// Page version of what used to be ControllerRegisterOptionsWindow - same
    /// view model and layout, just hosted directly in a TabItem instead of a
    /// separate popup window. SetupDataContext replaces what the window's
    /// constructor used to do, and SaveControllerConfigs replaces what used
    /// to run on Window_Closed (now called from the main window's closing
    /// handler instead).
    /// </summary>
    public partial class DeviceOptionsControl : UserControl
    {
        private ControllerRegDeviceOptsViewModel deviceOptsVM;

        public DeviceOptionsControl()
        {
            InitializeComponent();
        }

        public void SetupDataContext(ControlServiceDeviceOptions deviceOptions, ControlService service)
        {
            deviceOptsVM = new ControllerRegDeviceOptsViewModel(deviceOptions, service);

            devOptionsDockPanel.DataContext = deviceOptsVM;
            deviceOptsVM.ControllerSelectedIndexChanged += ChangeActiveDeviceTab;
        }

        private void ChangeActiveDeviceTab(object sender, EventArgs e)
        {
            TabItem currentTab = deviceSettingsTabControl.SelectedItem as TabItem;
            if (currentTab != null)
            {
                currentTab.DataContext = null;
            }

            int tabIdx = deviceOptsVM.FindTabOptionsIndex();
            if (tabIdx >= 0)
            {
                TabItem pendingTab = deviceSettingsTabControl.Items[tabIdx] as TabItem;
                deviceOptsVM.FindFittingDataContext();
                pendingTab.DataContext = deviceOptsVM.DataContextObject;
            }

            deviceOptsVM.CurrentTabSelectedIndex = tabIdx;
        }

        private void MoonlightSupportInfo_Click(object sender, RoutedEventArgs e)
        {
            var infoWindow = new MoonlightSupportInfoWindow
            {
                Owner = Window.GetWindow(this),
            };
            infoWindow.ShowDialog();
        }

        public void SaveControllerConfigs()
        {
            deviceOptsVM?.SaveControllerConfigs();
        }
    }
}
