/* اللاند بيدج: ظهور تدريجي، عدّاد الأرقام، قايمة الموبايل، وفصائل الدم التفاعلية */
(function () {
    // ظل الناف بعد النزول
    var nav = document.getElementById("lpNav");
    function onScroll() { if (nav) nav.classList.toggle("scrolled", window.scrollY > 8); }
    window.addEventListener("scroll", onScroll, { passive: true }); onScroll();

    // قايمة الموبايل
    var burger = document.getElementById("lpBurger"), links = document.getElementById("lpLinks");
    if (burger && links) {
        burger.addEventListener("click", function () {
            var open = links.classList.toggle("open");
            burger.setAttribute("aria-expanded", open ? "true" : "false");
        });
        links.addEventListener("click", function (e) { if (e.target.closest("a")) links.classList.remove("open"); });
    }

    // ظهور تدريجي + عدّاد الأرقام
    var reduce = window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    function count(el) {
        var target = parseInt(el.getAttribute("data-count") || "0", 10);
        if (reduce || target <= 0) { el.textContent = target.toLocaleString(); return; }
        var start = null, dur = 1200;
        function step(ts) {
            if (start === null) start = ts;
            var p = Math.min((ts - start) / dur, 1);
            el.textContent = Math.round(target * (1 - Math.pow(1 - p, 3))).toLocaleString();
            if (p < 1) requestAnimationFrame(step);
        }
        requestAnimationFrame(step);
    }
    if ("IntersectionObserver" in window) {
        var io = new IntersectionObserver(function (entries) {
            entries.forEach(function (en) {
                if (!en.isIntersecting) return;
                en.target.classList.add("in");
                en.target.querySelectorAll("[data-count]").forEach(count);
                io.unobserve(en.target);
            });
        }, { threshold: 0.15 });
        document.querySelectorAll(".lp-reveal, .lp-stats").forEach(function (el) { io.observe(el); });
    } else {
        document.querySelectorAll(".lp-reveal").forEach(function (el) { el.classList.add("in"); });
    }

    // فصائل الدم: مين بيدّي ومين بياخد (إرشادات عامة)
    var give = {
        "O-": ["O-", "O+", "A-", "A+", "B-", "B+", "AB-", "AB+"], "O+": ["O+", "A+", "B+", "AB+"],
        "A-": ["A-", "A+", "AB-", "AB+"], "A+": ["A+", "AB+"], "B-": ["B-", "B+", "AB-", "AB+"], "B+": ["B+", "AB+"],
        "AB-": ["AB-", "AB+"], "AB+": ["AB+"]
    };
    var giveEl = document.getElementById("giveTo"), recvEl = document.getElementById("receiveFrom");
    function show(type) {
        if (!giveEl || !recvEl) return;
        var recv = Object.keys(give).filter(function (t) { return give[t].indexOf(type) !== -1; });
        function fill(el, arr) { el.innerHTML = ""; arr.forEach(function (t) { var s = document.createElement("span"); s.textContent = t; el.appendChild(s); }); }
        fill(giveEl, give[type]); fill(recvEl, recv);
    }
    var pills = document.querySelectorAll("#typePills .lp-type");
    pills.forEach(function (b) {
        b.addEventListener("click", function () {
            pills.forEach(function (x) { x.classList.remove("on"); });
            b.classList.add("on"); show(b.getAttribute("data-type"));
        });
    });
    show("O-");

    // "Add your hospital" بيختار الموضوع المناسب في فورم التواصل
    document.querySelectorAll("a[data-topic]").forEach(function (a) {
        a.addEventListener("click", function () {
            var sel = document.getElementById("cTopic");
            if (sel) sel.value = a.getAttribute("data-topic");
        });
    });
})();
