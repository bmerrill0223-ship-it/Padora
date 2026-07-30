using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace DS4Windows
{
    public class HidDevices
    {
        private const int HID_USAGE_JOYSTICK = 0x04;
        private const int HID_USAGE_GAMEPAD = 0x05;
        private static Guid _hidClassGuid = Guid.Empty;

        public static bool IsConnected(string devicePath)
        {
            return EnumerateDevices().Any(x => x.Path == devicePath);
        }

        public static HidDevice GetDevice(string devicePath)
        {
            return Enumerate(devicePath).FirstOrDefault();
        }

        public static IEnumerable<HidDevice> Enumerate()
        {
            return EnumerateDevices().Select(x => new HidDevice(x.Path, x.Description));
        }

        public static IEnumerable<HidDevice> Enumerate(string devicePath)
        {
            return EnumerateDevices().Where(x => x.Path == devicePath).Select(x => new HidDevice(x.Path, x.Description));
        }

        public static IEnumerable<HidDevice> Enumerate(int vendorId, params int[] productIds)
        {
            return EnumerateDevices().Select(x => new HidDevice(x.Path, x.Description)).Where(x => x.Attributes.VendorId == vendorId && 
                                                                                  productIds.Contains(x.Attributes.ProductId));
        }

        public static IEnumerable<HidDevice> Enumerate(int[] vendorIds, params int[] productIds)
        {
            return EnumerateDevices().Select(x => new HidDevice(x.Path, x.Description)).Where(x => vendorIds.Contains(x.Attributes.VendorId) &&
                                                                                  productIds.Contains(x.Attributes.ProductId));
        }

        public static IEnumerable<HidDevice> EnumerateDS4(VidPidInfo[] devInfo)
        {
            int iEnumeratedDevCount = 0;
            List<HidDevice> foundDevs = new List<HidDevice>();
            int devInfoLen = devInfo.Length;
            IEnumerable<DeviceInfo> temp = EnumerateDevices();
            for (var devEnum = temp.GetEnumerator(); devEnum.MoveNext();)
            //for (int i = 0, len = temp.Count(); i < len; i++)
            {
                DeviceInfo x = devEnum.Current;
                //DeviceInfo x = temp.ElementAt(i);               
                HidDevice tempDev = new HidDevice(x.Path, x.Description, x.Parent);
                iEnumeratedDevCount++;
                bool found = false;
                for (int j = 0; !found && j < devInfoLen; j++)
                {
                    VidPidInfo tempInfo = devInfo[j];
                    if ((tempDev.Capabilities.Usage == HID_USAGE_GAMEPAD ||
                        tempDev.Capabilities.Usage == HID_USAGE_JOYSTICK ||
                        tempInfo.featureSet.HasFlag(VidPidFeatureSet.VendorDefinedDevice))  &&
                        tempDev.Attributes.VendorId == tempInfo.vid &&
                        tempDev.Attributes.ProductId == tempInfo.pid)
                    {
                        found = true;
                        foundDevs.Add(tempDev);
                    }
                }

                if (Global.DeviceOptions.VerboseLogMessages)
                {
                    if (found)
                    {
                        AppLogger.LogToGui($"HID#{iEnumeratedDevCount} CONNECTING to {x.Description}  VID={tempDev.Attributes.VendorHexId}  PID={tempDev.Attributes.ProductHexId}  Usage=0x{tempDev.Capabilities.Usage.ToString("X")}  Version=0x{tempDev.Attributes.Version.ToString("X")}  Path={x.Path}", false);
                    }
                    else
                    {
                        AppLogger.LogToGui($"HID#{iEnumeratedDevCount} Unknown device {x.Description}  VID={tempDev.Attributes.VendorHexId}  PID={tempDev.Attributes.ProductHexId}  Usage=0x{tempDev.Capabilities.Usage.ToString("X")}  Version=0x{tempDev.Attributes.Version.ToString("X")}  Path={x.Path}", false);
                    }
                }
            }

            if (Global.DeviceOptions.VerboseLogMessages && iEnumeratedDevCount > 0)
            {
                // This EnumerateDS4 method is called 3-4 times when a gamepad is connected. Print out "separator" log msg line between different enumeration loops to make the logfile easier to read
                AppLogger.LogToGui($"-------------------------", false);
            }

            return foundDevs;
        }

        public static IEnumerable<HidDevice> Enumerate(int vendorId)
        {
            return EnumerateDevices().Select(x => new HidDevice(x.Path, x.Description)).Where(x => x.Attributes.VendorId == vendorId);
        }

        /// <summary>
        /// Opens a device by its instance ID (e.g. the parent device of a HID
        /// sub-interface) in a fresh, class-agnostic device info set and reads
        /// its BusReportedDeviceDesc/DeviceDesc + Manufacturer properties.
        /// Used to get the real product name (e.g. "DualSense Edge Wireless
        /// Controller") when the HID interface itself only reports the
        /// generic Windows HID class driver description.
        /// </summary>
        private static (string description, string manufacturer) GetDeviceDescriptionFromInstanceId(string instanceId)
        {
            // IntPtr.Zero for the class GUID = "any device class", since the
            // parent node (typically the actual USB/Bluetooth composite
            // device) usually isn't itself a member of the HID class.
            var deviceInfoSet = NativeMethods.SetupDiCreateDeviceInfoList(IntPtr.Zero, 0);
            if (deviceInfoSet == IntPtr.Zero || deviceInfoSet.ToInt64() == NativeMethods.INVALID_HANDLE_VALUE)
            {
                return (null, null);
            }

            try
            {
                var deviceInfoData = CreateDeviceInfoData();
                bool opened = NativeMethods.SetupDiOpenDeviceInfo(
                    deviceInfoSet, instanceId, IntPtr.Zero, 0, ref deviceInfoData);

                if (!opened)
                {
                    return (null, null);
                }

                string description = GetBusReportedDeviceDescription(deviceInfoSet, ref deviceInfoData)
                                      ?? GetDeviceDescription(deviceInfoSet, ref deviceInfoData);
                string manufacturer = GetDeviceManufacturer(deviceInfoSet, ref deviceInfoData);

                return (string.IsNullOrWhiteSpace(description) ? null : description, manufacturer);
            }
            catch
            {
                return (null, null);
            }
            finally
            {
                NativeMethods.SetupDiDestroyDeviceInfoList(deviceInfoSet);
            }
        }

        private class DeviceInfo
        {
            public string Path { get; set; }
            public string Description { get; set; }
            public string Parent { get; set; }
        }

        private static IEnumerable<DeviceInfo> EnumerateDevices()
        {
            var devices = new List<DeviceInfo>();
            var hidClass = HidClassGuid;
            var deviceInfoSet = NativeMethods.SetupDiGetClassDevs(ref hidClass, null, 0, NativeMethods.DIGCF_PRESENT | NativeMethods.DIGCF_DEVICEINTERFACE);

            if (deviceInfoSet.ToInt64() != NativeMethods.INVALID_HANDLE_VALUE)
            {
                var deviceInfoData = CreateDeviceInfoData();
                var deviceIndex = 0;

                while (NativeMethods.SetupDiEnumDeviceInfo(deviceInfoSet, deviceIndex, ref deviceInfoData))
                {
                    deviceIndex += 1;

                    var deviceInterfaceData = new NativeMethods.SP_DEVICE_INTERFACE_DATA();
                    deviceInterfaceData.cbSize = Marshal.SizeOf(deviceInterfaceData);
                    var deviceInterfaceIndex = 0;

                    while (NativeMethods.SetupDiEnumDeviceInterfaces(deviceInfoSet, ref deviceInfoData, ref hidClass, deviceInterfaceIndex, ref deviceInterfaceData))
                    {
                        deviceInterfaceIndex++;
                        var devicePath = GetDevicePath(deviceInfoSet, deviceInterfaceData);
                        var parent = GetDeviceParent(deviceInfoSet, ref deviceInfoData);

                        var description = GetBusReportedDeviceDescription(deviceInfoSet, ref deviceInfoData) ?? 
                                          GetDeviceDescription(deviceInfoSet, ref deviceInfoData);
                        var manufacturer = GetDeviceManufacturer(deviceInfoSet, ref deviceInfoData);

                        // The generic Windows HID class driver frequently reports
                        // interface-level devices as just "HID-compliant game
                        // controller" - the real product name (e.g. "DualSense
                        // Edge Wireless Controller") lives on the PARENT device
                        // node (the actual USB/Bluetooth composite device), not
                        // on this HID sub-interface. The real HidHide client
                        // reads the name from there, which is why its list shows
                        // proper names while a naive per-interface query doesn't.
                        // Only bother walking up if what we already have looks
                        // like the generic fallback string, since that's the
                        // specific case this needs to fix.
                        bool looksGeneric = string.IsNullOrWhiteSpace(description) ||
                            description.IndexOf("HID-compliant", StringComparison.OrdinalIgnoreCase) >= 0;

                        if (looksGeneric && !string.IsNullOrWhiteSpace(parent))
                        {
                            var parentInfo = GetDeviceDescriptionFromInstanceId(parent);
                            if (parentInfo.description != null)
                            {
                                description = parentInfo.description;
                                if (string.IsNullOrWhiteSpace(manufacturer))
                                {
                                    manufacturer = parentInfo.manufacturer;
                                }
                            }
                        }

                        // HidHide's own client prefixes the device name with
                        // its manufacturer (e.g. "Sony Interactive
                        // Entertainment Wireless Controller") rather than
                        // showing just the bare product name - match that
                        // here so device names look the same as they do in
                        // HidHide directly.
                        if (!string.IsNullOrWhiteSpace(manufacturer) && !string.IsNullOrWhiteSpace(description) &&
                            !description.StartsWith(manufacturer, StringComparison.OrdinalIgnoreCase))
                        {
                            description = $"{manufacturer} {description}";
                        }

                        devices.Add(new DeviceInfo { Path = devicePath, Description = description, Parent = parent });
                    }
                }
                NativeMethods.SetupDiDestroyDeviceInfoList(deviceInfoSet);
            }
            return devices;
        }

        private static NativeMethods.SP_DEVINFO_DATA CreateDeviceInfoData()
        {
            var deviceInfoData = new NativeMethods.SP_DEVINFO_DATA();

            deviceInfoData.cbSize = Marshal.SizeOf(deviceInfoData);
            deviceInfoData.DevInst = 0;
            deviceInfoData.ClassGuid = Guid.Empty;
            deviceInfoData.Reserved = IntPtr.Zero;

            return deviceInfoData;
        }

        private static string GetDevicePath(IntPtr deviceInfoSet, NativeMethods.SP_DEVICE_INTERFACE_DATA deviceInterfaceData)
        {
            var bufferSize = 0;
            var interfaceDetail = new NativeMethods.SP_DEVICE_INTERFACE_DETAIL_DATA { Size = IntPtr.Size == 4 ? 4 + Marshal.SystemDefaultCharSize : 8 };

            NativeMethods.SetupDiGetDeviceInterfaceDetailBuffer(deviceInfoSet, ref deviceInterfaceData, IntPtr.Zero, 0, ref bufferSize, IntPtr.Zero);

            return NativeMethods.SetupDiGetDeviceInterfaceDetail(deviceInfoSet, ref deviceInterfaceData, ref interfaceDetail, bufferSize, ref bufferSize, IntPtr.Zero) ? 
                interfaceDetail.DevicePath : null;
        }

        public static Guid HidClassGuid
        {
            get
            {
                if (_hidClassGuid.Equals(Guid.Empty)) NativeMethods.HidD_GetHidGuid(ref _hidClassGuid);
                return _hidClassGuid;
            }
        }

        private static string GetDeviceDescription(IntPtr deviceInfoSet, ref NativeMethods.SP_DEVINFO_DATA devinfoData)
        {
            var descriptionBuffer = new byte[1024];

            var requiredSize = 0;
            var type = 0;

            NativeMethods.SetupDiGetDeviceRegistryProperty(deviceInfoSet,
                                                            ref devinfoData,
                                                            NativeMethods.SPDRP_DEVICEDESC,
                                                            ref type,
                                                            descriptionBuffer,
                                                            descriptionBuffer.Length,
                                                            ref requiredSize);

            return descriptionBuffer.ToUTF8String();
        }

        private static string GetBusReportedDeviceDescription(IntPtr deviceInfoSet, ref NativeMethods.SP_DEVINFO_DATA devinfoData)
        {
            var descriptionBuffer = new byte[1024];

            if (Environment.OSVersion.Version.Major > 5)
            {
                ulong propertyType = 0;
                var requiredSize = 0;

                var _continue = NativeMethods.SetupDiGetDeviceProperty(deviceInfoSet,
                                                                        ref devinfoData,
                                                                        ref NativeMethods.DEVPKEY_Device_BusReportedDeviceDesc,
                                                                        ref propertyType,
                                                                        descriptionBuffer,
                                                                        descriptionBuffer.Length,
                                                                        ref requiredSize,
                                                                        0);

                if (_continue) return descriptionBuffer.ToUTF16String();
            }
            return null;
        }

        private static string GetDeviceManufacturer(IntPtr deviceInfoSet, ref NativeMethods.SP_DEVINFO_DATA devinfoData)
        {
            var descriptionBuffer = new byte[1024];

            ulong propertyType = 0;
            var requiredSize = 0;

            var success = NativeMethods.SetupDiGetDeviceProperty(deviceInfoSet,
                                                                   ref devinfoData,
                                                                   ref NativeMethods.DEVPKEY_Device_Manufacturer,
                                                                   ref propertyType,
                                                                   descriptionBuffer,
                                                                   descriptionBuffer.Length,
                                                                   ref requiredSize,
                                                                   0);

            return success ? descriptionBuffer.ToUTF16String() : null;
        }

        private static string GetDeviceParent(IntPtr deviceInfoSet, ref NativeMethods.SP_DEVINFO_DATA devinfoData)
        {
            string result = string.Empty;

            var requiredSize = 0;
            ulong propertyType = 0;

            NativeMethods.SetupDiGetDeviceProperty(deviceInfoSet, ref devinfoData,
                                                        ref NativeMethods.DEVPKEY_Device_Parent, ref propertyType,
                                                        null, 0,
                                                        ref requiredSize, 0);

            if (requiredSize > 0)
            {
                var descriptionBuffer = new byte[requiredSize];
                NativeMethods.SetupDiGetDeviceProperty(deviceInfoSet, ref devinfoData,
                                                        ref NativeMethods.DEVPKEY_Device_Parent, ref propertyType,
                                                        descriptionBuffer, descriptionBuffer.Length,
                                                        ref requiredSize, 0);

                string tmp = System.Text.Encoding.Unicode.GetString(descriptionBuffer);
                if (tmp.EndsWith("\0"))
                {
                    tmp = tmp.Remove(tmp.Length - 1);
                }
                result = tmp;
            }

            return result;
        }
   }
}
