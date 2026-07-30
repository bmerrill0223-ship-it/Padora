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
using System.Linq;
using Nefarius.Drivers.HidHide;

namespace DS4WinWPF.DS4Control
{
    /// <summary>
    /// Thin adapter around the OFFICIAL Nefarius.Drivers.HidHide managed API
    /// (HidHideControlService), which is maintained by the exact same author
    /// as the HidHide driver itself.
    ///
    /// This replaces a hand-rolled implementation that talked to the driver
    /// via raw DeviceIoControl calls with manually-defined IOCTL codes and
    /// buffer layouts. That implementation had never been verified against
    /// the driver's real, non-public wire format and it showed: "Enable
    /// device hiding" silently failed to take effect even though the call
    /// appeared to succeed, and there was no way to know which specific
    /// IOCTL/struct/offset was wrong without the driver's actual source.
    /// Using the official package eliminates that whole class of bugs - any
    /// protocol detail is the package author's problem to keep correct, not
    /// something guessed at here.
    ///
    /// Keeps the exact same public method names/signatures the rest of the
    /// app (HidHideManagerViewModel) already calls, so nothing else needs to
    /// change.
    /// </summary>
    public class HidHideAPIDevice : IDisposable
    {
        private readonly HidHideControlService service;
        private bool opened;

        public HidHideAPIDevice()
        {
            service = new HidHideControlService();
        }

        /// <summary>
        /// True if the HidHide driver is installed and operational. The
        /// official API opens/closes its own handle internally per-call
        /// (it "will not block other configuration apps", per its own
        /// documentation), so this just probes IsInstalled/IsOperational
        /// rather than holding a persistent handle open the way the old
        /// hand-rolled version did.
        /// </summary>
        public bool IsOpen()
        {
            try
            {
                opened = service.IsInstalled && service.IsOperational;
                return opened;
            }
            catch (Exception)
            {
                opened = false;
                return false;
            }
        }

        public bool GetActiveState()
        {
            try
            {
                return service.IsActive;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public bool SetActiveState(bool state)
        {
            try
            {
                service.IsActive = state;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public bool GetWhiteListInverseState()
        {
            try
            {
                return service.IsAppListInverted;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public bool SetWhitelistInverseState(bool state)
        {
            try
            {
                service.IsAppListInverted = state;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public List<string> GetBlacklist()
        {
            try
            {
                return service.BlockedInstanceIds.ToList();
            }
            catch (Exception)
            {
                return new List<string>();
            }
        }

        /// <summary>
        /// Replaces the entire blocked-device list with the given set.
        /// The official API only exposes single add/remove operations, so
        /// this diffs against the driver's current list and applies the
        /// minimal set of Add/Remove calls needed to match, rather than a
        /// destructive clear-then-readd (which would momentarily un-hide
        /// every device, including ones that aren't actually changing).
        /// </summary>
        public bool SetBlacklist(List<string> instanceIds)
        {
            try
            {
                var desired = new HashSet<string>(
                    instanceIds ?? new List<string>(),
                    StringComparer.OrdinalIgnoreCase);
                var current = new HashSet<string>(
                    service.BlockedInstanceIds,
                    StringComparer.OrdinalIgnoreCase);

                foreach (string id in current)
                {
                    if (!desired.Contains(id))
                    {
                        service.RemoveBlockedInstanceId(id);
                    }
                }

                foreach (string id in desired)
                {
                    if (!current.Contains(id))
                    {
                        service.AddBlockedInstanceId(id);
                    }
                }

                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public List<string> GetWhitelist()
        {
            try
            {
                return service.ApplicationPaths.ToList();
            }
            catch (Exception)
            {
                return new List<string>();
            }
        }

        /// <summary>
        /// Replaces the entire whitelisted-application list with the given
        /// set, diffing against the driver's current list the same way
        /// SetBlacklist does.
        /// </summary>
        public bool SetWhitelist(List<string> paths)
        {
            try
            {
                var desired = new HashSet<string>(
                    paths ?? new List<string>(),
                    StringComparer.OrdinalIgnoreCase);
                var current = new HashSet<string>(
                    service.ApplicationPaths,
                    StringComparer.OrdinalIgnoreCase);

                foreach (string path in current)
                {
                    if (!desired.Contains(path))
                    {
                        service.RemoveApplicationPath(path);
                    }
                }

                foreach (string path in desired)
                {
                    if (!current.Contains(path))
                    {
                        // throwIfInvalid: false - a path saved from a previous
                        // session might point to an exe that's since been
                        // moved/uninstalled; don't hard-fail the whole apply
                        // over one stale whitelist entry.
                        service.AddApplicationPath(path, throwIfInvalid: false);
                    }
                }

                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public void Dispose()
        {
            // HidHideControlService doesn't implement IDisposable itself
            // (it opens/closes its own handle per-call internally), but this
            // class is used in `using` blocks throughout the rest of the app,
            // so keep implementing IDisposable as a no-op for compatibility.
        }
    }
}
