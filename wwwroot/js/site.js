// ==========================================================================
// MaterialsAlstar Redesign_v2 — Runtime Engine
// Theme, Collapsible Rail, Offline Sync Pill, Ctrl+K Command Palette,
// Camera QR Scanner, Slide-Over Traceability Drawer, Mobile Table Cards
// ==========================================================================

(function () {
    "use strict";

    function resolveUrl(path) {
        if (typeof window.alstarUrl === "function") return window.alstarUrl(path);
        return path;
    }

    function escapeHtml(str) {
        return String(str ?? "")
            .replace(/&/g, "&amp;")
            .replace(/</g, "&lt;")
            .replace(/>/g, "&gt;")
            .replace(/"/g, "&quot;")
            .replace(/'/g, "&#39;");
    }

    document.addEventListener("DOMContentLoaded", () => {
        initThemeToggle();
        initSidebarCollapse();
        initHrisSidebarFlyout();
        initNetworkSyncPill();
        initCommandPalette();
        initSlideOverDrawer();
        initResponsiveTables();
        initTraceabilityClicks();
        initYardLocationSelectors();
    });

    // ----------------------------------------------------------------------
    // 1. Dual Adaptive Theme (Field Daylight <-> Control Room Dark)
    // ----------------------------------------------------------------------
    function initThemeToggle() {
        const btn = document.getElementById("alstarThemeToggle");
        const icon = document.getElementById("alstarThemeIcon");
        if (!btn) return;

        function applyIcon(theme) {
            if (!icon) return;
            icon.className = theme === "control-room" ? "bi bi-sun-fill text-amber" : "bi bi-moon-stars-fill";
        }

        const current = document.documentElement.getAttribute("data-theme") || "daylight";
        applyIcon(current);

        btn.addEventListener("click", () => {
            const next = document.documentElement.getAttribute("data-theme") === "control-room" ? "daylight" : "control-room";
            document.documentElement.setAttribute("data-theme", next);
            applyIcon(next);
            try { localStorage.setItem("alstar_theme", next); } catch (e) {}
        });
    }

    // ----------------------------------------------------------------------
    // 2. Collapsible Desktop Sidebar Rail
    // ----------------------------------------------------------------------
    function initSidebarCollapse() {
        const shell = document.getElementById("alstarShell");
        const toggle = document.getElementById("alstarSidebarToggle");
        if (!shell || !toggle) return;

        function syncToggleMeta() {
            const collapsed = shell.classList.contains("sidebar-collapsed");
            toggle.setAttribute("aria-expanded", collapsed ? "false" : "true");
            toggle.setAttribute("title", collapsed ? "Expand Sidebar" : "Collapse Sidebar");
        }

        try {
            if (localStorage.getItem("alstar_sidebar") === "collapsed") {
                shell.classList.add("sidebar-collapsed");
            }
        } catch (e) {}

        syncToggleMeta();

        toggle.addEventListener("click", () => {
            shell.classList.toggle("sidebar-collapsed");
            syncToggleMeta();
            const flyout = document.getElementById("alstarHrisFlyout");
            if (flyout) flyout.hidden = true;
            try {
                localStorage.setItem("alstar_sidebar", shell.classList.contains("sidebar-collapsed") ? "collapsed" : "expanded");
            } catch (e) {}
        });
    }

    function initHrisSidebarFlyout() {
        const trigger = document.getElementById("hubHrisSidebarTrigger");
        const flyout = document.getElementById("alstarHrisFlyout");
        if (!trigger || !flyout) return;

        let hideTimer = null;

        function positionFlyout() {
            const rect = trigger.getBoundingClientRect();
            const flyoutHeight = flyout.offsetHeight || 260;
            const maxTop = Math.max(12, window.innerHeight - flyoutHeight - 12);
            const top = Math.min(Math.max(12, Math.round(rect.top - 4)), maxTop);
            flyout.style.left = `${Math.round(rect.right + 12)}px`;
            flyout.style.top = `${top}px`;
        }

        function showFlyout() {
            if (hideTimer) {
                clearTimeout(hideTimer);
                hideTimer = null;
            }
            flyout.hidden = false;
            positionFlyout();
        }

        function scheduleHide() {
            if (hideTimer) clearTimeout(hideTimer);
            hideTimer = setTimeout(() => {
                flyout.hidden = true;
            }, 130);
        }

        trigger.addEventListener("mouseenter", showFlyout);
        trigger.addEventListener("focusin", showFlyout);
        trigger.addEventListener("mouseleave", scheduleHide);
        trigger.addEventListener("focusout", scheduleHide);

        flyout.addEventListener("mouseenter", () => {
            if (hideTimer) {
                clearTimeout(hideTimer);
                hideTimer = null;
            }
        });
        flyout.addEventListener("mouseleave", scheduleHide);

        window.addEventListener("resize", () => { flyout.hidden = true; });
        window.addEventListener("scroll", () => { flyout.hidden = true; }, true);
        document.addEventListener("keydown", (e) => {
            if (e.key === "Escape") flyout.hidden = true;
        });
    }

    // ----------------------------------------------------------------------
    // 3. Yard WiFi Online / Offline Sync Pill
    // ----------------------------------------------------------------------
    function initNetworkSyncPill() {
        const pill = document.getElementById("alstarSyncPill");
        if (!pill) return;
        const label = pill.querySelector(".alstar-sync-label");

        function update() {
            const online = navigator.onLine !== false;
            pill.classList.toggle("offline", !online);
            if (label) label.textContent = online ? "Synced" : "Offline Mode";
        }
        window.addEventListener("online", update);
        window.addEventListener("offline", update);
        update();
    }

    // ----------------------------------------------------------------------
    // 4. Global Slide-Over Inspector & Heat # Traceability Drawer
    // ----------------------------------------------------------------------
    function initSlideOverDrawer() {
        const drawer = document.getElementById("alstarSlideOver");
        const backdrop = document.getElementById("alstarSlideOverBackdrop");
        const closeBtn = document.getElementById("alstarSlideOverClose");
        const titleEl = document.getElementById("alstarSlideOverTitle");
        const subEl = document.getElementById("alstarSlideOverSub");
        const badgeEl = document.getElementById("alstarSlideOverBadge");
        const bodyEl = document.getElementById("alstarSlideOverBody");

        function close() {
            if (drawer) drawer.hidden = true;
            if (backdrop) backdrop.hidden = true;
        }

        function open({ title, subtitle, badge, html }) {
            if (!drawer || !backdrop) return;
            if (titleEl) titleEl.textContent = title || "Inspector";
            if (subEl) subEl.textContent = subtitle || "";
            if (badgeEl) {
                if (badge) { badgeEl.textContent = badge; badgeEl.hidden = false; }
                else { badgeEl.hidden = true; }
            }
            if (bodyEl) bodyEl.innerHTML = html || "";
            backdrop.hidden = false;
            drawer.hidden = false;
        }

        async function openTraceability(heat, bomId) {
            open({
                title: heat ? `Heat # ${heat}` : `BOM ${bomId}`,
                subtitle: "ABSA / B31.3 Chain-of-Custody Traceability",
                badge: "TRACEABILITY",
                html: `<div class="text-center py-5 text-muted"><div class="spinner-border spinner-border-sm me-2"></div>Stitching cross-log chain of custody...</div>`
            });
            try {
                const params = new URLSearchParams();
                if (heat) params.set("heat", heat);
                if (bomId) params.set("bomId", bomId);
                const resp = await fetch(resolveUrl(`/api/traceability?${params.toString()}`));
                if (!resp.ok) throw new Error("Failed to load traceability.");
                const data = await resp.json();

                const matHtml = (data.materials || []).length
                    ? data.materials.map(m => `
                        <div class="p-2 mb-2 rounded border">
                            <div class="d-flex justify-content-between align-items-center">
                                <span class="fw-bold font-mono small">${escapeHtml(m.bomId)}</span>
                                <span class="badge bg-success-subtle text-success-emphasis">${escapeHtml(m.status)}</span>
                            </div>
                            <div class="small mt-1">${escapeHtml(m.description)}</div>
                            <div class="small text-muted mt-1 font-mono">
                                Yard: ${escapeHtml(m.yardName)} • Bin: ${escapeHtml(m.binLocation)} • Avail: ${m.availableOnHand} ${escapeHtml(m.unit)}
                                ${m.controlNumber ? ` • Spool: ${escapeHtml(m.controlNumber)}` : ""}
                            </div>
                        </div>`).join("")
                    : `<div class="small text-muted">No inventory ledger records in active scope.</div>`;

                const recHtml = (data.receipts || []).length
                    ? data.receipts.map(r => `
                        <div class="p-2 mb-2 rounded border">
                            <div class="d-flex justify-content-between">
                                <span class="fw-bold font-mono small">${escapeHtml(r.jpKey)}</span>
                                <span class="badge bg-info-subtle text-info-emphasis">${escapeHtml(r.status)}</span>
                            </div>
                            <div class="small text-muted">${escapeHtml(r.vendor)} • PS ${escapeHtml(r.packingSlipNumber)} • ${escapeHtml(r.yardName)}</div>
                            <div class="small mt-1">MTR Check: <strong>${escapeHtml(r.materialsMtrCheck || "Pending")}</strong> • QC: <strong>${escapeHtml(r.qcMtrCheck || "Pending")}</strong> ${r.mrrNumber ? `• MRR ${escapeHtml(r.mrrNumber)}` : ""}${r.auditPdfPath ? `<a href="${escapeHtml(resolveUrl(r.auditPdfPath))}" target="_blank" rel="noopener noreferrer" class="ms-2 text-danger fw-semibold"><i class="bi bi-file-earmark-pdf-fill"></i> ${escapeHtml(r.auditPdfFileName || "Audit PDF")}</a>` : ""}</div>
                        </div>`).join("")
                    : `<div class="small text-muted">No matching receiving logs in active scope.</div>`;

                const errHtml = (data.errors || []).length
                    ? data.errors.map(e => `
                        <div class="p-2 mb-2 rounded border border-danger-subtle">
                            <div class="d-flex justify-content-between">
                                <span class="fw-bold small text-danger">${escapeHtml(e.errorType)}</span>
                                <span class="badge bg-danger-subtle text-danger-emphasis">${escapeHtml(e.status)}</span>
                            </div>
                            <div class="small">${escapeHtml(e.errorDescription)}</div>
                            <div class="small text-muted">Court: ${escapeHtml(e.ballInCourt)} • ${escapeHtml(e.yardName)}</div>
                        </div>`).join("")
                    : `<div class="small text-success"><i class="bi bi-check-circle me-1"></i>Zero OS&amp;D or Quarantine flags.</div>`;

                const bolHtml = (data.bols || []).length
                    ? data.bols.map(b => `
                        <div class="p-2 mb-2 rounded border">
                            <div class="d-flex justify-content-between">
                                <span class="fw-bold font-mono small">${escapeHtml(b.bolNumber)}</span>
                                <span class="badge bg-primary-subtle text-primary-emphasis">${escapeHtml(b.status)}</span>
                            </div>
                            <div class="small text-muted">${escapeHtml(b.originYard)} → ${escapeHtml(b.shipTo)} ${b.driverName ? `• Driver: ${escapeHtml(b.driverName)}` : ""}</div>
                        </div>`).join("")
                    : `<div class="small text-muted">Not yet assigned to a Bill of Lading.</div>`;

                bodyEl.innerHTML = `
                    <div class="mb-3"><h6 class="text-uppercase small fw-bold text-muted mb-2"><i class="bi bi-boxes me-1"></i>Inventory Stock &amp; Kitting (${(data.materials || []).length})</h6>${matHtml}</div>
                    <div class="mb-3"><h6 class="text-uppercase small fw-bold text-muted mb-2"><i class="bi bi-geo-alt me-1"></i>Receiving &amp; QA MTR Verification (${(data.receipts || []).length})</h6>${recHtml}</div>
                    <div class="mb-3"><h6 class="text-uppercase small fw-bold text-muted mb-2"><i class="bi bi-exclamation-triangle me-1"></i>OS&amp;D / Quarantine History (${(data.errors || []).length})</h6>${errHtml}</div>
                    <div class="mb-2"><h6 class="text-uppercase small fw-bold text-muted mb-2"><i class="bi bi-truck me-1"></i>Shipping / Inter-Yard BOLs (${(data.bols || []).length})</h6>${bolHtml}</div>
                `;
            } catch (err) {
                bodyEl.innerHTML = `<div class="alert alert-danger small">${escapeHtml(err.message)}</div>`;
            }
        }

        closeBtn?.addEventListener("click", close);
        backdrop?.addEventListener("click", close);
        document.addEventListener("keydown", (e) => {
            if (e.key === "Escape") close();
        });

        window.AlstarDrawer = { open, close, openTraceability };
    }

    function initTraceabilityClicks() {
        document.addEventListener("click", (e) => {
            const el = e.target.closest("[data-trace-heat]");
            if (!el) return;
            e.preventDefault();
            e.stopPropagation();
            const heat = el.getAttribute("data-trace-heat");
            const bom = el.getAttribute("data-trace-bom");
            window.AlstarDrawer?.openTraceability(heat, bom);
        });
    }

    // ----------------------------------------------------------------------
    // 5. Global Ctrl+K Command Palette & Camera QR Scanner
    // ----------------------------------------------------------------------
    function initCommandPalette() {
        const backdrop = document.getElementById("alstarCmdBackdrop");
        const palette = document.getElementById("alstarCmdPalette");
        const input = document.getElementById("alstarCmdInput");
        const resultsEl = document.getElementById("alstarCmdResults");
        const closeBtn = document.getElementById("alstarCmdClose");
        const qrBtn = document.getElementById("alstarQrTriggerBtn");
        const qrRegion = document.getElementById("alstarQrRegion");
        const qrVideo = document.getElementById("alstarQrVideo");
        const qrStatus = document.getElementById("alstarQrStatus");
        if (!palette || !input || !resultsEl) return;

        let debounceTimer = null;
        let qrStream = null;

        function stopScanner() {
            if (qrStream) {
                qrStream.getTracks().forEach(t => t.stop());
                qrStream = null;
            }
            if (qrRegion) qrRegion.hidden = true;
        }

        function open() {
            backdrop.hidden = false;
            palette.hidden = false;
            input.focus();
            input.select();
        }

        function close() {
            stopScanner();
            backdrop.hidden = true;
            palette.hidden = true;
        }

        async function openScanner() {
            open();
            if (!qrRegion || !qrVideo) return;
            qrRegion.hidden = false;
            if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia) {
                if (qrStatus) qrStatus.textContent = "Camera unavailable on this device — type or paste barcode above.";
                return;
            }
            try {
                qrStream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: "environment" } });
                qrVideo.srcObject = qrStream;
                if ("BarcodeDetector" in window) {
                    const detector = new window.BarcodeDetector({ formats: ["qr_code", "code_128", "code_39", "ean_13"] });
                    if (qrStatus) qrStatus.textContent = "Live camera active — aim at BOL QR or bin barcode...";
                    const scanLoop = async () => {
                        if (!qrStream) return;
                        try {
                            const codes = await detector.detect(qrVideo);
                            if (codes.length > 0 && codes[0].rawValue) {
                                input.value = codes[0].rawValue;
                                stopScanner();
                                runSearch(input.value);
                                return;
                            }
                        } catch (e) {}
                        requestAnimationFrame(scanLoop);
                    };
                    requestAnimationFrame(scanLoop);
                } else if (qrStatus) {
                    qrStatus.textContent = "Camera preview active (browser BarcodeDetector not enabled — type code above).";
                }
            } catch (err) {
                if (qrStatus) qrStatus.textContent = "Camera permission denied — enter code manually above.";
            }
        }

        async function runSearch(q) {
            const term = (q || "").trim();
            if (term.length < 2) {
                resultsEl.innerHTML = `<div class="alstar-cmd-empty"><div class="fw-semibold mb-1">Type at least 2 characters to search across all 5 logs</div><div class="small text-muted">Try <code>251078C</code>, <code>AO26.BOL</code>, <code>HT-SN-01</code>, or <code>FLG2</code>.</div></div>`;
                return;
            }
            resultsEl.innerHTML = `<div class="alstar-cmd-empty"><span class="spinner-border spinner-border-sm me-2"></span>Searching across active Yard &amp; Client/Job scope...</div>`;
            try {
                const resp = await fetch(resolveUrl(`/api/search?q=${encodeURIComponent(term)}`));
                const data = await resp.json();
                const items = data.results || [];
                if (!items.length) {
                    resultsEl.innerHTML = `<div class="alstar-cmd-empty">No matches for <strong>${escapeHtml(term)}</strong> in your active Yard / Client / Job scope.</div>`;
                    return;
                }
                const grouped = {};
                items.forEach(item => {
                    (grouped[item.category] = grouped[item.category] || []).push(item);
                });
                let html = "";
                Object.keys(grouped).forEach(cat => {
                    html += `<div class="alstar-cmd-group">${escapeHtml(cat)}</div>`;
                    grouped[cat].forEach(it => {
                        html += `
                            <div class="alstar-cmd-row">
                                <a href="${escapeHtml(resolveUrl(it.url))}" class="d-flex align-items-center gap-2 text-decoration-none text-reset flex-grow-1 min-w-0">
                                    <i class="bi ${escapeHtml(it.icon)} text-amber"></i>
                                    <div class="min-w-0">
                                        <div class="fw-semibold small text-truncate">${escapeHtml(it.title)}</div>
                                        <div class="text-muted text-truncate" style="font-size: 11.5px;">${escapeHtml(it.subtitle)}</div>
                                    </div>
                                </a>
                                <div class="d-flex align-items-center gap-1 flex-shrink-0">
                                    ${it.heat ? `<button type="button" class="btn btn-sm btn-outline-warning py-0 px-2" style="font-size: 11px;" data-trace-heat="${escapeHtml(it.heat)}"><i class="bi bi-fire"></i> Trace</button>` : ""}
                                    <span class="badge bg-secondary-subtle text-secondary-emphasis" style="font-size: 10.5px;">${escapeHtml(it.badge || "")}</span>
                                </div>
                            </div>`;
                    });
                });
                resultsEl.innerHTML = html;
            } catch (err) {
                resultsEl.innerHTML = `<div class="alstar-cmd-empty text-danger">Search unavailable: ${escapeHtml(err.message)}</div>`;
            }
        }

        input.addEventListener("input", () => {
            clearTimeout(debounceTimer);
            debounceTimer = setTimeout(() => runSearch(input.value), 180);
        });
        closeBtn?.addEventListener("click", close);
        backdrop?.addEventListener("click", close);
        qrBtn?.addEventListener("click", openScanner);

        document.addEventListener("keydown", (e) => {
            if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") {
                e.preventDefault();
                palette.hidden ? open() : close();
            } else if (e.key === "Escape" && !palette.hidden) {
                close();
            }
        });

        window.AlstarCmd = { open, close, openScanner };
    }

    // ----------------------------------------------------------------------
    // 6. Responsive Table Enhancer (Auto data-label + Mobile Sort Pill)
    // ----------------------------------------------------------------------
    function initResponsiveTables() {
        document.querySelectorAll("table.alstar-table-responsive").forEach(table => {
            const headers = Array.from(table.querySelectorAll("thead th")).map(th => th.textContent.replace(/[▲▼]/g, "").trim());
            table.querySelectorAll("tbody tr").forEach(tr => {
                Array.from(tr.children).forEach((td, idx) => {
                    if (!td.hasAttribute("data-label") && headers[idx]) {
                        td.setAttribute("data-label", headers[idx]);
                    }
                });
            });

            // Build mobile sort dropdown from existing server-side th.sortable-header links
            const sortLinks = Array.from(table.querySelectorAll("thead th.sortable-header a"));
            if (sortLinks.length > 0 && !table.previousElementSibling?.classList.contains("alstar-mobile-sort-bar")) {
                const bar = document.createElement("div");
                bar.className = "alstar-mobile-sort-bar";
                const optionsHtml = sortLinks.map(a => {
                    const label = a.textContent.trim();
                    return `<option value="${escapeHtml(a.getAttribute("href"))}">${escapeHtml(label)}</option>`;
                }).join("");
                bar.innerHTML = `
                    <span class="small fw-bold text-muted"><i class="bi bi-arrow-down-up me-1"></i>Sort</span>
                    <select class="form-select form-select-sm" style="max-width: 240px;" aria-label="Mobile sort column">
                        <option value="">Choose column to sort...</option>
                        ${optionsHtml}
                    </select>`;
                const sel = bar.querySelector("select");
                sel.addEventListener("change", () => {
                    if (sel.value) window.location.href = sel.value;
                });
                table.parentElement?.insertBefore(bar, table);
            }
        });
    }

    // ----------------------------------------------------------------------
    // 7. Conditional Yard Staging & Storage Location Detail Helper
    // ----------------------------------------------------------------------
    function initYardLocationSelectors() {
        const placeholders = {
            "Warehouse Floor": "e.g. Aisle 1, Aisle 2",
            "Warehouse Bin": "e.g. 1C23, 3F42, 2B22",
            "Other": "e.g. Stratus, Issued to Tyler W. (Hydro/Yard), Issued to Peter M. (Assembly)"
        };

        function requiresDetail(val) {
            return val === "Warehouse Floor" || val === "Warehouse Bin" || val === "Other";
        }

        function syncSelect(selectEl) {
            if (!selectEl) return;
            const targetId = selectEl.getAttribute("data-yard-location-target");
            const container = selectEl.closest("[data-yard-location-group]") || selectEl.parentElement;
            const detailWrap = targetId
                ? document.getElementById(targetId)
                : container?.querySelector("[data-yard-location-detail-wrap]");
            const detailInput = detailWrap?.querySelector("input, textarea") || container?.querySelector("[data-yard-location-detail]");
            const needed = requiresDetail(selectEl.value);

            if (detailWrap) {
                detailWrap.hidden = !needed;
                detailWrap.classList.toggle("d-none", !needed);
            }
            if (detailInput) {
                detailInput.required = needed;
                if (needed) {
                    detailInput.placeholder = placeholders[selectEl.value] || "Enter location detail";
                }
            }
        }

        document.addEventListener("change", (e) => {
            const sel = e.target.closest("[data-yard-location-select]");
            if (sel) syncSelect(sel);
        });

        document.querySelectorAll("[data-yard-location-select]").forEach(syncSelect);
        window.AlstarLocations = {
            requiresDetail,
            placeholderFor: (val) => placeholders[val] || "Optional note",
            syncSelect,
            syncAll: () => document.querySelectorAll("[data-yard-location-select]").forEach(syncSelect)
        };
    }
})();
