namespace Portal.AiHost.Server.WebUi;

/// <summary>
/// Embedded static HTML, CSS, and JS assets for the home-network browser interface.
/// </summary>
internal static class WebUiAssets
{
    internal const string IndexHtml = """
<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>Portal AI Host — Home Network</title>
  <link rel="stylesheet" href="/ui/app.css">
</head>
<body>
  <div class="shell">
    <header class="topbar" role="banner">
      <div class="brand">
        <span class="brand-mark" aria-hidden="true"></span>
        <span class="brand-title">Portal AI Host</span>
      </div>
      <nav class="nav-tabs" role="tablist" aria-label="Pages">
        <button class="nav-tab" role="tab" data-page="pairing" aria-selected="true" title="Pair this browser or switch session (Alt+1)">
          <span class="nav-icon" aria-hidden="true">&#128273;</span>
          <span>Sign in</span>
        </button>
        <button class="nav-tab" role="tab" data-page="jobs" aria-selected="false" title="View and manage jobs (Alt+2)">
          <span class="nav-icon" aria-hidden="true">&#9881;</span>
          <span>Jobs</span>
        </button>
        <button class="nav-tab" role="tab" data-page="downloads" aria-selected="false" title="Inspect and control model downloads (Alt+3)">
          <span class="nav-icon" aria-hidden="true">&#8681;</span>
          <span>Downloads</span>
        </button>
        <button class="nav-tab" role="tab" data-page="health" aria-selected="false" title="Check host status and diagnostics (Alt+4)">
          <span class="nav-icon" aria-hidden="true">&#10003;</span>
          <span>Health</span>
        </button>
      </nav>
      <div class="session-pill" id="session-pill" title="Current browser session mode">Not signed in</div>
    </header>

    <main class="content" id="main-content" tabindex="-1">
      <section class="page-card" id="page-panel" aria-live="polite">
        <div class="page-header">
          <h1 class="page-title" id="page-title">Sign in</h1>
          <div class="status-chip" id="status-chip" data-kind="info">
            <span class="status-dot" aria-hidden="true"></span>
            <span id="status-word">Loading</span>
          </div>
        </div>

        <p class="status-line" id="status-line">Checking host status...</p>

        <div class="pairing-form" id="pairing-form" hidden>
          <label class="field-label" for="pairing-code-input">6-digit pairing code</label>
          <input id="pairing-code-input" class="code-input" type="text" inputmode="numeric" maxlength="7" autocomplete="one-time-code" placeholder="000 000" aria-label="6-digit pairing code">
        </div>

        <div class="metrics-grid" id="metrics-grid" hidden></div>

        <div class="action-bar" id="action-bar" role="group" aria-label="Page actions"></div>
      </section>
    </main>
  </div>
  <script src="/ui/app.js" defer></script>
</body>
</html>
""";

    internal const string AppCss = """
:root {
  --text-primary: rgba(0, 0, 0, 0.90);
  --text-secondary: rgba(0, 0, 0, 0.61);
  --text-disabled: rgba(0, 0, 0, 0.36);
  --accent-fill: #005FB8;
  --accent-text: #003E92;
  --on-accent: #FFFFFF;
  --selection-tint: rgba(0, 95, 184, 0.14);
  --window-bg: #F3F3F3;
  --card-bg: rgba(255, 255, 255, 0.72);
  --control-bg: rgba(255, 255, 255, 0.85);
  --control-stroke: rgba(0, 0, 0, 0.08);
  --hover-fill: rgba(0, 0, 0, 0.04);
  --pressed-fill: rgba(0, 0, 0, 0.07);
  --critical: #C42B1C;
  --success: #0F7B0F;
  --caution: #9D5D00;
  --motion-fast: 83ms;
  --motion-normal: 167ms;
  --motion-nav: 250ms;
  --motion-settle: cubic-bezier(.45, 0, .1, 1);
  --radius-control: 4px;
  --radius-card: 8px;
  --shadow-card: 0 2px 6px rgba(0, 0, 0, 0.04);
}

@media (prefers-color-scheme: dark) {
  :root {
    --text-primary: rgba(255, 255, 255, 1.0);
    --text-secondary: rgba(255, 255, 255, 0.79);
    --text-disabled: rgba(255, 255, 255, 0.36);
    --accent-fill: #4CC2FF;
    --accent-text: #99EBFF;
    --on-accent: #000000;
    --selection-tint: rgba(76, 194, 255, 0.22);
    --window-bg: #202020;
    --card-bg: rgba(255, 255, 255, 0.05);
    --control-bg: rgba(255, 255, 255, 0.07);
    --control-stroke: rgba(255, 255, 255, 0.08);
    --hover-fill: rgba(255, 255, 255, 0.06);
    --pressed-fill: rgba(255, 255, 255, 0.04);
    --critical: #FF99A4;
    --success: #6CCB5F;
    --caution: #FCE100;
    --shadow-card: 0 2px 8px rgba(0, 0, 0, 0.22);
  }
}

@media (prefers-reduced-motion: reduce) {
  :root {
    --motion-fast: 0ms;
    --motion-normal: 80ms;
    --motion-nav: 80ms;
  }
}

* {
  box-sizing: border-box;
}

body {
  margin: 0;
  min-height: 100vh;
  background: var(--window-bg);
  color: var(--text-primary);
  font-family: "Segoe UI Variable", "Segoe UI", system-ui, -apple-system, sans-serif;
  font-size: 14px;
  line-height: 20px;
}

.shell {
  max-width: 920px;
  margin: 0 auto;
  padding: 20px 16px 32px;
}

.topbar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 20px;
}

.brand {
  display: flex;
  align-items: center;
  gap: 8px;
}

.brand-mark {
  width: 12px;
  height: 12px;
  border-radius: 3px;
  background: var(--accent-fill);
}

.brand-title {
  font-size: 16px;
  line-height: 22px;
  font-weight: 600;
}

.nav-tabs {
  display: flex;
  align-items: center;
  gap: 4px;
}

.nav-tab {
  position: relative;
  display: inline-flex;
  align-items: center;
  gap: 6px;
  height: 32px;
  padding: 0 12px;
  border: 1px solid transparent;
  border-radius: var(--radius-control);
  background: transparent;
  color: var(--text-primary);
  font: inherit;
  font-weight: 600;
  cursor: pointer;
  transition: background var(--motion-fast) var(--motion-settle), border-color var(--motion-fast) var(--motion-settle);
}

.nav-tab:hover {
  background: var(--hover-fill);
}

.nav-tab[aria-selected="true"] {
  background: var(--selection-tint);
  color: var(--accent-text);
}

.nav-tab[aria-selected="true"]::after {
  content: "";
  position: absolute;
  left: 10px;
  right: 10px;
  bottom: 0;
  height: 3px;
  border-radius: 2px;
  background: var(--accent-fill);
}

.session-pill {
  padding: 4px 10px;
  border-radius: 999px;
  border: 1px solid var(--control-stroke);
  background: var(--card-bg);
  color: var(--text-secondary);
  font-size: 12px;
  line-height: 16px;
}

.page-card {
  background: var(--card-bg);
  border: 1px solid var(--control-stroke);
  border-radius: var(--radius-card);
  box-shadow: var(--shadow-card);
  padding: 24px;
  transition: opacity var(--motion-nav) var(--motion-settle), transform var(--motion-nav) var(--motion-settle);
}

.page-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 12px;
}

.page-title {
  margin: 0;
  font-size: 20px;
  line-height: 28px;
  font-weight: 600;
}

.status-chip {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 4px 10px;
  border-radius: 999px;
  border: 1px solid var(--control-stroke);
  font-size: 12px;
  line-height: 16px;
  font-weight: 600;
}

.status-dot {
  width: 8px;
  height: 8px;
  border-radius: 50%;
  background: var(--text-secondary);
}

.status-chip[data-kind="ready"] .status-dot { background: var(--success); }
.status-chip[data-kind="warning"] .status-dot { background: var(--caution); }
.status-chip[data-kind="error"] .status-dot { background: var(--critical); }
.status-chip[data-kind="locked"] .status-dot { background: var(--caution); }

.status-line {
  margin: 0 0 16px;
  color: var(--text-secondary);
}

.pairing-form {
  display: flex;
  flex-direction: column;
  gap: 8px;
  max-width: 240px;
  margin-bottom: 16px;
}

.field-label {
  font-size: 12px;
  line-height: 16px;
  color: var(--text-secondary);
}

.code-input {
  height: 36px;
  padding: 0 12px;
  border: 1px solid var(--control-stroke);
  border-radius: var(--radius-control);
  background: var(--control-bg);
  color: var(--text-primary);
  font-family: "Cascadia Mono", Consolas, monospace;
  font-size: 16px;
  letter-spacing: 0.14em;
}

.code-input:focus {
  outline: none;
  border-bottom: 2px solid var(--accent-fill);
}

.metrics-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(140px, 1fr));
  gap: 12px;
  margin-bottom: 20px;
}

.metric-tile {
  padding: 12px;
  border: 1px solid var(--control-stroke);
  border-radius: var(--radius-card);
  background: var(--control-bg);
}

.metric-value {
  font-size: 20px;
  line-height: 28px;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
}

.metric-label {
  font-size: 12px;
  line-height: 16px;
  color: var(--text-secondary);
}

.action-bar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
}

.btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  min-width: 112px;
  height: 32px;
  padding: 0 14px;
  border: 1px solid var(--control-stroke);
  border-radius: var(--radius-control);
  background: var(--control-bg);
  color: var(--text-primary);
  font: inherit;
  font-weight: 600;
  cursor: pointer;
  transition: background var(--motion-fast) var(--motion-settle), transform var(--motion-fast) var(--motion-settle);
}

.btn:hover:not(:disabled) {
  background: var(--hover-fill);
}

.btn:active:not(:disabled) {
  background: var(--pressed-fill);
  transform: scale(0.99);
}

.btn-primary {
  background: var(--accent-fill);
  border-color: var(--accent-fill);
  color: var(--on-accent);
}

.btn-primary:hover:not(:disabled) {
  filter: brightness(1.06);
  background: var(--accent-fill);
}

.btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}
""";

    internal const string AppJs = """
(() => {
  const pages = {
    pairing: { title: "Sign in", endpoint: "/web/api/state/pairing" },
    jobs: { title: "Jobs", endpoint: "/web/api/state/jobs" },
    downloads: { title: "Downloads", endpoint: "/web/api/state/downloads" },
    health: { title: "Health", endpoint: "/web/api/state/health" },
  };

  let currentPage = "pairing";

  const titleEl = document.getElementById("page-title");
  const statusChipEl = document.getElementById("status-chip");
  const statusWordEl = document.getElementById("status-word");
  const statusLineEl = document.getElementById("status-line");
  const pairingFormEl = document.getElementById("pairing-form");
  const codeInputEl = document.getElementById("pairing-code-input");
  const metricsGridEl = document.getElementById("metrics-grid");
  const actionBarEl = document.getElementById("action-bar");
  const sessionPillEl = document.getElementById("session-pill");
  const tabs = Array.from(document.querySelectorAll(".nav-tab"));

  function setActiveTab(page) {
    currentPage = page;
    for (const tab of tabs) {
      tab.setAttribute("aria-selected", String(tab.dataset.page === page));
    }
    titleEl.textContent = pages[page].title;
  }

  function formatStatusKind(kind) {
    const k = String(kind || "info").toLowerCase();
    statusChipEl.dataset.kind = k;
    statusWordEl.textContent = k.charAt(0).toUpperCase() + k.slice(1);
  }

  function renderMetrics(page, state) {
    metricsGridEl.innerHTML = "";
    const tiles = [];
    if (page === "jobs") {
      tiles.push(["Running", state.activeJobCount ?? 0]);
      tiles.push(["Queued", state.queuedJobCount ?? 0]);
      tiles.push(["Completed", state.completedJobCount ?? 0]);
    } else if (page === "downloads") {
      tiles.push(["Active", state.activeDownloadCount ?? 0]);
      tiles.push(["Paused", state.pausedDownloadCount ?? 0]);
      tiles.push(["Failed", state.failedDownloadCount ?? 0]);
      tiles.push(["Progress", `${state.overallProgressPercent ?? 0}%`]);
    } else if (page === "health") {
      tiles.push(["Host", state.hostName || "This PC"]);
      tiles.push(["Port", state.port ?? "-"]);
      tiles.push(["Loaded models", state.loadedModelCount ?? 0]);
    }
    if (tiles.length === 0) {
      metricsGridEl.hidden = true;
      return;
    }
    metricsGridEl.hidden = false;
    for (const [label, value] of tiles) {
      const tile = document.createElement("div");
      tile.className = "metric-tile";
      const val = document.createElement("div");
      val.className = "metric-value";
      val.textContent = String(value);
      const lbl = document.createElement("div");
      lbl.className = "metric-label";
      lbl.textContent = label;
      tile.append(val, lbl);
      metricsGridEl.appendChild(tile);
    }
  }

  function renderActions(state) {
    actionBarEl.innerHTML = "";
    const primary = state.primaryAction;
    if (primary) {
      const btn = document.createElement("button");
      btn.className = "btn btn-primary";
      btn.type = "button";
      btn.textContent = primary.label;
      btn.disabled = !primary.enabled;
      btn.title = primary.tooltip || primary.label;
      btn.addEventListener("click", () => handleAction(primary.id));
      actionBarEl.appendChild(btn);
    }

    for (const ctrl of state.controls || []) {
      if (!ctrl.visible || ctrl.id === "code-input") continue;
      if (primary && ctrl.id === primary.id) continue;
      const btn = document.createElement("button");
      btn.className = "btn";
      btn.type = "button";
      btn.textContent = ctrl.label;
      btn.disabled = !ctrl.enabled;
      btn.title = ctrl.enabled
        ? (ctrl.tooltip || ctrl.label)
        : (ctrl.disabledReason || ctrl.tooltip || ctrl.label);
      btn.addEventListener("click", () => handleAction(ctrl.id));
      actionBarEl.appendChild(btn);
    }
  }

  async function handleAction(actionId) {
    if (actionId === "go-pairing") {
      await loadPage("pairing");
      return;
    }
    if (actionId === "open-jobs") {
      await loadPage("jobs");
      return;
    }
    if (actionId === "guest-continue") {
      await fetch("/web/api/session/guest", { method: "POST" });
      await loadPage("jobs");
      return;
    }
    if (actionId === "sign-out") {
      await fetch("/web/api/session/signout", { method: "POST" });
      await loadPage("pairing");
      return;
    }
    if (actionId.startsWith("refresh-") || actionId === "retry-network") {
      await loadPage(currentPage);
      return;
    }
    await loadPage(currentPage);
  }

  async function loadPage(page) {
    setActiveTab(page);
    try {
      const res = await fetch(pages[page].endpoint, { cache: "no-store" });
      const state = await res.json();
      formatStatusKind(state.statusKind);
      statusLineEl.textContent = state.statusLine || "";
      if (state.sessionMode) {
        const labels = {
          Unauthenticated: "Not signed in",
          GuestReadOnly: "Guest (read-only)",
          PairedDevice: state.pairedDeviceName ? `Paired: ${state.pairedDeviceName}` : "Paired",
        };
        sessionPillEl.textContent = labels[state.sessionMode] || state.sessionMode;
      }
      const codeCtrl = (state.controls || []).find((c) => c.id === "code-input");
      pairingFormEl.hidden = !(page === "pairing" && codeCtrl && codeCtrl.visible);
      if (codeCtrl) {
        codeInputEl.disabled = !codeCtrl.enabled;
        codeInputEl.title = codeCtrl.enabled ? codeCtrl.tooltip : (codeCtrl.disabledReason || codeCtrl.tooltip);
      }
      renderMetrics(page, state);
      renderActions(state);
    } catch {
      formatStatusKind("error");
      statusLineEl.textContent = "Could not reach the host PC on your home network.";
    }
  }

  for (const tab of tabs) {
    tab.addEventListener("click", () => loadPage(tab.dataset.page));
  }

  document.addEventListener("keydown", (e) => {
    if (e.altKey && e.key === "1") { e.preventDefault(); loadPage("pairing"); }
    if (e.altKey && e.key === "2") { e.preventDefault(); loadPage("jobs"); }
    if (e.altKey && e.key === "3") { e.preventDefault(); loadPage("downloads"); }
    if (e.altKey && e.key === "4") { e.preventDefault(); loadPage("health"); }
  });

  loadPage("pairing");
})();
""";
}
