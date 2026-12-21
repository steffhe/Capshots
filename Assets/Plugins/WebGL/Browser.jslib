// Small helpers for the browser build. Called from Assets/Scripts/Browser.cs, and GoogleSignIn.cs for Sign in with Google.
mergeInto(LibraryManager.library, {
  // Whether CapshotsStartQrScan can work here: a secure page, a camera API and the browser's own QR detector
  CapshotsCanScanQr: function() {
    return window.isSecureContext && navigator.mediaDevices && navigator.mediaDevices.getUserMedia &&
      window.BarcodeDetector ? 1 : 0;
  },

  CapshotsStartQrScan: function() {
    if (window.capshotsQrScan || !window.isSecureContext || !navigator.mediaDevices ||
        !navigator.mediaDevices.getUserMedia || !window.BarcodeDetector) return 0;
    var detector;
    try { detector = new BarcodeDetector({ formats: ["qr_code"] }); }
    catch (e) { return 0; }
    var state = { stream: null, active: true };
    window.capshotsQrResult = "";
    window.capshotsQrScan = state;
    var overlay = document.createElement("div");
    overlay.style.cssText = "position:fixed;inset:0;z-index:2147483647;background:#07101d;color:white;display:flex;flex-direction:column;align-items:center;justify-content:center;gap:16px;padding:24px;box-sizing:border-box;font:18px sans-serif";
    var label = document.createElement("div");
    label.textContent = "Point the camera at a Capshots invite";
    var video = document.createElement("video");
    video.autoplay = true;
    video.playsInline = true;
    video.muted = true;
    video.style.cssText = "width:min(90vw,640px);max-height:65vh;object-fit:contain;background:#000";
    var cancel = document.createElement("button");
    cancel.textContent = "CANCEL";
    cancel.style.cssText = "min-width:160px;min-height:52px;font:inherit;cursor:pointer";
    overlay.appendChild(label);
    overlay.appendChild(video);
    overlay.appendChild(cancel);
    document.body.appendChild(overlay);
    state.finish = function(result) {
      if (!state.active) return;
      state.active = false;
      document.removeEventListener("visibilitychange", state.visibility);
      if (state.stream) state.stream.getTracks().forEach(function(track) { track.stop(); });
      video.srcObject = null;
      overlay.remove();
      if (window.capshotsQrScan === state) window.capshotsQrScan = null;
      window.capshotsQrResult = result;
    };
    state.visibility = function() { if (document.hidden) state.finish("cancel"); };
    document.addEventListener("visibilitychange", state.visibility);
    cancel.onclick = function() { state.finish("cancel"); };
    navigator.mediaDevices.getUserMedia({ video: { facingMode: { ideal: "environment" } }, audio: false })
      .then(function(stream) {
        if (!state.active) { stream.getTracks().forEach(function(track) { track.stop(); }); return; }
        state.stream = stream;
        video.srcObject = stream;
        return video.play();
      })
      .then(function() {
        if (!state.active) return;
        function scan() {
          if (!state.active) return;
          if (video.readyState < 2) { setTimeout(scan, 150); return; }
          detector.detect(video).then(function(codes) {
            if (!state.active) return;
            if (codes.length && codes[0].rawValue)
              state.finish(codes[0].rawValue.length <= 2048 ? "ok:" + codes[0].rawValue : "error:Invite is too long.");
            else setTimeout(scan, 150);
          }).catch(function() { state.finish("error:Camera scanning failed."); });
        }
        scan();
      })
      .catch(function() { state.finish("error:Camera unavailable or permission denied."); });
    return 1;
  },

  CapshotsPollQrScan: function() {
    var value = window.capshotsQrResult || "";
    window.capshotsQrResult = "";
    if (!value) return 0;
    var size = lengthBytesUTF8(value) + 1;
    var buffer = _malloc(size);
    stringToUTF8(value, buffer, size);
    return buffer;
  },

  CapshotsStopQrScan: function() {
    if (window.capshotsQrScan) window.capshotsQrScan.finish("");
    window.capshotsQrResult = "";
  },

  CapshotsVibrate: function(first, second) {
    try {
      if (!navigator.vibrate || (first && document.hidden)) return 0;
      return navigator.vibrate(second ? [first, 48, second] : first) ? 1 : 0;
    } catch (e) { return 0; }
  },

  // Sign in with Google (GoogleSignIn.cs): Google Identity Services' own button in a card over the
  // game, since only its button reliably returns an ID token. The result waits in
  // window.capshotsGoogleResult for CapshotsGoogleSignInResult: "token:...", "cancel:" or "error:...".
  CapshotsGoogleSignIn: function (clientIdPtr) {
    var clientId = UTF8ToString(clientIdPtr);
    window.capshotsGoogleResult = "";
    function finish(result) {
      window.capshotsGoogleResult = result;
      var old = document.getElementById("capshots-google");
      if (old) old.remove();
    }
    function show() {
      var old = document.getElementById("capshots-google");
      if (old) old.remove();
      var overlay = document.createElement("div");
      overlay.id = "capshots-google";
      overlay.style.cssText = "position:fixed;inset:0;z-index:2147483647;display:flex;align-items:center;justify-content:center;background:rgba(4,10,22,0.78);font-family:system-ui,sans-serif";
      var card = document.createElement("div");
      card.style.cssText = "background:#0f1b2e;color:#e8f1ff;padding:28px 32px;border-radius:16px;text-align:center;min-width:300px;box-shadow:0 12px 40px rgba(0,0,0,0.5)";
      var title = document.createElement("div");
      title.textContent = "Sign in to Capshots";
      title.style.cssText = "font-size:20px;font-weight:700;margin-bottom:18px";
      var slot = document.createElement("div");
      slot.style.cssText = "display:flex;justify-content:center;min-height:44px";
      var cancel = document.createElement("button");
      cancel.textContent = "Cancel";
      cancel.style.cssText = "margin-top:18px;background:none;border:1px solid rgba(255,255,255,0.3);color:#e8f1ff;border-radius:8px;padding:8px 22px;font-size:15px;cursor:pointer";
      cancel.onclick = function () { finish("cancel:"); };
      overlay.onclick = function (e) { if (e.target === overlay) finish("cancel:"); };
      card.appendChild(title);
      card.appendChild(slot);
      card.appendChild(cancel);
      overlay.appendChild(card);
      document.body.appendChild(overlay);
      try {
        google.accounts.id.initialize({
          client_id: clientId,
          ux_mode: "popup",
          callback: function (response) { finish(response && response.credential ? "token:" + response.credential : "error:no credential"); }
        });
        google.accounts.id.renderButton(slot, { theme: "filled_blue", size: "large", shape: "pill", text: "signin_with" });
      } catch (e) {
        finish("error:" + e);
      }
    }
    if (document.pointerLockElement && document.exitPointerLock) document.exitPointerLock();
    if (window.google && google.accounts && google.accounts.id) { show(); return; }
    var script = document.createElement("script");
    script.src = "https://accounts.google.com/gsi/client";
    script.async = true;
    script.onload = show;
    script.onerror = function () { finish("error:could not load Google Identity Services"); };
    document.head.appendChild(script);
  },
  CapshotsGoogleSignInResult: function () {
    var result = window.capshotsGoogleResult || "";
    window.capshotsGoogleResult = "";
    var size = lengthBytesUTF8(result) + 1;
    var buffer = _malloc(size);
    stringToUTF8(result, buffer, size);
    return buffer;
  },

  ReloadCapshotsPage: function () { window.location.reload(); },
  BrowserDisplayScale: function () {
    var c = Module.canvas;
    return c && c.width > 0 && c.clientWidth > 0 ? c.clientWidth / c.width : 1;
  },
  BrowserKeyboardOcclusion: function () {
    var c = Module.canvas, v = window.visualViewport;
    if (!c || !v) return 0;
    var r = c.getBoundingClientRect();
    return r.height > 0 ? Math.max(0, Math.min(1, (r.bottom - v.offsetTop - v.height) / r.height)) : 0;
  },
  GetBrowserRefreshEstimate: function () { return window.CapshotsPerformance ? window.CapshotsPerformance.refreshHz | 0 : 0; },
  GetBrowserCanvasPreference: function () { return window.CapshotsPerformance ? window.CapshotsPerformance.canvasPreference | 0 : 0; },
  GetBrowserAppliedCanvasPreference: function () { return window.CapshotsPerformance ? window.CapshotsPerformance.appliedCanvasPreference | 0 : 0; },
  SetBrowserCanvasPreference: function (value) {
    if (!window.CapshotsPerformance) return;
    window.CapshotsPerformance.canvasPreference = value;
    try { localStorage.setItem("capshots.canvasQuality", String(value)); } catch (e) {}
  },
  IsBrowserVisible: function () { return document.hidden ? 0 : 1; },
  GetBrowserWasmHeapMiB: function () { return typeof HEAPU8 !== "undefined" ? Math.round(HEAPU8.length / 1048576) : 0; },

  // On-demand local diagnostics only; no telemetry or network requests.
  GetBrowserDiagnosticInfo: function () {
    var canvas = Module.canvas;
    var info = (navigator.userAgent || "unknown") + " | DPR " + (window.devicePixelRatio || 1);
    if (canvas) info += " | canvas " + canvas.width + "x" + canvas.height;
    var perf = window.CapshotsPerformance;
    if (perf) info += " | observed refresh " + (perf.refreshHz || "unknown") + " Hz | canvas mode " + perf.appliedCanvasPreference;
    info += " | build optimization " + (window.CapshotsBuildOptimization || "unknown");
    if (navigator.hardwareConcurrency) info += " | browser logical processors " + navigator.hardwareConcurrency;
    if (navigator.deviceMemory) info += " | approximate device RAM " + navigator.deviceMemory + " GB";
    if (typeof HEAPU8 !== "undefined") info += " | WASM heap " + Math.round(HEAPU8.length / 1048576) + " MiB";
    try {
      var gl = Module.ctx;
      var ext = gl && gl.getExtension("WEBGL_debug_renderer_info");
      if (ext) info += " | renderer " + gl.getParameter(ext.UNMASKED_RENDERER_WEBGL);
    } catch (e) {}
    if (/SwiftShader|llvmpipe|software rasterizer/i.test(info)) info += " | software renderer suspected";
    var size = lengthBytesUTF8(info) + 1;
    var buffer = _malloc(size);
    stringToUTF8(info, buffer, size);
    return buffer;
  },

  // Whether the browser has the mouse locked to the game. Unity's Cursor.lockState only reports
  // what the game last asked for, so it can't tell when the browser releases the mouse on Escape.
  IsBrowserPointerLocked: function () {
    return document.pointerLockElement ? 1 : 0;
  },

  // While on, closing or reloading the tab asks "Leave site?" first, so a stray Ctrl+W or
  // Ctrl+R doesn't drop the player out of a match.
  SetBrowserLeaveWarning: function (enabled) {
    if (!Module.leaveWarning) {
      Module.leaveWarning = function (e) { e.preventDefault(); e.returnValue = ""; };
    }
    window.removeEventListener("beforeunload", Module.leaveWarning);
    if (enabled) window.addEventListener("beforeunload", Module.leaveWarning);
  },

  // Phones and tablets: the main pointer is a finger. Touchscreen laptops have a mouse or
  // trackpad as their main pointer, so they keep the keyboard and mouse controls.
  IsBrowserTouchDevice: function () {
    return window.matchMedia && window.matchMedia("(pointer: coarse)").matches ? 1 : 0;
  },

  // The kind of pointer used last: 0 none yet, 1 mouse or trackpad, 2 finger or pen.
  // Pointer events say which it was; the mouse events browsers make up for taps don't count.
  GetBrowserPointerType: function () {
    if (!Module.pointerTypeListener) {
      Module.lastPointerType = 0;
      Module.pointerTypeListener = function (e) {
        Module.lastPointerType = e.pointerType === "mouse" ? 1 : 2;
      };
      document.addEventListener("pointerdown", Module.pointerTypeListener, true);
      document.addEventListener("pointermove", Module.pointerTypeListener, true);
    }
    return Module.lastPointerType;
  },

  // Takes ?code= (an invite link's room code) out of the address bar once it's been used, so
  // coming back to the menu or reloading doesn't join that match again
  ClearBrowserUrlQuery: function () {
    if (window.history && window.history.replaceState) {
      window.history.replaceState(null, "", window.location.pathname + window.location.hash);
    }
  },

  // Copies text to the clipboard (an invite link). Browsers allow it shortly after a click.
  CopyBrowserText: function (text) {
    var value = UTF8ToString(text);
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(value).catch(function () {});
      return;
    }
    var area = document.createElement("textarea");
    area.value = value;
    document.body.appendChild(area);
    area.select();
    try { document.execCommand("copy"); } catch (e) {}
    document.body.removeChild(area);
  },

  // Web Share is available on supported browsers after a user gesture. A cancelled
  // share is intentional; other failures fall back to the same clipboard behavior.
  ShareBrowserInvite: function (text) {
    var value = UTF8ToString(text);
    function copy() {
      if (navigator.clipboard && navigator.clipboard.writeText) {
        navigator.clipboard.writeText(value).catch(function () {});
      } else {
        var area = document.createElement('textarea');
        area.value = value;
        document.body.appendChild(area);
        area.select();
        try { document.execCommand('copy'); } catch (e) {}
        document.body.removeChild(area);
      }
    }
    if (navigator.share) {
      try {
        navigator.share({ title: 'Join Capshots', url: value }).catch(function (error) {
          if (!error || error.name !== 'AbortError') copy();
        });
        return;
      } catch (e) {}
    }
    copy();
  },

  // The controller in use, read straight from the browser's Gamepad API (BrowserGamepad.cs): its 4
  // stick axes, then its first 17 buttons (0 to 1; the triggers in between). Returns 0 if none is
  // connected, 1 for one with the browser's "standard" layout, 2 for any other.
  //
  // Chrome on Android lays out every controller in the standard order, even one it doesn't know,
  // which it reports as having no mapping ("") all the same. (Android is spotted even with the
  // browser's "desktop site" setting on, which makes the phone claim to be a Linux computer.) So there every controller counts as
  // standard: otherwise an unknown one (some Bluetooth pads) would be read as a joystick, and
  // nothing in the game would answer it.
  //
  // Phones often list other devices as controllers too (Android's fingerprint sensor shows up as
  // one in Chrome), so the first in the list isn't always the real one. The controller in use is
  // the last one a button was pressed on; until then, the likeliest: one with the standard layout
  // and a full set of buttons and sticks.
  ReadBrowserGamepad: function (values) {
    if (!navigator.getGamepads) return 0;
    var pads = navigator.getGamepads();
    // Android: said in the user agent, or (with "desktop site" on, which hides it there) by the
    // browser's platform hints, or a touch screen on Linux, which is what Android then claims to be
    var ua = navigator.userAgent || "";
    var hints = navigator.userAgentData;
    var android = /Android/i.test(ua)
      || (hints && /Android/i.test(hints.platform || ""))
      || (navigator.maxTouchPoints > 0 && /Linux/i.test(ua) && !/CrOS/i.test(ua));
    var standard = function (p) { return p.mapping === "standard" || android; };
    // Which controllers had a button down last time: only a new press counts, so a device that
    // always reports a button held can't take over
    var held = Module.gamepadHeld || (Module.gamepadHeld = {});
    var pressedOn = -1, pressedScore = -1, best = -1, bestScore = -1;
    for (var i = 0; i < pads.length; i++) {
      var p = pads[i];
      if (!p || !p.connected) { held[i] = false; continue; }
      var down = false;
      for (var k = 0; k < p.buttons.length; k++) {
        if (p.buttons[k] && (p.buttons[k].pressed || p.buttons[k].value > 0.5)) { down = true; break; }
      }
      var score = (standard(p) ? 4 : 0) + (p.buttons.length >= 16 ? 2 : 0) + (p.axes.length >= 4 ? 1 : 0);
      if (down && !held[i] && (pressedOn < 0 || score > pressedScore)) { pressedOn = i; pressedScore = score; }
      held[i] = down;
      if (score > bestScore) { bestScore = score; best = i; }
    }
    if (best < 0) { Module.gamepadIndex = -1; return 0; }
    var current = Module.gamepadIndex;
    var currentPad = current !== undefined && current >= 0 ? pads[current] : null;
    if (!currentPad || !currentPad.connected) { current = best; currentPad = null; }
    // A press moves to that controller, unless it has fewer buttons and sticks than the one in use
    // (touching the fingerprint sensor mustn't take over from the real controller)
    if (pressedOn >= 0 && pressedOn !== current && (!currentPad || pressedScore >= Module.gamepadScore)) current = pressedOn;
    var chosen = pads[current];
    Module.gamepadScore = (standard(chosen) ? 4 : 0) + (chosen.buttons.length >= 16 ? 2 : 0) + (chosen.axes.length >= 4 ? 1 : 0);
    Module.gamepadIndex = current;

    var pad = pads[current];
    var base = values >> 2;
    for (var a = 0; a < 4; a++) HEAPF32[base + a] = a < pad.axes.length ? pad.axes[a] : 0;
    for (var b = 0; b < 17; b++) {
      var button = b < pad.buttons.length ? pad.buttons[b] : null;
      var value = button ? button.value : 0;
      // Some controllers report a pressed button with no value; the triggers keep theirs
      if (button && button.pressed && b !== 6 && b !== 7) value = 1;
      HEAPF32[base + 4 + b] = value;
    }
    return standard(pad) ? 1 : 2;
  },

  // Which of the browser's controllers ReadBrowserGamepad reads, or -1 for none
  GetBrowserGamepadIndex: function () {
    return Module.gamepadIndex === undefined ? -1 : Module.gamepadIndex;
  },

  // How many controllers the browser lists, the real one and any others
  GetBrowserGamepadCount: function () {
    if (!navigator.getGamepads) return 0;
    var pads = navigator.getGamepads(), count = 0;
    for (var i = 0; i < pads.length; i++) if (pads[i] && pads[i].connected) count++;
    return count;
  },

  // The name the browser gives the controller in use, for the console and the on-screen notice
  GetBrowserGamepadName: function () {
    var name = "";
    var i = Module.gamepadIndex;
    if (navigator.getGamepads && i !== undefined && i >= 0) {
      var pad = navigator.getGamepads()[i];
      var platform = (navigator.userAgentData && navigator.userAgentData.platform) || navigator.platform || "";
      if (pad && pad.connected) name = pad.id + " (mapping: " + (pad.mapping || "none") + ", " + pad.buttons.length + " buttons, "
        + pad.axes.length + " axes, platform: " + platform + ", touch: " + (navigator.maxTouchPoints || 0) + ")";
    }
    var size = lengthBytesUTF8(name) + 1;
    var buffer = _malloc(size);
    stringToUTF8(name, buffer, size);
    return buffer;
  }
});
