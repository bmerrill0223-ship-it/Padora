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
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;
using DS4Windows;
using DS4WinWPF.DS4Control;

namespace DS4WinWPF.DS4Forms.ViewModels
{
    /// <summary>
    /// Backs the in-app HidHide manager window. Talks directly to the
    /// HidHide driver via <see cref="HidHideAPIDevice"/>, the same class
    /// the background service uses, so no external HidHide Client
    /// installation is required.
    /// </summary>
    public class HidHideManagerViewModel : INotifyPropertyChanged
    {
        private bool driverAvailable;
        private bool hidHideEnabled;
        private bool whitelistInverted;
        private bool filterOutDisconnected = true;
        private bool gamingDevicesOnly = true;
        private string statusMessage = string.Empty;
        private string selectedWhitelistApp;

        // Suppresses auto-apply while properties are being set FROM the
        // driver's current state (LoadCurrentState/RefreshDeviceList) rather
        // than by the user actively changing something in the UI. Without
        // this, loading the tab would immediately re-write whatever
        // (possibly still-empty) state had been read back to the driver,
        // silently wiping the user's existing HidHide configuration.
        private bool isLoadingState;

        public ObservableCollection<HidHideDeviceItem> Devices { get; } =
            new ObservableCollection<HidHideDeviceItem>();

        /// <summary>
        /// Filtered view over <see cref="Devices"/> driven by
        /// <see cref="FilterOutDisconnected"/> and <see cref="GamingDevicesOnly"/>.
        /// Bind the Devices list in XAML to this instead of the raw collection.
        /// </summary>
        public ICollectionView DevicesView { get; }

        public ObservableCollection<string> WhitelistedApps { get; } =
            new ObservableCollection<string>();

        public HidHideManagerViewModel()
        {
            DevicesView = CollectionViewSource.GetDefaultView(Devices);
            DevicesView.Filter = FilterDevice;

            // Real HidHide applies a device's hidden/shown state to the
            // driver the moment its checkbox is toggled - no separate
            // "Apply" step for that action. Match that here by listening for
            // IsHidden changes on every device in the collection (wiring up
            // new items and unwiring removed ones as the list gets
            // refreshed) and pushing the new blacklist to the driver
            // immediately, rather than only doing so when a button is
            // clicked.
            Devices.CollectionChanged += Devices_CollectionChanged;

            // Same immediate-apply behavior for the allowed-applications
            // whitelist, since there's no longer a separate Apply button to
            // commit those changes either.
            WhitelistedApps.CollectionChanged += WhitelistedApps_CollectionChanged;
        }

        private void WhitelistedApps_CollectionChanged(object sender,
            System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (!isLoadingState)
            {
                ApplyChanges();
            }
        }

        private void Devices_CollectionChanged(object sender,
            System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (e.OldItems != null)
            {
                foreach (HidHideDeviceItem item in e.OldItems)
                {
                    item.PropertyChanged -= Device_PropertyChanged;
                }
            }

            if (e.NewItems != null)
            {
                foreach (HidHideDeviceItem item in e.NewItems)
                {
                    item.PropertyChanged += Device_PropertyChanged;
                }
            }
        }

        private void Device_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(HidHideDeviceItem.IsHidden) && !isLoadingState)
            {
                ApplyChanges();
            }
        }

        private bool FilterDevice(object obj)
        {
            if (!(obj is HidHideDeviceItem item))
            {
                return true;
            }

            if (filterOutDisconnected && !item.IsConnected)
            {
                return false;
            }

            if (gamingDevicesOnly && !item.IsGamingDevice)
            {
                return false;
            }

            return true;
        }

        public bool DriverAvailable
        {
            get => driverAvailable;
            private set
            {
                driverAvailable = value;
                OnPropertyChanged(nameof(DriverAvailable));
                OnPropertyChanged(nameof(DriverMissing));
            }
        }

        /// <summary>
        /// Convenience inverse of <see cref="DriverAvailable"/> for XAML
        /// visibility bindings (a plain BooleanToVisibilityConverter can't
        /// invert on its own).
        /// </summary>
        public bool DriverMissing => !DriverAvailable;

        public bool HidHideEnabled
        {
            get => hidHideEnabled;
            set
            {
                if (hidHideEnabled == value)
                {
                    return;
                }

                hidHideEnabled = value;
                OnPropertyChanged(nameof(HidHideEnabled));
                if (!isLoadingState)
                {
                    ApplyChanges();
                }
            }
        }

        public bool WhitelistInverted
        {
            get => whitelistInverted;
            set
            {
                if (whitelistInverted == value)
                {
                    return;
                }

                whitelistInverted = value;
                OnPropertyChanged(nameof(WhitelistInverted));
                if (!isLoadingState)
                {
                    ApplyChanges();
                }
            }
        }

        public bool FilterOutDisconnected
        {
            get => filterOutDisconnected;
            set
            {
                if (filterOutDisconnected == value)
                {
                    return;
                }

                filterOutDisconnected = value;
                OnPropertyChanged(nameof(FilterOutDisconnected));
                DevicesView.Refresh();
            }
        }

        public bool GamingDevicesOnly
        {
            get => gamingDevicesOnly;
            set
            {
                if (gamingDevicesOnly == value)
                {
                    return;
                }

                gamingDevicesOnly = value;
                OnPropertyChanged(nameof(GamingDevicesOnly));
                DevicesView.Refresh();
            }
        }

        public string StatusMessage
        {
            get => statusMessage;
            set
            {
                statusMessage = value;
                OnPropertyChanged(nameof(StatusMessage));
            }
        }

        public string SelectedWhitelistApp
        {
            get => selectedWhitelistApp;
            set
            {
                selectedWhitelistApp = value;
                OnPropertyChanged(nameof(SelectedWhitelistApp));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string name)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        /// <summary>
        /// Reads the current driver state (active flag, blacklist, whitelist,
        /// invert flag) and refreshes the connected device list.
        /// </summary>
        public void LoadCurrentState()
        {
            isLoadingState = true;
            try
            {
                DriverAvailable = Global.hidHideInstalled;
                if (!DriverAvailable)
                {
                    StatusMessage = Translations.Strings.HidHideNotInstalled;
                    return;
                }

                using (HidHideAPIDevice hidHideDevice = new HidHideAPIDevice())
                {
                    if (!hidHideDevice.IsOpen())
                    {
                        DriverAvailable = false;
                        StatusMessage = Translations.Strings.HidHideNotInstalled;
                        return;
                    }

                    HidHideEnabled = hidHideDevice.GetActiveState();
                    WhitelistInverted = hidHideDevice.GetWhiteListInverseState();

                    var blacklist = hidHideDevice.GetBlacklist()
                        .Where(entry => !string.IsNullOrWhiteSpace(entry))
                        .Select(entry => entry.ToUpperInvariant())
                        .ToHashSet();

                    WhitelistedApps.Clear();
                    foreach (string path in hidHideDevice.GetWhitelist())
                    {
                        if (!string.IsNullOrWhiteSpace(path))
                        {
                            WhitelistedApps.Add(path);
                        }
                    }

                    RefreshDeviceList(blacklist);
                }

                StatusMessage = string.Empty;
            }
            finally
            {
                isLoadingState = false;
            }
        }

        // Generic Desktop usages that the real HidHide client treats as
        // "gaming devices" (joystick, gamepad, multi-axis controller).
        private const ushort USAGE_PAGE_GENERIC_DESKTOP = 0x01;
        private static readonly HashSet<ushort> GamingUsages = new HashSet<ushort> { 0x04, 0x05, 0x08 };

        /// <summary>
        /// Re-enumerates currently connected HID devices, preserving the
        /// hidden/not-hidden state passed in (or already known if omitted).
        /// </summary>
        public void RefreshDeviceList(HashSet<string> blacklistOverride = null)
        {
            bool wasAlreadyLoading = isLoadingState;
            isLoadingState = true;
            try
            {
                RefreshDeviceListCore(blacklistOverride);
            }
            finally
            {
                isLoadingState = wasAlreadyLoading;
            }
        }

        private void RefreshDeviceListCore(HashSet<string> blacklistOverride)
        {
            var currentlyHidden = blacklistOverride ??
                new HashSet<string>(
                    Devices.Where(d => d.IsHidden).Select(d => d.InstanceId.ToUpperInvariant()));

            // Devices.Clear() raises a Reset notification with no OldItems,
            // so unwire everything explicitly here first to avoid leaking
            // handlers onto items that are about to be discarded.
            foreach (var item in Devices)
            {
                item.PropertyChanged -= Device_PropertyChanged;
            }
            Devices.Clear();

            var seenInstanceIds = new HashSet<string>();

            foreach (var hidDevice in HidDevices.Enumerate())
            {
                string instanceId = Global.GetInstanceIdFromDevicePath(hidDevice.DevicePath);
                if (string.IsNullOrEmpty(instanceId))
                {
                    continue;
                }

                string description = string.IsNullOrEmpty(hidDevice.Description) ?
                    instanceId : hidDevice.Description;

                bool isGaming = hidDevice.Capabilities != null &&
                    hidDevice.Capabilities.UsagePage == USAGE_PAGE_GENERIC_DESKTOP &&
                    GamingUsages.Contains(hidDevice.Capabilities.Usage);

                Devices.Add(new HidHideDeviceItem
                {
                    Description = description,
                    DevicePath = hidDevice.DevicePath,
                    InstanceId = instanceId,
                    IsHidden = currentlyHidden.Contains(instanceId.ToUpperInvariant()),
                    IsConnected = true,
                    IsGamingDevice = isGaming,
                });

                seenInstanceIds.Add(instanceId.ToUpperInvariant());
            }

            // Devices that are hidden but not currently plugged in still need
            // to show up in the list (matching the real HidHide client) so the
            // user can see/un-hide them. Treat them as gaming devices so they
            // aren't silently dropped by the "Gaming devices only" filter.
            foreach (string blacklistedId in currentlyHidden)
            {
                if (string.IsNullOrWhiteSpace(blacklistedId) || seenInstanceIds.Contains(blacklistedId))
                {
                    continue;
                }

                Devices.Add(new HidHideDeviceItem
                {
                    Description = blacklistedId,
                    DevicePath = null,
                    InstanceId = blacklistedId,
                    IsHidden = true,
                    IsConnected = false,
                    IsGamingDevice = true,
                });

                seenInstanceIds.Add(blacklistedId);
            }
        }

        public void AddWhitelistApp(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath))
            {
                return;
            }

            if (!WhitelistedApps.Any(p => string.Equals(p, exePath, StringComparison.OrdinalIgnoreCase)))
            {
                WhitelistedApps.Add(exePath);
            }
        }

        public void RemoveSelectedWhitelistApp()
        {
            if (!string.IsNullOrEmpty(SelectedWhitelistApp))
            {
                WhitelistedApps.Remove(SelectedWhitelistApp);
            }
        }

        /// <summary>
        /// Writes the current in-memory state (checked devices, whitelist,
        /// invert flag, active flag) back to the HidHide driver.
        /// </summary>
        public bool ApplyChanges()
        {
            if (!DriverAvailable)
            {
                return false;
            }

            using (HidHideAPIDevice hidHideDevice = new HidHideAPIDevice())
            {
                if (!hidHideDevice.IsOpen())
                {
                    StatusMessage = Translations.Strings.HidHideNotInstalled;
                    return false;
                }

                var blacklist = Devices.Where(d => d.IsHidden)
                    .Select(d => d.InstanceId)
                    .ToList();

                hidHideDevice.SetBlacklist(blacklist);
                hidHideDevice.SetWhitelist(WhitelistedApps.ToList());
                hidHideDevice.SetWhitelistInverseState(WhitelistInverted);
                hidHideDevice.SetActiveState(HidHideEnabled);
            }

            StatusMessage = Translations.Strings.HidHideChangesApplied;
            return true;
        }
    }
}
