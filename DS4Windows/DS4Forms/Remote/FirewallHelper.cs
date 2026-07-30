using System;
using NetFwTypeLib;

namespace DS4WinWPF.DS4Forms.Remote
{
    /// <summary>
    /// Adds (or reuses) a Windows Firewall inbound rule that allows phones
    /// on the same LAN to reach Padora's Remote Control server.
    ///
    /// Without this, Windows Firewall silently drops the phone's inbound
    /// connection attempt by default - the PC's own browser can still
    /// reach the server fine (that traffic never leaves the machine), so
    /// the failure only shows up for the actual phone, which is a
    /// confusing thing for a user to debug on their own. Doing this
    /// programmatically means every user gets a working setup out of the
    /// box, without needing to run netsh/PowerShell themselves.
    ///
    /// Uses the same NetFwTypeLib COM API that "Allow an app through
    /// Windows Firewall" and third-party installers use under the hood.
    /// </summary>
    internal static class FirewallHelper
    {
        private const string RuleName = "Padora Remote Control";

        /// <summary>
        /// Ensures an inbound TCP rule exists for the given port. Safe to
        /// call every time the server starts - if the rule already exists
        /// this is a no-op rather than creating duplicates.
        /// </summary>
        /// <returns>
        /// true if a rule exists (either already present or just added),
        /// false if it couldn't be added (e.g. not running elevated) -
        /// callers should treat false as "the server may still work if a
        /// rule was added manually or already exists some other way,
        /// but we couldn't guarantee it here."
        /// </returns>
        public static bool EnsureRuleExists(int port)
        {
            try
            {
                var policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
                var policy = (INetFwPolicy2)Activator.CreateInstance(policyType);

                const int wantedProfiles = (int)NET_FW_PROFILE_TYPE2_.NET_FW_PROFILE2_PRIVATE
                    | (int)NET_FW_PROFILE_TYPE2_.NET_FW_PROFILE2_PUBLIC;

                foreach (INetFwRule existingRule in policy.Rules)
                {
                    if (existingRule.Name != RuleName) continue;

                    if (existingRule.Enabled && (existingRule.Profiles & wantedProfiles) == wantedProfiles)
                    {
                        return true; // already correctly set up from a previous run
                    }

                    // Rule exists but is stale (e.g. created by an earlier
                    // version of this code that only covered the Private
                    // profile) - fix it in place rather than leaving it
                    // silently wrong forever.
                    existingRule.Profiles = wantedProfiles;
                    existingRule.Enabled = true;
                    return true;
                }

                var ruleType = Type.GetTypeFromProgID("HNetCfg.FWRule");
                var rule = (INetFwRule)Activator.CreateInstance(ruleType);

                rule.Name = RuleName;
                rule.Description = "Allows phones on the same network to reach Padora's Remote Control feature.";
                rule.Protocol = (int)NET_FW_IP_PROTOCOL_.NET_FW_IP_PROTOCOL_TCP;
                rule.LocalPorts = port.ToString();
                rule.Direction = NET_FW_RULE_DIRECTION_.NET_FW_RULE_DIR_IN;
                rule.Action = NET_FW_ACTION_.NET_FW_ACTION_ALLOW;
                rule.Enabled = true;
                // Private AND Public. Ideally this would be Private-only
                // (a coffee shop WiFi network shouldn't get this port
                // opened), but in practice a lot of home routers/networks
                // get classified as "Public" by Windows even though
                // they're really someone's home LAN - especially if the
                // user never explicitly clicked "trust this network" when
                // first connecting. Restricting to Private-only silently
                // defeats the entire point of this feature for anyone in
                // that situation: the rule "succeeds" but the phone still
                // can't connect, with no obvious reason why. Since this
                // only opens one specific port for one specific purpose
                // (not a blanket "allow everything" rule), the tradeoff is
                // worth it for a feature that needs to reliably work.
                rule.Profiles = (int)NET_FW_PROFILE_TYPE2_.NET_FW_PROFILE2_PRIVATE
                    | (int)NET_FW_PROFILE_TYPE2_.NET_FW_PROFILE2_PUBLIC;
                rule.InterfaceTypes = "All";

                policy.Rules.Add(rule);
                return true;
            }
            catch (Exception)
            {
                // Most common cause: Padora isn't running elevated, and
                // modifying firewall rules requires admin rights. Rather
                // than making the user relaunch the *entire app* elevated
                // (easy to skip, annoying every time Padora updates and
                // needs the rule re-added), ask Windows for a one-time UAC
                // prompt scoped to just this one command. If they approve
                // it, the rule gets added and every future run of Padora -
                // elevated or not - finds it already there via the check
                // above and never needs to prompt again.
                return TryAddRuleViaElevatedNetsh(port);
            }
        }

        /// <summary>
        /// Falls back to `netsh advfirewall firewall add rule`, launched as
        /// its own elevated child process (Verb = "runas"), so only that
        /// one command needs admin rights - not the whole app. Windows
        /// shows the standard UAC consent prompt for this process alone.
        /// </summary>
        private static bool TryAddRuleViaElevatedNetsh(int port)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "netsh",
                    Arguments = "advfirewall firewall add rule "
                        + $"name=\"{RuleName}\" dir=in action=allow protocol=TCP "
                        + $"localport={port} profile=private,public",
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                    CreateNoWindow = true,
                };

                using (var process = System.Diagnostics.Process.Start(psi))
                {
                    process.WaitForExit(15000);
                    return process.ExitCode == 0;
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // User clicked "No" on the UAC prompt (or it was suppressed
                // by policy) - not an error, just means the rule isn't
                // there this run. EnsureRuleExists will try again next
                // launch, and the caller's existing "couldn't confirm a
                // firewall rule" messaging already covers this case.
                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
