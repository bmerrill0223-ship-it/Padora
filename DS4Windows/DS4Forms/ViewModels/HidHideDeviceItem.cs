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

using System.ComponentModel;

namespace DS4WinWPF.DS4Forms.ViewModels
{
    /// <summary>
    /// Represents a single enumerated HID device that can be
    /// hidden from other applications via the HidHide driver.
    /// </summary>
    public class HidHideDeviceItem : INotifyPropertyChanged
    {
        private bool isHidden;

        public string Description { get; set; }
        public string DevicePath { get; set; }
        public string InstanceId { get; set; }

        /// <summary>
        /// False for devices that are only known because they're present in
        /// the driver's blacklist (i.e. previously hidden) but aren't
        /// currently plugged in. Used by the "Filter-out disconnected" list filter.
        /// </summary>
        public bool IsConnected { get; set; } = true;

        /// <summary>
        /// True for HID devices reporting a Generic Desktop usage of
        /// Joystick, Gamepad, or Multi-axis Controller. Used by the
        /// "Gaming devices only" list filter.
        /// </summary>
        public bool IsGamingDevice { get; set; }

        public bool IsHidden
        {
            get => isHidden;
            set
            {
                if (isHidden == value)
                {
                    return;
                }

                isHidden = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsHidden)));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }
}
