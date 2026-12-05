/* ===== ترجمة نصوص الجافاسكربت: السيرفر بيبعتها في window.BB.t ===== */
function __(key, arg) {
    const t = (window.BB && window.BB.t && window.BB.t[key]) || key;
    return arg === undefined ? t : t.replace("{0}", arg);
}

/* ===== الوضع الليلي ===== */
(function () {
    const root = document.documentElement;
    document.querySelectorAll("[data-theme-toggle]").forEach(btn =>
        btn.addEventListener("click", () => {
            const next = root.getAttribute("data-bs-theme") === "dark" ? "light" : "dark";
            root.setAttribute("data-bs-theme", next);
            try { localStorage.setItem("bbTheme", next); } catch (e) { }
        }));
})();

/* ===== قايمة الموبايل ===== */
document.addEventListener("DOMContentLoaded", () => {
    const side = document.getElementById("sidebar"), scrim = document.getElementById("scrim"), btn = document.getElementById("menuToggle");
    if (side && btn && scrim) {
        const set = open => { side.classList.toggle("open", open); scrim.classList.toggle("show", open); };
        btn.addEventListener("click", () => set(!side.classList.contains("open")));
        scrim.addEventListener("click", () => set(false));
    }
    // أوقات UTC -> توقيت جهاز المستخدم
    document.querySelectorAll("time[data-utc]").forEach(el => {
        const d = new Date(el.dataset.utc);
        if (!isNaN(d)) el.textContent = d.toLocaleString(window.BB && BB.lang === "ar" ? "ar-EG-u-nu-latn" : [], { dateStyle: "medium", timeStyle: "short" });
    });
});

/* ===== أدوات الخرائط ===== */
function esc(s) {   // مهم: أسماء المستشفيات جاية من المستخدمين، فلازم نعمل escape قبل ما نحطها في الـ popup
    return String(s ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
}
function addTiles(map) {
    L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", { maxZoom: 19, attribution: "© OpenStreetMap" }).addTo(map);
}
function pinIcon(kind) {
    const icons = { hospital: "bi-hospital-fill", donor: "bi-person-fill" };
    return L.divIcon({
        className: "", iconSize: [34, 34], iconAnchor: [17, 36], popupAnchor: [0, -34],
        html: `<div class="map-pin ${kind}"><i class="bi ${icons[kind] || "bi-geo-alt-fill"}"></i></div>`
    });
}
function youIcon() {
    return L.divIcon({ className: "", iconSize: [22, 22], iconAnchor: [11, 11], html: '<div class="you-dot"><span></span></div>' });
}

/* بيرسم خريطة: نقطة "أنت هنا" + markers [{name, lat, lng, info, kind}]
   opts: youLabel, radiusKm, onMove(lat,lng) -> بيخلّي نقطتك قابلة للسحب */
function drawMap(centerLat, centerLng, markers, opts) {
    opts = opts || {};
    const map = L.map("map", { scrollWheelZoom: false }).setView([centerLat, centerLng], 11);
    addTiles(map);
    map.once("focus", () => map.scrollWheelZoom.enable());   // مفيش zoom بالغلط وإنت بتعمل scroll للصفحة

    const you = L.marker([centerLat, centerLng], { icon: youIcon(), draggable: !!opts.onMove, zIndexOffset: 1000 })
        .addTo(map).bindTooltip(opts.youLabel || __("You are here"));
    if (opts.onMove) {
        you.on("dragend", e => { const p = e.target.getLatLng(); opts.onMove(p.lat, p.lng); });
    }
    if (opts.radiusKm) L.circle([centerLat, centerLng], { radius: opts.radiusKm * 1000, color: "#C00A0A", weight: 1, fillOpacity: .04 }).addTo(map);

    const points = [[centerLat, centerLng]];
    (markers || []).forEach(m => {
        L.marker([m.lat, m.lng], { icon: pinIcon(m.kind || "hospital") }).addTo(map)
            .bindPopup(`<b>${esc(m.name)}</b><br>${esc(m.info)}`);
        points.push([m.lat, m.lng]);
    });
    if (points.length > 1) map.fitBounds(points, { padding: [40, 40], maxZoom: 14 });
    return map;
}

/* ===== محدد الموقع (خريطة + دبوس يتسحب + زرار موقعي الحالي) =====
   بيشتغل مع input ids = Latitude / Longitude */
function initLocationPicker() {
    const latEl = document.getElementById("Latitude"), lngEl = document.getElementById("Longitude");
    const status = document.getElementById("locStatus"), mapEl = document.getElementById("pickerMap");
    if (!latEl || !lngEl || !mapEl) return;

    const parse = () => [parseFloat(latEl.value), parseFloat(lngEl.value)];
    const [lat0, lng0] = parse();
    const has = !isNaN(lat0) && !isNaN(lng0);

    const map = L.map(mapEl, { scrollWheelZoom: false }).setView(has ? [lat0, lng0] : [27.0, 30.8], has ? 15 : 6);
    addTiles(map);
    map.once("focus", () => map.scrollWheelZoom.enable());

    let marker = null, circle = null;
    const setPoint = (lat, lng, zoom, accuracy) => {
        latEl.value = lat.toFixed(6);
        lngEl.value = lng.toFixed(6);
        if (!marker) {
            marker = L.marker([lat, lng], { draggable: true, icon: pinIcon("hospital") }).addTo(map);
            marker.on("dragend", () => { const p = marker.getLatLng(); setPoint(p.lat, p.lng); status.textContent = __("Position updated."); });
        } else marker.setLatLng([lat, lng]);
        if (circle) { map.removeLayer(circle); circle = null; }
        if (accuracy) circle = L.circle([lat, lng], { radius: accuracy, color: "#1B63C6", weight: 1, fillOpacity: .08 }).addTo(map);
        if (zoom) map.setView([lat, lng], zoom);
    };

    if (has) setPoint(lat0, lng0);
    map.on("click", e => { setPoint(e.latlng.lat, e.latlng.lng); status.textContent = __("Position set from the map."); });
    [latEl, lngEl].forEach(el => el.addEventListener("change", () => {
        const [a, b] = parse(); if (!isNaN(a) && !isNaN(b)) setPoint(a, b, 15);
    }));

    document.getElementById("locBtn")?.addEventListener("click", () => {
        if (!navigator.geolocation) { status.textContent = __("Your browser does not support location."); return; }
        status.textContent = __("Locating…");
        navigator.geolocation.getCurrentPosition(p => {
            setPoint(p.coords.latitude, p.coords.longitude, 16, p.coords.accuracy);
            const km = p.coords.accuracy / 1000;
            status.textContent = p.coords.accuracy > 1500
                ? __("Approximate location only (±{0} km). Drag the pin to your exact spot.", km.toFixed(1))
                : __("Location found (±{0} m). Drag the pin to adjust.", Math.round(p.coords.accuracy));
        }, () => status.textContent = __("Couldn't read your location. Click the map to place the pin."),
        { enableHighAccuracy: true, timeout: 15000, maximumAge: 0 });
    });
}

/* ===== بحث فرونت (من غير سيرفر) في أي جدول أو قايمة =====
   - أي <table class="table"> جوه الصفحة بيتحط فوقه مربع بحث تلقائي (data-no-search لتعطيله)
   - أي عنصر فيه data-filter-list بيفلتر الأبناء اللي عليهم data-filter-item */
document.addEventListener("DOMContentLoaded", () => {
    const makeBox = placeholder => {
        const box = document.createElement("div");
        box.className = "table-search";
        box.innerHTML = '<i class="bi bi-search"></i><input type="search" class="form-control form-control-sm" aria-label="' + __("Search…") + '" placeholder="' + placeholder + '">';
        return box;
    };
    const makeEmpty = () => {
        const d = document.createElement("div");
        d.className = "no-results d-none";
        d.textContent = __("No matching results.");
        return d;
    };

    document.querySelectorAll(".content table.table").forEach(tbl => {
        if (tbl.hasAttribute("data-no-search") || !tbl.tBodies.length) return;
        const rows = Array.from(tbl.tBodies[0].rows);
        if (rows.length < 2) return;                     // مفيش لازمة لبحث في صف واحد
        const box = makeBox(__("Search this list…"));
        const empty = makeEmpty();
        tbl.parentNode.insertBefore(box, tbl);
        tbl.parentNode.insertBefore(empty, tbl.nextSibling);
        box.querySelector("input").addEventListener("input", e => {
            const q = e.target.value.trim().toLowerCase();
            let shown = 0;
            rows.forEach(r => {
                const ok = !q || r.textContent.toLowerCase().includes(q);
                r.classList.toggle("d-none", !ok);
                if (ok) shown++;
            });
            empty.classList.toggle("d-none", shown > 0);
        });
    });

    document.querySelectorAll("[data-filter-list]").forEach(list => {
        const items = Array.from(list.querySelectorAll("[data-filter-item]"));
        if (items.length < 2) return;
        const box = makeBox(__("Search…"));
        box.classList.replace("table-search", "list-search");
        const empty = makeEmpty();
        list.parentNode.insertBefore(box, list);
        list.parentNode.insertBefore(empty, list.nextSibling);
        box.querySelector("input").addEventListener("input", e => {
            const q = e.target.value.trim().toLowerCase();
            let shown = 0;
            items.forEach(it => {
                const ok = !q || it.textContent.toLowerCase().includes(q);
                it.classList.toggle("d-none", !ok);
                if (ok) shown++;
            });
            empty.classList.toggle("d-none", shown > 0);
        });
    });
});

/* ===== رسالة تأكيد: أي <form data-confirm="..."> بيطلع مودال قبل ما يتنفّذ ===== */
(function () {
    let modalEl = null, modal = null, onOk = null;
    function build() {
        modalEl = document.createElement("div");
        modalEl.className = "modal fade";
        modalEl.tabIndex = -1;
        modalEl.innerHTML =
            '<div class="modal-dialog modal-dialog-centered"><div class="modal-content">' +
            '<div class="modal-header"><h5 class="modal-title"></h5><button type="button" class="btn-close" data-bs-dismiss="modal" aria-label="' + __("Close") + '"></button></div>' +
            '<div class="modal-body"></div>' +
            '<div class="modal-footer"><button type="button" class="btn btn-outline-secondary" data-bs-dismiss="modal">' + __("Cancel") + '</button>' +
            '<button type="button" class="btn btn-danger" id="confirmOk"></button></div></div></div>';
        document.body.appendChild(modalEl);
        modal = new bootstrap.Modal(modalEl);
        modalEl.querySelector("#confirmOk").addEventListener("click", () => { const f = onOk; modal.hide(); if (f) f(); });
    }
    document.addEventListener("submit", e => {
        const form = e.target;
        const sub = e.submitter;
        const msg = (sub && sub.dataset && sub.dataset.confirm) || (form.dataset ? form.dataset.confirm : null);
        if (!msg || form.dataset.confirmed === "1" || typeof bootstrap === "undefined") return;
        e.preventDefault();
        if (!modal) build();
        modalEl.querySelector(".modal-title").textContent = form.dataset.confirmTitle || __("Are you sure?");
        modalEl.querySelector(".modal-body").textContent = msg;
        modalEl.querySelector("#confirmOk").textContent = form.dataset.confirmButton || __("Yes, continue");
        const submitter = e.submitter;
        onOk = () => { form.dataset.confirmed = "1"; form.requestSubmit(submitter || undefined); form.dataset.confirmed = ""; };
        modal.show();
    }, true);
})();

/* ===== الفحص الصحي للمتبرع: أي زرار عليه data-hc-open بيفتح الفورم ويظبط الـ action والـ id =====
   data-hc-action = رابط الـ POST، data-hc-id = رقم الدعوة/القافلة، data-hc-flag = اسم الحقل (accept أو going) */
(function () {
    document.addEventListener("click", e => {
        const btn = e.target.closest("[data-hc-open]");
        if (!btn || btn.disabled) return;
        const modalEl = document.getElementById("healthCheckModal");
        if (!modalEl || typeof bootstrap === "undefined") return;

        const form = modalEl.querySelector("form");
        form.reset();                                           // أسئلة فاضية في كل مرة
        form.action = btn.dataset.hcAction;
        form.querySelector("[name=id]").value = btn.dataset.hcId;
        const flag = form.querySelector("[data-hc-flag]");
        flag.name = btn.dataset.hcFlag;
        flag.value = "true";
        modalEl.querySelector("#hcSubmit").disabled = true;     // لحد ما يأكد الإجابات
        bootstrap.Modal.getOrCreateInstance(modalEl).show();
    });
    document.addEventListener("change", e => {
        if (e.target && e.target.id === "hcConfirm") document.getElementById("hcSubmit").disabled = !e.target.checked;
    });
})();

/* ===== التقارير: أي رابط عليه data-report-link بياخد الفترة المختارة (period) وقت الضغط ===== */
(function () {
    document.addEventListener("click", e => {
        const a = e.target.closest("a[data-report-link]");
        if (!a) return;
        const checked = document.querySelector("input[name=reportPeriod]:checked");
        a.dataset.base = a.dataset.base || a.getAttribute("href");   // الرابط الأصلي بدون period
        const sep = a.dataset.base.includes("?") ? "&" : "?";
        a.setAttribute("href", checked ? a.dataset.base + sep + "period=" + encodeURIComponent(checked.value) : a.dataset.base);
    });
})();
