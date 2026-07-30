using System;
using System.IO;
using System.IO.Compression;

namespace DS4WinWPF.DS4Forms
{
    /// <summary>
    /// Builds a shareable zip out of whatever profile settings and special
    /// actions are currently configured, using the app's existing save
    /// logic (DS4Windows.Global.SaveProfile / SaveActions) so the exported
    /// files are byte-for-byte what "Save" would normally produce.
    ///
    /// The zip is built by writing to a temp subfolder, zipping it, then
    /// deleting the unzipped folder - so nothing but the final .zip is
    /// left behind under SharedConfigs.
    /// </summary>
    internal static class ProfileShareHelper
    {
        private const string SharedConfigsFolderName = "SharedConfigs";

        /// <summary>
        /// Saves the current profile (for the given device/profile editor)
        /// and the current special actions, bundles both XMLs into a zip
        /// named after <paramref name="shareName"/>, and returns the full
        /// path to that zip.
        /// </summary>
        /// <param name="deviceNum">Which controller slot's profile to save - same value ProfileEditor already uses when calling Global.SaveProfile.</param>
        /// <param name="shareName">User-entered name. Used for the profile's XML name, the zip's file name, and (via Discord's embed later, if ever re-added) the shared display name.</param>
        public static string CreateShareZip(int deviceNum, string shareName)
        {
            if (string.IsNullOrWhiteSpace(shareName))
                throw new ArgumentException("Share name can't be empty.", nameof(shareName));

            char[] invalid = Path.GetInvalidFileNameChars();
            if (shareName.IndexOfAny(invalid) != -1)
                throw new ArgumentException("Share name contains characters that aren't allowed in a file name.", nameof(shareName));

            string appdata = DS4Windows.Global.appdatapath;
            string sharedConfigsDir = Path.Combine(appdata, SharedConfigsFolderName);
            Directory.CreateDirectory(sharedConfigsDir);

            // Temp working folder - deleted once the zip is built, so this
            // never persists as loose files under SharedConfigs.
            string tempFolder = Path.Combine(sharedConfigsDir, $"_tmp_{shareName}_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempFolder);

            try
            {
                // 1. Save current in-memory profile settings to the real
                //    profile XML path the app already uses.
                DS4Windows.Global.SaveProfile(deviceNum, shareName);

                // 2. Make sure special actions are current on disk too.
                DS4Windows.Global.SaveActions();

                // 3. Copy both into the temp folder under fixed names, so
                //    the zip always contains "profile.xml" + "actions.xml"
                //    regardless of what the user named their profile.
                string profileSourcePath = Path.Combine(appdata, "Profiles", $"{shareName}.xml");
                string actionsSourcePath = Path.Combine(appdata, "Actions.xml");

                if (!File.Exists(profileSourcePath))
                    throw new FileNotFoundException("Could not find the saved profile to share.", profileSourcePath);
                if (!File.Exists(actionsSourcePath))
                    throw new FileNotFoundException("Could not find Actions.xml to share.", actionsSourcePath);

                File.Copy(profileSourcePath, Path.Combine(tempFolder, "profile.xml"), overwrite: true);
                File.Copy(actionsSourcePath, Path.Combine(tempFolder, "actions.xml"), overwrite: true);

                // 4. Zip it. If a previous share with the same name exists,
                //    overwrite it rather than erroring out.
                string zipPath = Path.Combine(sharedConfigsDir, $"{shareName}.zip");
                if (File.Exists(zipPath))
                    File.Delete(zipPath);

                ZipFile.CreateFromDirectory(tempFolder, zipPath, CompressionLevel.Optimal, includeBaseDirectory: false);

                return zipPath;
            }
            finally
            {
                // 5. Always clean up the temp folder, even if something
                //    above threw - never leave loose unzipped files behind.
                try
                {
                    if (Directory.Exists(tempFolder))
                        Directory.Delete(tempFolder, recursive: true);
                }
                catch
                {
                    // Best-effort cleanup - if this fails (e.g. file lock),
                    // it's just one stray temp folder, not worth surfacing
                    // as an error on top of a possibly-successful share.
                }
            }
        }
    }
}
