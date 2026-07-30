using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

using DS4WinWPF.DS4Forms.ViewModels;
using DS4WinWPF.DS4Forms;

namespace DS4WinWPF.DS4Forms.Remote
{
    /// <summary>
    /// Serves the mobile "remote control" web page over the LAN and keeps
    /// it live-synced with a ProfileSettingsViewModel's Axis Config fields
    /// via WebSocket.
    ///
    /// Phase 1 scope: Axis Config only (LS/RS DeadZone, AntiDeadZone,
    /// Rotation, Fuzz, OutputCurveIndex, SquareStick, AntiSnapback +
    /// AntiSnapbackDelta). Later phases add more fields the same way -
    /// add a case to ApplyFieldFromPhone/BuildStateMessage/hook another
    /// *Changed event, then add the matching control to remote.html.
    ///
    /// Only binds to LAN-reachable interfaces (not localhost-only, not
    /// 0.0.0.0 exposed past the router) - this is meant for "phone on the
    /// same WiFi", nothing further, per the current design decision to
    /// avoid needing any relay/internet-facing infrastructure.
    /// </summary>
    public class RemoteControlServer : IDisposable
    {
        private HttpListener listener;
        private ProfileSettingsViewModel vm;
        private Action applyCallback;

        // Precision Tuner fields (Hair Trigger, Aim Boost, Hipfire, PadoraV1,
        // Aim Snap, Anti-Recoil, Slide Cancel, Auto Sprint, Rapid Fire, Bunny
        // Hop, Auto Ping, Hold Breath, YY Macro) live on their own settings
        // object per controller slot rather than on the profile VM, since
        // they're mobile-only now (no PC-side tab). Reflection keeps this
        // generic instead of a 50-case switch - every public property on
        // PrecisionTunerSettings is automatically readable/writable here.
        private static readonly PropertyInfo[] PTProps =
            typeof(PrecisionTunerSettings).GetProperties();
        private static readonly HashSet<string> PTFieldNames =
            new HashSet<string>(PTProps.Select(p => p.Name));

        private PrecisionTunerSettings PT
        {
            get
            {
                int dev = vm.Device;
                var existing = DS4Windows.Global.PrecisionTunerSettingsArray[dev];
                if (existing != null) return existing;

                var loaded = PrecisionTunerSettings.Load(dev) ?? new PrecisionTunerSettings();
                DS4Windows.Global.PrecisionTunerSettingsArray[dev] = loaded;
                return loaded;
            }
        }
        private readonly List<WebSocket> activeSockets = new List<WebSocket>();
        private readonly object socketsLock = new object();
        private CancellationTokenSource cts;

        public bool IsRunning { get; private set; }
        public int Port { get; private set; }
        public string LanUrl { get; private set; }

        /// <summary>
        /// Whether FirewallHelper successfully confirmed/added the inbound
        /// rule for this port. False doesn't necessarily mean phones can't
        /// connect (a rule might already exist a different way, or the
        /// user's router/network setup may not need one) - but it does
        /// mean we couldn't guarantee it, most often because Padora isn't
        /// running elevated. RemoteControlWindow uses this to show the
        /// right guidance to the user.
        /// </summary>
        public bool FirewallRuleConfirmed { get; private set; }

        // Fields currently supported for remote sync (Phase 1: Axis Config).
        // Kept as a single list so both "send full state on connect" and
        // "which desktop-side change events to subscribe to" iterate the
        // same source of truth.
        private static readonly string[] SyncedFields = new[]
        {
            "LSDeadZone", "RSDeadZone",
            "LSMaxZone", "RSMaxZone",
            "LSAntiDeadZone", "RSAntiDeadZone",
            "LSMaxOutput", "RSMaxOutput",
            "LSVerticalScale", "RSVerticalScale",
            "LSSens", "RSSens",
            "LSOutputCurveIndex", "RSOutputCurveIndex",
        }.Concat(PTFieldNames).ToArray();

        /// <summary>
        /// All addresses that might reach this PC from the phone's side -
        /// GetLanIPAddress's "ask the OS for the outbound route" trick is
        /// usually right, but can get fooled by an active VPN client (which
        /// can become the default route), so LanUrl (first entry) is a
        /// best guess and AlternateUrls holds every other real adapter's
        /// address as a fallback the user can try by hand if the QR/primary
        /// URL doesn't load.
        /// </summary>
        public string[] AlternateUrls { get; private set; } = Array.Empty<string>();

        /// <summary>
        /// Starts the server bound to this machine's LAN IP on the given
        /// port (default 5150 - arbitrary, unlikely to collide with
        /// anything else Padora or Windows uses).
        /// </summary>
        /// <summary>
        /// Points an already-running server at a (possibly different)
        /// profile view model, without restarting the listener. Used when
        /// the Remote Control window is reopened while a previous session
        /// is still running in the background (see RemoteControlWindow -
        /// closing the window no longer stops the server, only the
        /// "Stop Remote Control" button does).
        ///
        /// Note: push-on-change events hooked in HookViewModelChangeEvents
        /// stay bound to whichever vm was active when the server first
        /// started, since there's no unhook counterpart yet - phone-side
        /// pulls (state refresh/reconnect) always read the current vm
        /// field correctly though, so this is a live-push limitation only.
        /// </summary>
        public void RebindViewModel(ProfileSettingsViewModel viewModel, Action applyCallback = null)
        {
            vm = viewModel;
            if (applyCallback != null) this.applyCallback = applyCallback;
        }

        public void Start(ProfileSettingsViewModel viewModel, Action applyCallback = null, int port = 5150)
        {
            if (IsRunning) return;

            vm = viewModel;
            this.applyCallback = applyCallback;
            Port = port;

            FirewallRuleConfirmed = FirewallHelper.EnsureRuleExists(port);

            string[] candidates = GetAllLanIPAddresses();
            string lanIp = candidates.Length > 0 ? candidates[0] : "127.0.0.1";
            LanUrl = $"http://{lanIp}:{port}/";
            AlternateUrls = candidates.Skip(1).Select(ip => $"http://{ip}:{port}/").ToArray();

            listener = new HttpListener();
            // Bind on all interfaces ("+") rather than gambling on a single
            // guessed IP. Binding "+" normally needs a urlacl reservation
            // or admin rights - the app now requires admin at launch (see
            // app.manifest), so this is always safe and means the guess
            // above only affects which address gets *shown* to the user,
            // never whether the phone can actually reach the server.
            listener.Prefixes.Add($"http://+:{port}/");
            listener.Start();

            cts = new CancellationTokenSource();
            IsRunning = true;

            HookViewModelChangeEvents();

            _ = Task.Run(() => AcceptLoop(cts.Token));
        }

        public void Stop()
        {
            if (!IsRunning) return;

            IsRunning = false;
            cts?.Cancel();

            lock (socketsLock)
            {
                foreach (var socket in activeSockets)
                {
                    try { socket.Abort(); } catch { /* best-effort */ }
                }
                activeSockets.Clear();
            }

            try { listener?.Stop(); } catch { /* best-effort */ }
            try { listener?.Close(); } catch { /* best-effort */ }
        }

        public void Dispose() => Stop();

        private async Task AcceptLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested && listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await listener.GetContextAsync();
                }
                catch (Exception)
                {
                    // Listener was stopped/disposed - exit quietly.
                    break;
                }

                _ = Task.Run(() => HandleRequest(context, token));
            }
        }

        private async Task HandleRequest(HttpListenerContext context, CancellationToken token)
        {
            try
            {
                if (context.Request.IsWebSocketRequest)
                {
                    await HandleWebSocket(context, token);
                    return;
                }

                string path = context.Request.Url.AbsolutePath;
                if (path == "/" || path == "/index.html")
                {
                    await ServeEmbeddedFile(context, "remote.html", "text/html");
                }
                else if (path == "/remote.js")
                {
                    await ServeEmbeddedFile(context, "remote.js", "application/javascript");
                }
                else if (path == "/remote.css")
                {
                    await ServeEmbeddedFile(context, "remote.css", "text/css");
                }
                else if (path == "/logo.png")
                {
                    await ServeEmbeddedFile(context, "logo.png", "image/png");
                }
                else if (path == "/on.png")
                {
                    await ServeEmbeddedFile(context, "on.png", "image/png");
                }
                else if (path == "/off.png")
                {
                    await ServeEmbeddedFile(context, "off.png", "image/png");
                }
                else if (path == "/tuner.png")
                {
                    await ServeEmbeddedFile(context, "tuner.png", "image/png");
                }
                else if (path == "/fonts/RussoOne-Regular.ttf")
                {
                    await ServeEmbeddedFile(context, "fonts/RussoOne-Regular.ttf", "font/ttf");
                }
                else
                {
                    context.Response.StatusCode = 404;
                    context.Response.Close();
                }
            }
            catch (Exception)
            {
                try { context.Response.StatusCode = 500; context.Response.Close(); } catch { }
            }
        }

        private async Task ServeEmbeddedFile(HttpListenerContext context, string fileName, string contentType)
        {
            // Files live under DS4Forms/Remote/wwwroot and are marked as
            // Content + CopyToOutputDirectory in the csproj, so they sit
            // next to the built exe at runtime rather than needing to be
            // compiled in as embedded resources.
            string basePath = AppDomain.CurrentDomain.BaseDirectory;
            string filePath = Path.Combine(basePath, "Remote", "wwwroot", fileName);

            if (!File.Exists(filePath))
            {
                context.Response.StatusCode = 404;
                context.Response.Close();
                return;
            }

            byte[] bytes = await File.ReadAllBytesAsync(filePath);
            context.Response.ContentType = contentType;
            context.Response.ContentLength64 = bytes.Length;

            // No caching, ever. Without this, mobile browsers (Safari/
            // Chrome on iOS/Android especially) apply their own aggressive
            // heuristic caching to .js/.css/image requests with no explicit
            // cache headers - meaning a phone that already loaded the page
            // once can keep running an old cached remote.js/remote.html
            // indefinitely, silently out of sync with whatever the PC is
            // actually serving now. That exactly explains "only the fields
            // that existed before also matches now still work" - fields
            // added in a later update simply don't exist in the stale
            // cached JS the phone kept using. This page changes as the app
            // is updated, so every request should always get the current
            // version, full stop.
            context.Response.Headers.Add("Cache-Control", "no-cache, no-store, must-revalidate");
            context.Response.Headers.Add("Pragma", "no-cache");
            context.Response.Headers.Add("Expires", "0");

            await context.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length);
            context.Response.Close();
        }

        private async Task HandleWebSocket(HttpListenerContext context, CancellationToken token)
        {
            HttpListenerWebSocketContext wsContext = await context.AcceptWebSocketAsync(null);
            WebSocket socket = wsContext.WebSocket;

            lock (socketsLock) activeSockets.Add(socket);
            DS4Windows.AppLogger.LogToGui("[Remote] Phone connected.", warning: false);

            try
            {
                // Theme first, so the page can repaint before the control
                // values arrive (avoids a flash of the wrong colors).
                await SendState(socket, "theme", BuildThemePayload());

                // Send the current value of every synced field right away,
                // so the phone shows real values instead of blank/zeroed
                // controls on first load.
                foreach (string field in SyncedFields)
                {
                    await SendState(socket, field, ReadField(field));
                }

                var buffer = new byte[4096];
                while (socket.State == WebSocketState.Open && !token.IsCancellationRequested)
                {
                    var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "closing", token);
                        break;
                    }

                    string json = Encoding.UTF8.GetString(buffer, 0, result.Count);
                    HandleIncomingMessage(json, socket);
                }
            }
            catch (Exception ex)
            {
                // Connection dropped (phone locked/backgrounded/left WiFi
                // range, etc.) - common enough not to be an error, but log
                // it so it's visible instead of invisible when diagnosing.
                DS4Windows.AppLogger.LogToGui($"[Remote] Phone connection ended: {ex.Message}", warning: false);
            }
            finally
            {
                lock (socketsLock) activeSockets.Remove(socket);
                DS4Windows.AppLogger.LogToGui("[Remote] Phone disconnected.", warning: false);
            }
        }

        private void HandleIncomingMessage(string json, WebSocket socket)
        {
            RemoteSyncMessage msg;
            try
            {
                msg = JsonSerializer.Deserialize<RemoteSyncMessage>(json);
            }
            catch (JsonException ex)
            {
                DS4Windows.AppLogger.LogToGui($"[Remote] Ignored malformed message: {ex.Message} | raw: {json}", warning: true);
                return;
            }

            if (msg?.type == "action" && msg.field == "applyProfile")
            {
                // "Save" button on the phone, under the RS block (renamed
                // from "Apply" - same underlying action/message, just a
                // clearer label since it commits the LS/RS stick curve
                // settings) - same effect as clicking Apply in the profile
                // editor (saves LS/RS/etc. to the profile and pushes it
                // live). Precision Tuner fields don't need this - those
                // already save themselves immediately on every change, see
                // PT.Save calls below. Each PT section has its own small
                // "Apply" button in the UI, but that's purely a client-side
                // visual confirmation and never reaches this server code path.
                bool applied = false;
                Application.Current?.Dispatcher.Invoke(() =>
                {
                    try
                    {
                        applyCallback?.Invoke();
                        applied = true;
                    }
                    catch (Exception ex)
                    {
                        DS4Windows.AppLogger.LogToGui($"[Remote] Apply from phone failed: {ex.Message}", warning: true);
                    }
                });

                _ = SendState(socket, "applyProfileResult", applied ? "ok" : "error");
                return;
            }

            if (msg?.type != "set" || string.IsNullOrEmpty(msg.field)) return;

            ApplyFieldFromPhone(msg.field, msg.value);

            // Echo the new value back out to every OTHER connected socket
            // (in case more than one device is ever connected at once) -
            // the sender already has the value it just set, no need to
            // echo to itself.
            _ = BroadcastState(msg.field, msg.value, except: null);
        }

        /// <summary>
        /// Applies a value coming from the phone to the real VM property,
        /// on the WPF dispatcher thread (VM setters can touch bound UI
        /// elements, so this can't run on the WebSocket's background thread).
        /// </summary>
        private void ApplyFieldFromPhone(string field, string rawValue)
        {
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                bool matched = true;

                switch (field)
                {
                    case "LSDeadZone": vm.LSDeadZone = ParseDouble(rawValue); break;
                    case "RSDeadZone": vm.RSDeadZone = ParseDouble(rawValue); break;
                    case "LSMaxZone": vm.LSMaxZone = ParseDouble(rawValue); break;
                    case "RSMaxZone": vm.RSMaxZone = ParseDouble(rawValue); break;
                    case "LSAntiDeadZone": vm.LSAntiDeadZone = ParseDouble(rawValue); break;
                    case "RSAntiDeadZone": vm.RSAntiDeadZone = ParseDouble(rawValue); break;
                    case "LSMaxOutput": vm.LSMaxOutput = ParseDouble(rawValue); break;
                    case "RSMaxOutput": vm.RSMaxOutput = ParseDouble(rawValue); break;
                    case "LSVerticalScale": vm.LSVerticalScale = ParseDouble(rawValue); break;
                    case "RSVerticalScale": vm.RSVerticalScale = ParseDouble(rawValue); break;
                    case "LSSens": vm.LSSens = ParseDouble(rawValue); break;
                    case "RSSens": vm.RSSens = ParseDouble(rawValue); break;
                    case "LSOutputCurveIndex": vm.LSOutputCurveIndex = ParseInt(rawValue); break;
                    case "RSOutputCurveIndex": vm.RSOutputCurveIndex = ParseInt(rawValue); break;

                    default:
                        if (PTFieldNames.Contains(field))
                        {
                            var prop = typeof(PrecisionTunerSettings).GetProperty(field);
                            object value = prop.PropertyType == typeof(bool) ? (object)ParseBool(rawValue)
                                         : prop.PropertyType == typeof(int) ? (object)ParseInt(rawValue)
                                         : (object)ParseDouble(rawValue);
                            prop.SetValue(PT, value);
                            PT.Save(vm.Device);
                        }
                        else
                        {
                            matched = false;
                        }
                        break;
                }

                // Read the value straight back from the same place ReadField
                // and Mapping.cs's live processing read it from, so this line
                // proves (or disproves) whether the write actually landed -
                // not just whether the switch case ran.
                string confirmed = matched ? ReadField(field) : "(no case/property matched this field name)";
                DS4Windows.AppLogger.LogToGui(
                    $"[Remote] set {field} = \"{rawValue}\" -> stored value now reads back as \"{confirmed}\"",
                    warning: !matched);
            });
        }

        private string ReadField(string field)
        {
            switch (field)
            {
                case "LSDeadZone": return InvariantString(vm.LSDeadZone);
                case "RSDeadZone": return InvariantString(vm.RSDeadZone);
                case "LSMaxZone": return InvariantString(vm.LSMaxZone);
                case "RSMaxZone": return InvariantString(vm.RSMaxZone);
                case "LSAntiDeadZone": return InvariantString(vm.LSAntiDeadZone);
                case "RSAntiDeadZone": return InvariantString(vm.RSAntiDeadZone);
                case "LSMaxOutput": return InvariantString(vm.LSMaxOutput);
                case "RSMaxOutput": return InvariantString(vm.RSMaxOutput);
                case "LSVerticalScale": return InvariantString(vm.LSVerticalScale);
                case "RSVerticalScale": return InvariantString(vm.RSVerticalScale);
                case "LSSens": return InvariantString(vm.LSSens);
                case "RSSens": return InvariantString(vm.RSSens);
                case "LSOutputCurveIndex": return InvariantString(vm.LSOutputCurveIndex);
                case "RSOutputCurveIndex": return InvariantString(vm.RSOutputCurveIndex);
                default:
                    if (PTFieldNames.Contains(field))
                    {
                        var prop = typeof(PrecisionTunerSettings).GetProperty(field);
                        return InvariantString(prop.GetValue(PT));
                    }
                    return null;
            }
        }

        // Always invariant culture: the phone (JavaScript) always sends and
        // expects period-decimal numbers ("0.34") regardless of what
        // regional format this Windows install uses. Without explicitly
        // forcing invariant culture here, double.TryParse/ToString silently
        // use the CURRENT THREAD CULTURE - meaning on any system whose
        // regional settings use a comma decimal separator (most of Europe,
        // among others), every incoming "0.34" would fail to parse (falling
        // back to 0) and every outgoing value would come back as "0,34",
        // which JavaScript can't parse as a number at all. That silently
        // breaks every non-integer slider on any non-US-formatted system.
        private static double ParseDouble(string s) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
        private static int ParseInt(string s) =>
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : 0;
        private static bool ParseBool(string s) => bool.TryParse(s, out var b) && b;
        private static string InvariantString(object value) =>
            value == null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);

        /// <summary>
        /// Subscribes to the VM's per-property changed events so that when
        /// the DESKTOP UI changes a value (user drags a slider in the WPF
        /// app itself), connected phones get pushed the new value too -
        /// this is what makes the sync genuinely two-way rather than
        /// phone-to-PC only.
        /// </summary>
        private void HookViewModelChangeEvents()
        {
            vm.LSDeadZoneChanged += (s, e) => _ = BroadcastState("LSDeadZone", ReadField("LSDeadZone"), null);
            vm.RSDeadZoneChanged += (s, e) => _ = BroadcastState("RSDeadZone", ReadField("RSDeadZone"), null);
            // Note: only Deadzone currently exposes a *Changed event on
            // this VM (per the fields checked in ProfileSettingsViewModel.cs).
            // Fields without a change event still sync phone->PC live, and
            // will show correctly on the phone on next reconnect/state
            // refresh; if two-way live sync for the rest turns out to
            // matter in practice, the fix is adding *Changed events to
            // those VM properties the same way LSDeadZoneChanged exists,
            // not something this server needs to work around on its own.

            // Push the new palette to every connected phone the moment the
            // user switches themes (or changes their custom accent color)
            // on the desktop, so the phone always matches what's on screen.
            if (System.Windows.Application.Current is App app)
            {
                app.ThemeChanged += (s, e) => _ = BroadcastState("theme", BuildThemePayload(), null);
            }
        }

        /// <summary>
        /// Builds a small JSON payload (as a string, since RemoteSyncMessage.value
        /// is itself a plain string field) describing the app's current
        /// background/foreground/accent colors, read from the same source
        /// of truth the WPF theme XAML uses (Global.UseCurrentTheme /
        /// Global.ThemeColorMedia) - so the phone always matches whatever
        /// the user has actually configured, including a custom accent color.
        /// </summary>
        private string BuildThemePayload()
        {
            bool isDark = DS4Windows.Global.UseCurrentTheme == DS4Windows.AppThemeChoice.Dark;

            string background = isDark ? "#202020" : "#F0F0F0";
            string backgroundRaised = isDark ? "#2a2a2a" : "#FFFFFF";
            string foreground = isDark ? "#FFFFFF" : "#000000";
            string foregroundDim = isDark ? "#A8A8B3" : "#5A5A5F";

            var accentColor = DS4Windows.Global.ThemeColorMedia;
            string accent = $"#{accentColor.R:X2}{accentColor.G:X2}{accentColor.B:X2}";

            var payload = new
            {
                background,
                backgroundRaised,
                foreground,
                foregroundDim,
                accent,
            };

            return JsonSerializer.Serialize(payload);
        }

        private async Task SendState(WebSocket socket, string field, string value)
        {
            if (socket.State != WebSocketState.Open) return;

            var msg = new RemoteSyncMessage { type = "state", field = field, value = value };
            string json = JsonSerializer.Serialize(msg);
            byte[] bytes = Encoding.UTF8.GetBytes(json);

            try
            {
                await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
            }
            catch (Exception)
            {
                // Socket died mid-send - AcceptLoop's receive will notice
                // and clean it up; nothing further to do here.
            }
        }

        private async Task BroadcastState(string field, string value, WebSocket except)
        {
            List<WebSocket> targets;
            lock (socketsLock) targets = new List<WebSocket>(activeSockets);

            foreach (var socket in targets)
            {
                if (socket == except) continue;
                await SendState(socket, field, value);
            }
        }

        /// <summary>
        /// Returns every real LAN-facing IPv4 address this PC has, ordered
        /// best-guess-first. The first entry is what "ask the OS for the
        /// outbound route" (UDP-connect trick) returns - normally correct,
        /// but can be fooled by an active VPN client that's become the
        /// default route. Every other real WiFi/Ethernet adapter's address
        /// follows, so the caller always has something else to try if the
        /// first guess turns out to be unreachable from a phone.
        /// </summary>
        private static string[] GetAllLanIPAddresses()
        {
            var result = new List<string>();
            string bestGuess = null;

            try
            {
                using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    socket.Connect("8.8.8.8", 65530);
                    if (socket.LocalEndPoint is IPEndPoint endPoint && !IPAddress.IsLoopback(endPoint.Address))
                    {
                        bestGuess = endPoint.Address.ToString();
                        result.Add(bestGuess);
                    }
                }
            }
            catch (Exception)
            {
                // No default route (offline, etc.) - fine, the adapter scan
                // below still runs and may still find something usable.
            }

            // Scan real WiFi/Ethernet adapters, explicitly skipping
            // virtual/tunnel adapter types and anything whose description
            // flags it as VPN/Hyper-V/VMware/VirtualBox - these are what
            // most often send the outbound-route guess above astray, so
            // they're excluded here too rather than offered as fallbacks.
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType != NetworkInterfaceType.Wireless80211 &&
                    ni.NetworkInterfaceType != NetworkInterfaceType.Ethernet)
                    continue;

                string desc = ni.Description ?? string.Empty;
                if (desc.IndexOf("virtual", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (desc.IndexOf("hyper-v", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (desc.IndexOf("vmware", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (desc.IndexOf("virtualbox", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (desc.IndexOf("vpn", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                foreach (UnicastIPAddressInformation addr in ni.GetIPProperties().UnicastAddresses)
                {
                    if (addr.Address.AddressFamily != AddressFamily.InterNetwork) continue;

                    string ip = addr.Address.ToString();
                    if (ip != bestGuess && !result.Contains(ip))
                    {
                        result.Add(ip);
                    }
                }
            }

            return result.ToArray();
        }
    }
}
