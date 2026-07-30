using System;
using System.IO;
using System.IO.Compression;

namespace DS4WinWPF.DS4Forms
{
    /// <summary>
    /// Reverse of ProfileShareHelper - takes a shared config zip (containing
    /// "profile.xml" + "actions.xml", the same fixed names ProfileShareHelper
    /// always writes) and installs both into the real locations the app
    /// already uses, then reloads them live:
    ///
    ///   - actions.xml  -> overwrites %appdata%\Padora\Actions.xml (the
    ///                     Actions.xml currently in use by the whole app)
    ///   - profile.xml  -> overwrites %appdata%\Padora\Profiles\{name}.xml
    ///                     for whichever profile is currently ACTIVE on the
    ///                     given controller slot, so the imported profile
    ///                     becomes the active profile without the user
    ///                     needing to rename/re-select anything.
    ///
    /// Everything happens through a temp folder that's deleted afterwards -
    /// the user never sees loose unzipped files, just the end result.
    /// </summary>
    internal static class ProfileImportHelper
    {
        public static void ImportShareZip(string zipPath, int deviceNum, DS4Windows.ControlService control)
        {
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
                throw new FileNotFoundException("Could not find the file to import.", zipPath);

            string appdata = DS4Windows.Global.appdatapath;
            string tempFolder = Path.Combine(Path.GetTempPath(), $"PadoraImport_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempFolder);

            try
            {
                ZipFile.ExtractToDirectory(zipPath, tempFolder);

                string extractedProfile = Path.Combine(tempFolder, "profile.xml");
                string extractedActions = Path.Combine(tempFolder, "actions.xml");

                if (!File.Exists(extractedProfile))
                    throw new FileNotFoundException("That zip doesn't contain a profile.xml.", extractedProfile);
                if (!File.Exists(extractedActions))
                    throw new FileNotFoundException("That zip doesn't contain an actions.xml.", extractedActions);

                // 1. Replace the app-wide Actions.xml that's currently in use.
                string actionsDestPath = Path.Combine(appdata, "Actions.xml");
                File.Copy(extractedActions, actionsDestPath, overwrite: true);

                // 2. Figure out which profile is currently active for this
                //    controller slot, and overwrite that profile's XML with
                //    the imported one - so the imported profile becomes the
                //    active profile in place, no renaming needed.
                string activeProfileName = DS4Windows.Global.ProfilePath[deviceNum];
                if (string.IsNullOrWhiteSpace(activeProfileName))
                {
                    activeProfileName = "Default";
                }

                string profilesDir = Path.Combine(appdata, "Profiles");
                Directory.CreateDirectory(profilesDir);
                string profileDestPath = Path.Combine(profilesDir, $"{activeProfileName}.xml");
                File.Copy(extractedProfile, profileDestPath, overwrite: true);

                // 3. Reload both from disk so the change takes effect
                //    immediately instead of needing an app restart.
                DS4Windows.Global.LoadActions();
                DS4Windows.Global.LoadProfile(deviceNum, false, control, false);
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempFolder))
                        Directory.Delete(tempFolder, recursive: true);
                }
                catch
                {
                    // Best-effort cleanup only - not worth surfacing an
                    // error over a stray temp folder when the import
                    // itself may have already succeeded.
                }
            }
        }
    }
}
