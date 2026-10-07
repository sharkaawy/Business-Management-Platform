// BMP shell behaviour. No framework: theme, direction, status pills, double-submit and confirmation guards.
(function () {
  "use strict";

  const root = document.documentElement;
  const store = {
    get: (k) => { try { return localStorage.getItem(k); } catch { return null; } },
    set: (k, v) => { try { localStorage.setItem(k, v); } catch { /* private mode: the choice just does not persist */ } },
  };

  // ----- theme (light, dark) and direction (ltr, rtl). The head script has already applied the saved choice before first paint.
  function applyTheme(theme) {
    root.setAttribute("data-bs-theme", theme);
    document.querySelectorAll("[data-theme-icon]").forEach((el) => {
      el.className = theme === "dark" ? "bi bi-sun" : "bi bi-moon-stars";
    });
  }

  function applyDirection(dir) {
    root.setAttribute("dir", dir);
    root.setAttribute("lang", dir === "rtl" ? "ar" : "en");
    const ltr = document.getElementById("bs-ltr");
    const rtl = document.getElementById("bs-rtl");
    if (ltr && rtl) {
      ltr.media = dir === "rtl" ? "not all" : "all";
      rtl.media = dir === "rtl" ? "all" : "not all";
    }
    document.querySelectorAll("[data-dir-label]").forEach((el) => { el.textContent = dir === "rtl" ? "EN" : "عربي"; });
  }

  applyTheme(root.getAttribute("data-bs-theme") || "light");
  applyDirection(root.getAttribute("dir") || "ltr");

  document.addEventListener("click", (event) => {
    const themeButton = event.target.closest("[data-toggle-theme]");
    if (themeButton) {
      const next = root.getAttribute("data-bs-theme") === "dark" ? "light" : "dark";
      store.set("bmp-theme", next);
      applyTheme(next);
    }

    const dirButton = event.target.closest("[data-toggle-dir]");
    if (dirButton) {
      const next = root.getAttribute("dir") === "rtl" ? "ltr" : "rtl";
      store.set("bmp-dir", next);
      applyDirection(next);
    }
  });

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
  }

  // ----- guards: no double posts, and a question before anything that cancels or switches something off
  document.addEventListener("submit", (event) => {
    const form = event.target;
    const submitter = event.submitter;
    if (submitter && submitter.classList.contains("btn-outline-danger") && !submitter.hasAttribute("data-no-confirm")) {
      if (!window.confirm(submitter.getAttribute("data-confirm") || "Are you sure?")) {
        event.preventDefault();
        return;
      }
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
      if (!response.ok) { showError(form, '<div class="alert alert-danger" role="alert">Something went wrong. Please try again.</div>'); return; }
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
      showError(form, '<div class="alert alert-danger" role="alert">Network error. Please try again.</div>');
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
    cancel.type = "button"; cancel.className = "btn btn-outline-secondary"; cancel.setAttribute("data-bs-dismiss", "modal"); cancel.textContent = "Cancel";
    footer.replaceChildren(cancel);
    form.querySelectorAll("[type=submit], button:not([type])").forEach((b) => { b.type = "submit"; b.setAttribute("form", "bmpModalForm"); footer.appendChild(b); });
    footer.classList.remove("d-none");
    bootstrap.Modal.getOrCreateInstance(shellEl).show();
  });

  if (shellEl) { shellEl.addEventListener("hidden.bs.modal", () => { shellEl.querySelector(".modal-body").replaceChildren(); shellEl.querySelector(".modal-footer").replaceChildren(); }); }


  if (document.readyState === "loading") { document.addEventListener("DOMContentLoaded", () => { enhance(); hoistModals(); }); } else { enhance(); hoistModals(); }
})();
