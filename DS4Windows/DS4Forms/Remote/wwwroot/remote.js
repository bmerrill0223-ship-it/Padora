(function () {
  "use strict";

  const statusEl = document.getElementById("connStatus");

  // Every control this page knows how to sync. "kind" determines how we
  // read/write the DOM element and how we format the on-screen value label.
  const FIELDS = [
    { id: "LSDeadZone", kind: "range", decimals: 2 },
    { id: "RSDeadZone", kind: "range", decimals: 2 },
    { id: "LSMaxZone", kind: "range", decimals: 2 },
    { id: "RSMaxZone", kind: "range", decimals: 2 },
    { id: "LSAntiDeadZone", kind: "range", decimals: 2 },
    { id: "RSAntiDeadZone", kind: "range", decimals: 2 },
    { id: "LSMaxOutput", kind: "range", decimals: 2 },
    { id: "RSMaxOutput", kind: "range", decimals: 2 },
    { id: "LSVerticalScale", kind: "range", decimals: 2 },
    { id: "RSVerticalScale", kind: "range", decimals: 2 },
    { id: "LSSens", kind: "range", decimals: 2 },
    { id: "RSSens", kind: "range", decimals: 2 },
    { id: "LSOutputCurveIndex", kind: "select" },
    { id: "RSOutputCurveIndex", kind: "select" },

    // Precision Tuner (mobile-only - no PC-side tab anymore)
    { id: "ADSTriggerButton", kind: "select" },
    { id: "FireTriggerButton", kind: "select" },
    { id: "HairTriggerEnabled", kind: "checkbox" },
    { id: "HairTriggerThreshold", kind: "range", decimals: 0 },

    { id: "RSShakeEnabled", kind: "checkbox" },
    { id: "RSShakeActivation", kind: "select" },
    { id: "RSShakePattern", kind: "select" },
    { id: "RSShakeRadius", kind: "range", decimals: 0 },
    { id: "RSShakeStrength", kind: "range", decimals: 1 },
    { id: "RSShakeSpeed", kind: "range", decimals: 0 },

    { id: "LSShakeEnabled", kind: "checkbox" },
    { id: "LSShakeActivation", kind: "select" },
    { id: "LSShakePattern", kind: "select" },
    { id: "LSShakeRadius", kind: "range", decimals: 0 },
    { id: "LSShakeStrength", kind: "range", decimals: 1 },
    { id: "LSShakeSpeed", kind: "range", decimals: 0 },

    { id: "HipfireEnabled", kind: "checkbox" },
    { id: "HipfirePattern", kind: "select" },
    { id: "HipfireStrength", kind: "range", decimals: 1 },
    { id: "HipfireSpeed", kind: "range", decimals: 1 },

    { id: "PadoraV1Enabled", kind: "checkbox" },
    { id: "PadoraV1Activation", kind: "select" },
    { id: "AimAssistMultiplier", kind: "range", decimals: 1 },
    { id: "AimAssistSmoothness", kind: "range", decimals: 2 },
    { id: "StickyAimStrength", kind: "range", decimals: 1 },

    { id: "RecoilEnabled", kind: "checkbox" },
    { id: "RecoilActivation", kind: "select" },
    { id: "VerticalRecoil", kind: "range", decimals: 0 },
    { id: "HorizontalRecoil", kind: "range", decimals: 0 },

    { id: "SlideCancelEnabled", kind: "checkbox" },
    { id: "SlideCancelButton", kind: "select" },
    { id: "SlideCancelDelay", kind: "range", decimals: 2 },

    { id: "AutoSprintEnabled", kind: "checkbox" },
    { id: "SprintDelay", kind: "range", decimals: 0 },
    { id: "SprintDirection", kind: "select" },

    { id: "RapidFireEnabled", kind: "checkbox" },
    { id: "RapidFireActivation", kind: "select" },
    { id: "RapidFireDelay", kind: "range", decimals: 0 },

    { id: "BunnyHopEnabled", kind: "checkbox" },
    { id: "BunnyHopActivation", kind: "select" },
    { id: "BunnyHopDelay", kind: "range", decimals: 0 },

    { id: "BreathEnabled", kind: "checkbox" },
    { id: "BreathDelay", kind: "range", decimals: 0 },
    { id: "BreathDuration", kind: "range", decimals: 0 },

    { id: "YYEnabled", kind: "checkbox" },
    { id: "YYButton", kind: "select" },
    { id: "YYDelayMs", kind: "range", decimals: 0 },
  ];

  const fieldById = Object.fromEntries(FIELDS.map((f) => [f.id, f]));

  let socket = null;
  let reconnectTimer = null;

  // Guards against feedback loops: when weApply a "state" message from
  // the server, we set the DOM element's value programmatically, which
  // would normally re-fire its "input"/"change" event and cause us to
  // send that same value straight back as if the user had changed it.
  // While true, incoming updates for that one field are applied silently.
  const applyingRemoteUpdate = new Set();

  function applyTheme(themeJson) {
    let theme;
    try {
      theme = JSON.parse(themeJson);
    } catch (e) {
      return;
    }

    const root = document.documentElement.style;
    if (theme.background) root.setProperty("--bg", theme.background);
    if (theme.backgroundRaised) root.setProperty("--bg-raised", theme.backgroundRaised);
    if (theme.foreground) root.setProperty("--fg", theme.foreground);
    if (theme.foregroundDim) root.setProperty("--fg-dim", theme.foregroundDim);
    if (theme.accent) root.setProperty("--accent", theme.accent);

    // These aren't sent by the server directly - derived here from
    // whether the background reads as light or dark, so tracks/inputs/
    // thumb borders stay legible against either theme.
    const isLight = isLightColor(theme.background);
    root.setProperty("--track", isLight ? "#d8d8dc" : "#3a3a3a");
    root.setProperty("--thumb-border", isLight ? "#00000033" : "#ffffffcc");
    root.setProperty("--input-border", isLight ? "#c8c8cc" : "#444444");
    root.setProperty("--input-bg", isLight ? "#ffffff" : "#262626");
  }

  function isLightColor(hex) {
    if (!hex) return false;
    const clean = hex.replace("#", "");
    if (clean.length !== 6) return false;
    const r = parseInt(clean.substring(0, 2), 16);
    const g = parseInt(clean.substring(2, 4), 16);
    const b = parseInt(clean.substring(4, 6), 16);
    // Standard perceived-brightness formula.
    const brightness = (r * 299 + g * 587 + b * 114) / 1000;
    return brightness > 150;
  }

  function setStatus(state) {
    statusEl.className = "status status--" + state;
    statusEl.textContent =
      state === "connected" ? "Connected" : state === "connecting" ? "Connecting…" : "Disconnected";
  }

  function formatDisplay(field, rawValue) {
    if (field.kind === "checkbox") return null;
    if (field.kind === "select") return null;
    const num = Number(rawValue);
    const text = Number.isFinite(num) ? num.toFixed(field.decimals) : rawValue;
    return field.suffix ? text + field.suffix : text;
  }

  function applyStateToDom(fieldId, rawValue) {
    const field = fieldById[fieldId];
    if (!field) return;

    const el = document.getElementById(fieldId);
    if (!el) return;

    applyingRemoteUpdate.add(fieldId);

    if (field.kind === "checkbox") {
      const checked = rawValue === "True" || rawValue === "true";
      el.checked = checked;
      const imgEl = document.getElementById(fieldId + "-img");
      if (imgEl) imgEl.src = checked ? "/on.png" : "/off.png";
    } else if (field.kind === "select") {
      el.value = rawValue;
    } else {
      el.value = rawValue;
      const valLabel = document.getElementById(fieldId + "-val");
      if (valLabel) valLabel.textContent = formatDisplay(field, rawValue);
    }

    // Release the guard after this tick, once the resulting DOM event (if
    // any) has already fired and been ignored.
    setTimeout(() => applyingRemoteUpdate.delete(fieldId), 0);
  }

  function sendSet(fieldId, rawValue) {
    if (!socket || socket.readyState !== WebSocket.OPEN) return;
    socket.send(JSON.stringify({ type: "set", field: fieldId, value: String(rawValue) }));
  }

  function wireControls() {
    FIELDS.forEach((field) => {
      const el = document.getElementById(field.id);
      if (!el) return;

      const eventName = field.kind === "range" ? "input" : "change";

      el.addEventListener(eventName, () => {
        if (applyingRemoteUpdate.has(field.id)) return; // this change came from the server, don't echo it back

        let value;
        if (field.kind === "checkbox") {
          value = el.checked;
          const imgEl = document.getElementById(field.id + "-img");
          if (imgEl) imgEl.src = el.checked ? "/on.png" : "/off.png";
        } else {
          value = el.value;
        }

        if (field.kind === "range") {
          const valLabel = document.getElementById(field.id + "-val");
          if (valLabel) valLabel.textContent = formatDisplay(field, value);
        }

        sendSet(field.id, value);
      });
    });
  }

  function connect() {
    setStatus("connecting");

    const proto = location.protocol === "https:" ? "wss:" : "ws:";
    socket = new WebSocket(proto + "//" + location.host + "/");

    socket.onopen = () => setStatus("connected");

    socket.onmessage = (evt) => {
      let msg;
      try {
        msg = JSON.parse(evt.data);
      } catch (e) {
        return;
      }
      if (msg.type === "state" && msg.field === "theme") {
        applyTheme(msg.value);
      } else if (msg.type === "state" && msg.field === "applyProfileResult") {
        showApplyResult(msg.value === "ok");
      } else if (msg.type === "state" && msg.field) {
        applyStateToDom(msg.field, msg.value);
      }
    };

    socket.onclose = () => {
      setStatus("disconnected");
      scheduleReconnect();
    };

    socket.onerror = () => {
      // onclose will also fire right after this - reconnect is handled there.
    };
  }

  function scheduleReconnect() {
    if (reconnectTimer) return;
    reconnectTimer = setTimeout(() => {
      reconnectTimer = null;
      connect();
    }, 2000);
  }

  // Tracks whichever button (top Save button or one of the per-section PT
  // Apply buttons) most recently sent an applyProfile request, so the single
  // applyProfileResult message coming back from the server can flash the
  // correct button rather than always assuming it's the top one.
  let lastAppliedBtn = null;

  function sendApplyProfile(btn) {
    if (!socket || socket.readyState !== WebSocket.OPEN) return;
    btn.classList.remove("applied", "apply-error");
    lastAppliedBtn = btn;
    socket.send(JSON.stringify({ type: "action", field: "applyProfile", value: "" }));
  }

  function wireApplyButton() {
    const btn = document.getElementById("applyProfileBtn");
    if (!btn) return;

    btn.addEventListener("click", () => sendApplyProfile(btn));
  }

  function showApplyResult(ok) {
    const btn = lastAppliedBtn || document.getElementById("applyProfileBtn");
    if (!btn) return;

    const isTopButton = btn.id === "applyProfileBtn";
    const okText = isTopButton ? "Saved!" : "Applied!";
    const failText = isTopButton ? "Save failed" : "Apply failed";
    const original = btn.dataset.originalLabel || btn.textContent;

    btn.classList.remove("applied", "apply-error");
    btn.classList.add(ok ? "applied" : "apply-error");
    btn.textContent = ok ? okText : failText;

    setTimeout(() => {
      btn.classList.remove("applied", "apply-error");
      btn.textContent = original;
    }, 1500);
  }

  function wirePrecisionTunerToggle() {
    const btn = document.getElementById("precisionTunerToggleBtn");
    const body = document.getElementById("precisionTunerBody");
    const label = document.getElementById("precisionTunerToggleLabel");
    if (!btn || !body) return;

    btn.addEventListener("click", () => {
      const isOpen = !body.hidden;
      body.hidden = isOpen;
      btn.setAttribute("aria-expanded", String(!isOpen));
      if (label) label.textContent = isOpen ? "Open Settings" : "Hide Settings";
    });
  }

  // Each per-section "Apply" button now does the SAME thing the top Save
  // button does: sends the applyProfile action to the server, which pushes
  // the full current profile (LS/RS curves + Precision Tuner values) live to
  // the controller. Precision Tuner fields already persist to disk the
  // instant they change (see PT.Save in RemoteControlServer.cs's
  // ApplyFieldFromPhone), but "saved to disk" and "pushed live to the
  // controller right now" are two different things - these buttons trigger
  // the latter, exactly like the original single Apply button used to.
  function wirePTApplyButtons() {
    const buttons = document.querySelectorAll(".pt-apply-btn");
    buttons.forEach((btn) => {
      btn.dataset.originalLabel = btn.textContent;
      btn.addEventListener("click", () => sendApplyProfile(btn));
    });
  }

  wireControls();
  wireApplyButton();
  wirePrecisionTunerToggle();
  wirePTApplyButtons();
  connect();
})();
