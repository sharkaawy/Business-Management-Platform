// BMP shell behaviour. No framework: theme, status pills, double-submit and confirmation guards.
(function () {
  "use strict";

  const root = document.documentElement;
  const store = {
    get: (k) => { try { return localStorage.getItem(k); } catch { return null; } },
    set: (k, v) => { try { localStorage.setItem(k, v); } catch { /* private mode: the choice just does not persist */ } },
  };

  // The few words the script writes itself (the pages are translated on the server).
  const arabic = (root.getAttribute("lang") || "").startsWith("ar");
  const words = {
    "Cancel": "إلغاء", "Are you sure?": "هل أنت متأكد؟", "Something went wrong. Please try again.": "حدث خطأ ما. حاول مرة أخرى.",
    "Network error. Please try again.": "تعذّر الاتصال. حاول مرة أخرى.", "Find a page": "ابحث عن صفحة", "Type to search…": "اكتب للبحث…",
    "No page matches": "لا توجد صفحة مطابقة", "Show password": "إظهار كلمة المرور", "Hide password": "إخفاء كلمة المرور",
  };
  const t = (text) => (arabic && words[text]) || text;

  // ----- theme (light, dark). The head script has already applied the saved choice before first paint. The language and direction are chosen on the server (UX-1).
  function applyTheme(theme) {
    root.setAttribute("data-bs-theme", theme);
    document.querySelectorAll("[data-theme-icon]").forEach((el) => {
      el.className = theme === "dark" ? "bi bi-sun" : "bi bi-moon-stars";
    });
  }

  applyTheme(root.getAttribute("data-bs-theme") || "light");

  document.addEventListener("click", (event) => {
    const themeButton = event.target.closest("[data-toggle-theme]");
    if (themeButton) {
      const next = root.getAttribute("data-bs-theme") === "dark" ? "light" : "dark";
      store.set("bmp-theme", next);
      applyTheme(next);
    }

  });

  // ----- no inline handlers (the content policy forbids them): data-print prints the page, data-autosubmit submits its form when a select changes
  document.addEventListener("click", (event) => { if (event.target.closest("[data-print]")) { window.print(); } });
  document.addEventListener("change", (event) => { const el = event.target.closest("[data-autosubmit]"); if (el && el.form) { el.form.submit(); } });

  // ----- status words become pills (the pages print plain text so they stay simple)
  const pills = {
    neutral: ["Draft", "Inactive", "Cancelled", "Closed", "Archived", "Pending", "PendingApproval"],
    info: ["Submitted", "InProgress", "Approved", "Trial", "PartiallyReceived", "PartiallyInvoiced"],
    warn: ["Suspended", "GracePeriod", "low", "negative"],
    ok: ["Active", "Posted", "Received", "Fulfilled", "Paid", "Approved and posted", "Current"],
    bad: ["Rejected", "Expired", "Failed"],
  };
  const lookup = new Map();
  Object.entries(pills).forEach(([kind, words]) => words.forEach((w) => lookup.set(w, kind)));
  lookup.set("Approved", "info");
  // the same words as the server writes them in Arabic
  const pillsAr = {
    neutral: ["مسودة", "غير نشط", "ملغي", "ملغاة", "ملغى", "مغلق", "مؤرشف", "قيد الانتظار", "بانتظار الموافقة"],
    info: ["مُرسل للاعتماد", "قيد التنفيذ", "معتمد", "تجريبي", "مستلم جزئيًا", "صادرة", "مقبول"],
    warn: ["موقوف", "فترة سماح", "مدفوعة جزئيًا", "متأخر"],
    ok: ["نشط", "مرحّل", "مرحّلة", "مستلم", "منفّذ", "مدفوعة", "ناجحة", "مكتمل"],
    bad: ["مرفوض", "منتهي", "فاشلة"],
  };
  Object.entries(pillsAr).forEach(([kind, words]) => words.forEach((w) => lookup.set(w, kind)));
  // human resources
  ["Terminated", "Left", "Settled"].forEach((w) => lookup.set(w, "neutral")); ["منتهي الخدمة", "مسدّدة"].forEach((w) => lookup.set(w, "neutral"));
  lookup.set("مدفوع", "ok"); lookup.set("حاضر", "ok"); lookup.set("Present", "ok"); lookup.set("غائب", "bad"); lookup.set("Absent", "bad"); lookup.set("في إجازة", "info"); lookup.set("OnLeave", "info"); lookup.set("On leave", "info");
  lookup.set("Overdue", "bad"); lookup.set("متأخر", "bad"); lookup.set("PartiallyPaid", "warn"); lookup.set("Issued", "info");

  function pill(el) {
    if (el.dataset.pilled || el.children.length > 0) { return; }
    const text = el.textContent.trim();
    const kind = lookup.get(text);
    if (!kind) { return; }
    const span = document.createElement("span");
    span.className = "pill pill-" + kind;
    span.textContent = text.replace(/([a-z])([A-Z])/g, "$1 $2");
    el.textContent = "";
    el.appendChild(span);
    el.dataset.pilled = "1";
  }

  function enhance() {
    document.querySelectorAll("main td, main h1 > small, main dd").forEach(pill);
    // tables get a rounded, scrollable frame without each page having to ask for it
    document.querySelectorAll("main table.table").forEach((table) => {
      if (table.closest(".table-responsive, .table-wrap")) { return; }
      const wrap = document.createElement("div");
      wrap.className = "table-responsive table-wrap mb-3";
      table.parentNode.insertBefore(wrap, table);
      wrap.appendChild(table);
    });
    stackTables();
    foldMenu();
    passwordToggles();
  }

  // A phone shows each row of a plain list as a card. Tables that hold inputs (line editors) or are very wide keep the scrolling frame.
  function stackTables() {
    document.querySelectorAll("main table.table").forEach((table) => {
      if (table.dataset.stacked) { return; }
      table.dataset.stacked = "1";
      const heads = [...table.querySelectorAll("thead tr:last-child th")];
      if (heads.length === 0 || heads.length > 9 || table.classList.contains("no-stack") || table.querySelector("input:not([type=hidden]), select, textarea") ||
          table.querySelector("th[colspan], td[colspan]")) { return; }
      const labels = heads.map((h) => h.textContent.trim());
      table.querySelectorAll("tbody tr").forEach((row) => {
        [...row.children].forEach((cell, i) => { if (cell.tagName === "TD") { cell.setAttribute("data-label", labels[i] || ""); } });
      });
      table.classList.add("is-stacked");
    });
  }

  // ----- guards: no double posts, and a question before anything that cancels or switches something off
  document.addEventListener("submit", (event) => {
    const form = event.target;
    const submitter = event.submitter;
    if (submitter && submitter.classList.contains("btn-outline-danger") && !submitter.hasAttribute("data-no-confirm")) {
      if (!window.confirm(submitter.getAttribute("data-confirm") || t("Are you sure?"))) {
        event.preventDefault();
        return;
      }
    }

    if (form.hasAttribute("data-confirm") && !window.confirm(form.getAttribute("data-confirm"))) {
      event.preventDefault();
      return;
    }

    if (form.method && form.method.toLowerCase() === "post") {
      // after the browser has collected the form, so the pressed button's value and formaction still travel
      setTimeout(() => form.querySelectorAll("button:not([type=button]), input[type=submit]").forEach((b) => {
        b.classList.add("is-busy");
        b.setAttribute("aria-disabled", "true");
      }), 0);
    }
  });

  window.addEventListener("pageshow", () => document.querySelectorAll(".is-busy").forEach((b) => b.classList.remove("is-busy")));

  // ----- create forms in modals: a failure keeps the dialog open with the message in place; a success closes it
  // and either follows the redirect (new record, new page) or refreshes the page content.
  const shellEl = document.getElementById("bmpModal");
  const errorSelector = "main .alert-danger, main .validation-summary-errors";

  function hoistModals() {
    // Modals written inside <main> move to <body> so no sticky or transformed ancestor can trap them under the backdrop.
    document.querySelectorAll("main .modal").forEach((el) => {
      const old = document.body.querySelector(":scope > #" + CSS.escape(el.id));
      if (old) { bootstrap.Modal.getInstance(old)?.dispose(); old.remove(); }
      document.body.appendChild(el);
    });
  }

  function showError(form, html) {
    let box = form.querySelector("[data-modal-error]");
    if (!box) {
      box = document.createElement("div");
      box.setAttribute("data-modal-error", "");
      (form.querySelector(".modal-body") || form).prepend(box);
    }
    box.innerHTML = html;
    box.scrollIntoView({ block: "nearest" });
  }

  function refreshMain(doc) {
    const next = doc.querySelector("main");
    const current = document.querySelector("main");
    if (next && current) { current.innerHTML = next.innerHTML; }
    const title = doc.querySelector("title");
    if (title) { document.title = title.textContent; }
    enhance();
    hoistModals();
  }

  document.addEventListener("submit", async (event) => {
    const form = event.target;
    const modalEl = form.closest(".modal");
    if (event.defaultPrevented || !modalEl || form.method.toLowerCase() !== "post") { return; }
    event.preventDefault();

    const submitters = modalEl.querySelectorAll("[type=submit], button:not([type])");
    submitters.forEach((b) => { b.disabled = true; });
    try {
      const response = await fetch(form.getAttribute("action") || location.href, { method: "POST", body: new FormData(form), credentials: "same-origin" });
      if (!response.ok) { showError(form, '<div class="alert alert-danger" role="alert">' + t("Something went wrong. Please try again.") + '</div>'); return; }
      const doc = new DOMParser().parseFromString(await response.text(), "text/html");
      const failure = response.redirected ? null : doc.querySelector(errorSelector);
      if (failure) {
        const clone = failure.cloneNode(true);
        clone.setAttribute("role", "alert");
        showError(form, clone.outerHTML);
        return;
      }
      if (response.redirected) { location.assign(response.url); return; }
      modalEl.addEventListener("hidden.bs.modal", () => refreshMain(doc), { once: true });
      bootstrap.Modal.getInstance(modalEl).hide();
    } catch {
      showError(form, '<div class="alert alert-danger" role="alert">' + t("Network error. Please try again.") + '</div>');
    } finally {
      submitters.forEach((b) => { b.disabled = false; b.classList.remove("is-busy"); b.removeAttribute("aria-disabled"); });
    }
  });

  // data-bmp-modal="/url" loads that page's form into the shared modal (used for role and Activity creation).
  document.addEventListener("click", async (event) => {
    const trigger = event.target.closest("[data-bmp-modal]");
    if (!trigger || !shellEl) { return; }
    event.preventDefault();
    const url = trigger.getAttribute("data-bmp-modal");
    const response = await fetch(url, { credentials: "same-origin" });
    const doc = new DOMParser().parseFromString(await response.text(), "text/html");
    const form = doc.querySelector("main form[method=post]");
    if (!form) { location.href = url; return; }
    form.setAttribute("action", url);
    form.classList.remove("col-md-6", "col-md-5", "mb-4");
    const heading = doc.querySelector("main h1");
    shellEl.querySelector(".modal-title").textContent = trigger.getAttribute("data-modal-title") || (heading ? heading.textContent : "");
    shellEl.querySelector(".modal-dialog").className = "modal-dialog modal-dialog-centered modal-dialog-scrollable " + (trigger.getAttribute("data-modal-size") || "");
    form.id = "bmpModalForm";
    shellEl.querySelector(".modal-body").replaceChildren(form);
    // The save button moves to a footer that stays in view while a long form scrolls.
    const footer = shellEl.querySelector(".modal-footer");
    const cancel = document.createElement("button");
    cancel.type = "button"; cancel.className = "btn btn-outline-secondary"; cancel.setAttribute("data-bs-dismiss", "modal"); cancel.textContent = t("Cancel");
    footer.replaceChildren(cancel);
    form.querySelectorAll("[type=submit], button:not([type])").forEach((b) => { b.type = "submit"; b.setAttribute("form", "bmpModalForm"); footer.appendChild(b); });
    footer.classList.remove("d-none");
    bootstrap.Modal.getOrCreateInstance(shellEl).show();
  });

  if (shellEl) { shellEl.addEventListener("hidden.bs.modal", () => { shellEl.querySelector(".modal-body").replaceChildren(); shellEl.querySelector(".modal-footer").replaceChildren(); }); }



  // ----- menu: each group folds; the group of the open page is always open; the choice is remembered
  function foldMenu() {
    const nav = document.querySelector(".side-nav");
    if (!nav || nav.dataset.folded) { return; }
    nav.dataset.folded = "1";
    let saved = {};
    try { saved = JSON.parse(store.get("bmp-menu") || "{}"); } catch { saved = {}; }
    let heading = null;
    [...nav.children].forEach((li) => {
      if (li.classList.contains("side-heading")) {
        heading = li; li.members = []; li.setAttribute("role", "button"); li.setAttribute("tabindex", "0");
      } else if (heading) { heading.members.push(li); }
    });
    nav.querySelectorAll(".side-heading").forEach((h) => {
      const key = h.textContent.trim();
      const holdsActive = h.members.some((li) => li.querySelector(".side-link.active"));
      const set = (closed) => { h.classList.toggle("is-closed", closed); h.setAttribute("aria-expanded", String(!closed)); h.members.forEach((li) => li.classList.toggle("is-hidden", closed)); };
      set(holdsActive ? false : saved[key] === true);
      const toggle = () => { const closed = !h.classList.contains("is-closed"); set(closed); saved[key] = closed; store.set("bmp-menu", JSON.stringify(saved)); };
      h.addEventListener("click", toggle);
      h.addEventListener("keydown", (e) => { if (e.key === "Enter" || e.key === " ") { e.preventDefault(); toggle(); } });
    });
  }

  // ----- page finder (Ctrl+K, "/" or the search button): every menu entry, filtered as you type
  let paletteEl = null;
  function buildPalette() {
    const entries = [...document.querySelectorAll(".page-index-list .side-link")].map((a) => {
      let group = a.closest("li");
      while (group && !group.classList.contains("side-heading")) { group = group.previousElementSibling; }
      return { href: a.getAttribute("href"), text: a.textContent.trim(), icon: a.querySelector("i")?.className || "bi bi-dot", group: group ? group.textContent.trim() : "" };
    });
    paletteEl = document.createElement("div");
    paletteEl.className = "modal fade palette"; paletteEl.tabIndex = -1; paletteEl.setAttribute("aria-hidden", "true");
    paletteEl.innerHTML = '<div class="modal-dialog"><div class="modal-content"><div class="palette-input"><i class="bi bi-search" aria-hidden="true"></i>' +
      '<input type="search" role="combobox" aria-expanded="true" aria-controls="paletteList" autocomplete="off" /></div><ul class="palette-list" id="paletteList" role="listbox"></ul></div></div>';
    document.body.appendChild(paletteEl);
    const input = paletteEl.querySelector("input"); const list = paletteEl.querySelector("ul");
    input.placeholder = t("Type to search…"); input.setAttribute("aria-label", t("Find a page"));
    let on = 0;
    const draw = () => {
      const q = input.value.trim().toLowerCase();
      const hits = entries.filter((e) => !q || e.text.toLowerCase().includes(q) || e.group.toLowerCase().includes(q));
      on = Math.min(on, Math.max(hits.length - 1, 0));
      list.replaceChildren(...(hits.length ? hits.map((e, i) => {
        const li = document.createElement("li"); li.setAttribute("role", "option");
        const a = document.createElement("a"); a.href = e.href; if (i === on) { a.className = "is-on"; }
        const ic = document.createElement("i"); ic.className = e.icon; const tx = document.createElement("span"); tx.textContent = e.text;
        const gr = document.createElement("small"); gr.textContent = e.group; a.append(ic, tx, gr); li.appendChild(a); return li;
      }) : [Object.assign(document.createElement("li"), { className: "palette-empty", textContent: t("No page matches") })]));
    };
    input.addEventListener("input", () => { on = 0; draw(); });
    input.addEventListener("keydown", (e) => {
      const links = list.querySelectorAll("a");
      if (e.key === "ArrowDown" || e.key === "ArrowUp") { e.preventDefault(); on = (on + (e.key === "ArrowDown" ? 1 : -1) + links.length) % Math.max(links.length, 1); draw(); }
      if (e.key === "Enter" && links[on]) { location.assign(links[on].href); }
    });
    paletteEl.addEventListener("shown.bs.modal", () => { input.value = ""; on = 0; draw(); input.focus(); });
  }
  function openPalette() {
    if (!document.querySelector(".page-index-list")) { return; }
    if (!paletteEl) { buildPalette(); }
    bootstrap.Modal.getOrCreateInstance(paletteEl).show();
  }
  document.addEventListener("click", (e) => { if (e.target.closest("[data-open-palette]")) { openPalette(); } });
  document.addEventListener("keydown", (e) => {
    const typing = /^(INPUT|TEXTAREA|SELECT)$/.test(document.activeElement?.tagName || "") || document.activeElement?.isContentEditable;
    if (((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") || (e.key === "/" && !typing)) { e.preventDefault(); openPalette(); }
  });

  // ----- "New ..." links end in #new: open the page's create form (its main button) at once
  function openNewForm() {
    if (location.hash !== "#new") { return; }
    const button = document.querySelector("main .page-head [data-bs-toggle=modal], main [data-bs-toggle=modal].btn-primary, main [data-bmp-modal].btn-primary");
    history.replaceState(null, "", location.pathname + location.search);
    if (button) { setTimeout(() => button.click(), 150); }
  }

  // ----- password fields on the public pages get a show/hide button
  function passwordToggles() {
    document.querySelectorAll("input[type=password]").forEach((input) => {
      if (input.dataset.toggle || input.closest(".password-toggle")) { return; }
      input.dataset.toggle = "1";
      const wrap = document.createElement("div"); wrap.className = "password-toggle";
      input.parentNode.insertBefore(wrap, input); wrap.appendChild(input);
      const b = document.createElement("button"); b.type = "button"; b.setAttribute("aria-label", t("Show password")); b.innerHTML = '<i class="bi bi-eye" aria-hidden="true"></i>';
      b.addEventListener("click", () => {
        const show = input.type === "password"; input.type = show ? "text" : "password";
        b.firstChild.className = show ? "bi bi-eye-slash" : "bi bi-eye"; b.setAttribute("aria-label", t(show ? "Hide password" : "Show password"));
      });
      wrap.appendChild(b);
    });
  }

  if (document.readyState === "loading") { document.addEventListener("DOMContentLoaded", () => { enhance(); hoistModals(); openNewForm(); }); } else { enhance(); hoistModals(); openNewForm(); }
})();
