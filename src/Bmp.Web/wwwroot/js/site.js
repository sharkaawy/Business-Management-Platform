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

  if (document.readyState === "loading") { document.addEventListener("DOMContentLoaded", enhance); } else { enhance(); }
})();
