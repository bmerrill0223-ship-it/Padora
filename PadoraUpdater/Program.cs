/*
 * PadoraUpdater
 *
 * Small, purpose-built updater for Padora, replacing the archived/
 * incompatible Jays2Kings DS4Updater (which was built around unzipping
 * loose files over an existing install, not running an installer .exe).
 *
 * Calling convention matches what Padora's MainWindowsViewModel.LauchDS4Updater
 * already sends, so no changes are needed there beyond pointing the two
 * GitHub repo URLs at your own repo:
 *
 *   PadoraUpdater.exe -autolaunch [-user] --launchExe <PadoraExeFileName>
 *
 *   -autolaunch     : always present; this updater has no interactive mode
 *   -user           : present if Padora was NOT running elevated (informational)
 *   --launchExe X   : the exe name to relaunch after updating (e.g. "Padora.exe")
 *
 * Behavior (per requirements — mandatory, no skip):
 *   1. Query GitHub Releases for the latest tag
 *   2. Compare against the currently-installed Padora.exe file version
 *   3. If newer: show one brief "Updating Padora..." notice (no user choice,
 *      no changelog UI — release notes are posted on Discord instead),
 *      download the installer, run it fully silently, wait for it to finish
 *   4. Relaunch Padora (the exe named via --launchExe) and exit
 *
 * If no update is available, this exits immediately and relaunches Padora
 * without showing anything.
 */

using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Windows.Forms;

namespace PadoraUpdater
{
    internal static class Program
    {
        // ── Configuration — update these two to match your repo/release asset ──
        private const string GITHUB_REPO_API_URL =
            "https://api.github.com/repos/bmerrill0223-ship-it/Padora/releases/latest";
        private const string INSTALLER_ASSET_NAME = "PadoraSetup.exe";

        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string launchExeName = "Padora.exe";
            foreach (int i in Enumerable.Range(0, args.Length))
            {
                if (args[i] == "--launchExe" && i + 1 < args.Length)
                {
                    launchExeName = args[i + 1];
                }
            }

            string exeDir = AppContext.BaseDirectory;
            string padoraExePath = Path.Combine(exeDir, launchExeName);

            try
            {
                RunUpdateCheckAndApply(exeDir, padoraExePath).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                // Never block the user from launching Padora just because
                // the update check itself failed (network down, GitHub rate
                // limited, etc.) — log silently and continue to relaunch.
                try
                {
                    File.AppendAllText(
                        Path.Combine(exeDir, "PadoraUpdater.log"),
                        $"[{DateTime.Now}] Update check failed: {ex}\r\n");
                }
                catch { /* logging is best-effort */ }
            }

            RelaunchPadora(padoraExePath);
        }

        private static async Task RunUpdateCheckAndApply(string exeDir, string padoraExePath)
        {
            string latestVersion = await GetLatestVersionAsync();
            if (string.IsNullOrEmpty(latestVersion)) return; // couldn't check — just launch

            string currentVersion = File.Exists(padoraExePath)
                ? FileVersionInfo.GetVersionInfo(padoraExePath).FileVersion ?? "0.0.0.0"
                : "0.0.0.0";

            if (!IsNewer(latestVersion, currentVersion)) return; // already up to date

            // Mandatory update — no skip option. One brief, non-blocking-looking
            // notice so the user understands why Padora doesn't open instantly,
            // then the update proceeds automatically with no further input.
            using var notice = new UpdatingNoticeForm();
            notice.Show();
            Application.DoEvents();

            string installerPath = await DownloadInstallerAsync(latestVersion, exeDir);
            if (installerPath == null)
            {
                notice.Close();
                return; // download failed — fall through to launching the current version
            }

            RunInstallerSilently(installerPath);

            try { File.Delete(installerPath); } catch { /* best-effort cleanup */ }

            notice.Close();
        }

        private static async Task<string?> GetLatestVersionAsync()
        {
            using var http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("PadoraUpdater");

            HttpResponseMessage response = await http.GetAsync(GITHUB_REPO_API_URL);
            if (!response.IsSuccessStatusCode) return null;

            var release = await response.Content.ReadFromJsonAsync<GitHubReleaseInfo>();
            if (release?.TagName == null) return null;

            // Tags are expected in "vX.Y.Z" form, same convention the main
            // app already uses (TagName.Substring(1) in MainWindowsViewModel).
            return release.TagName.StartsWith("v", StringComparison.OrdinalIgnoreCase)
                ? release.TagName[1..]
                : release.TagName;
        }

        private static bool IsNewer(string latest, string current)
        {
            if (Version.TryParse(latest, out var latestVer) &&
                Version.TryParse(current, out var currentVer))
            {
                return latestVer > currentVer;
            }
            // Fall back to ordinal string comparison if either isn't a
            // parseable Version (matches the main app's existing
            // FileVersion.CompareTo(upstreamVersion) approach as a fallback).
            return string.CompareOrdinal(latest, current) > 0;
        }

        private static async Task<string?> DownloadInstallerAsync(string version, string exeDir)
        {
            try
            {
                string url = $"https://github.com/bmerrill0223-ship-it/Padora/releases/download/" +
                             $"v{version}/{INSTALLER_ASSET_NAME}";

                string destPath = Path.Combine(Path.GetTempPath(), INSTALLER_ASSET_NAME);

                using var http = new HttpClient();
                http.DefaultRequestHeaders.UserAgent.ParseAdd("PadoraUpdater");

                using HttpResponseMessage response = await http.GetAsync(url);
                if (!response.IsSuccessStatusCode) return null;

                await using (FileStream fs = new(destPath, FileMode.Create, FileAccess.Write))
                {
                    await response.Content.CopyToAsync(fs);
                }

                return destPath;
            }
            catch
            {
                return null;
            }
        }

        private static void RunInstallerSilently(string installerPath)
        {
            // /VERYSILENT + /SUPPRESSMSGBOXES + /NORESTART: standard Inno Setup
            // silent-install switches — no UI, no prompts, no reboot nag.
            // /SP- skips the "This will install... Do you wish to continue?"
            // prompt Inno Setup shows by default.
            //
            // The installer is responsible for installing into the same
            // Program Files location and leaving %appdata% (profiles,
            // settings) completely untouched — that's an Inno Setup script
            // concern, not something this updater needs to manage.
            var psi = new ProcessStartInfo
            {
                FileName        = installerPath,
                Arguments       = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-",
                UseShellExecute = true,
                Verb            = "runas",
            };

            using Process? proc = Process.Start(psi);
            proc?.WaitForExit();
        }

        private static void RelaunchPadora(string padoraExePath)
        {
            try
            {
                if (File.Exists(padoraExePath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName        = padoraExePath,
                        UseShellExecute = true,
                        WorkingDirectory = Path.GetDirectoryName(padoraExePath) ?? "",
                    });
                }
            }
            catch { /* if this fails, the user can still launch Padora manually */ }
        }
    }

    /// <summary>Minimal DTO for the one GitHub Releases field we need.</summary>
    internal class GitHubReleaseInfo
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }
    }

    /// <summary>
    /// Tiny, borderless "Updating Padora..." notice shown only when an update
    /// is actually being applied. No buttons, no user input — mandatory
    /// update means there is nothing for the user to click.
    /// </summary>
    internal class UpdatingNoticeForm : Form
    {
        public UpdatingNoticeForm()
        {
            Text            = "Padora";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition   = FormStartPosition.CenterScreen;
            Width           = 340;
            Height          = 120;
            ControlBox      = false;
            MaximizeBox     = false;
            MinimizeBox     = false;
            TopMost         = true;

            var label = new Label
            {
                Text      = "Updating Padora, please wait…",
                Dock      = DockStyle.Fill,
                TextAlign = System.Drawing.ContentAlignment.MiddleCenter,
                Font      = new System.Drawing.Font("Segoe UI", 10f),
            };
            Controls.Add(label);
        }
    }
}
