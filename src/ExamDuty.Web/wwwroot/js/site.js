const themeToggle = document.querySelector("[data-theme-toggle]");
if (themeToggle) {
    const applyTheme = enabled => {
        document.documentElement.dataset.theme = enabled ? "midnight" : "daylight";
        themeToggle.setAttribute("aria-pressed", String(enabled));
    };

    applyTheme(document.documentElement.dataset.theme === "midnight");
    themeToggle.hidden = false;
    themeToggle.addEventListener("click", () => {
        const enabled = themeToggle.getAttribute("aria-pressed") !== "true";
        applyTheme(enabled);
        try {
            localStorage.setItem("vigil-theme", enabled ? "midnight" : "daylight");
        } catch {
            // Keep the current choice for this page when storage is unavailable.
        }
    });
}

for (const toggle of document.querySelectorAll("[data-password-toggle]")) {
    const input = document.getElementById(toggle.getAttribute("aria-controls"));
    if (!input || input.type !== "password") continue;
    const icon = toggle.querySelector("use");
    const setVisible = visible => {
        input.type = visible ? "text" : "password";
        toggle.setAttribute("aria-label", visible ? "Hide password" : "Show password");
        icon.setAttribute("href", visible ? "/img/icons.svg#eye-off" : "/img/icons.svg#eye");
    };
    input.closest(".password-control").classList.add("is-enhanced");
    toggle.hidden = false;
    toggle.addEventListener("click", () => setVisible(input.type === "password"));
    input.addEventListener("vigil:mask-password", () => setVisible(false));
    window.addEventListener("pageshow", event => { if (event.persisted) setVisible(false); });
}

const railToggle = document.querySelector("[data-sidebar-toggle]");
if (railToggle) {
    const shell = railToggle.closest(".app-shell");
    const narrow = matchMedia("(max-width: 56rem)");
    const setRail = open => {
        shell.dataset.rail = open ? "open" : "closed";
        railToggle.setAttribute("aria-expanded", String(open));
    };
    setRail(!narrow.matches);
    narrow.addEventListener("change", () => setRail(!narrow.matches));
    railToggle.hidden = false;
    railToggle.addEventListener("click", () => {
        const open = shell.dataset.rail === "closed";
        setRail(open);
        if (open && narrow.matches) shell.querySelector(".workspace-nav a")?.focus();
    });
    shell.querySelector(".app-rail").addEventListener("click", event => {
        if (narrow.matches && event.target.closest("a")) setRail(false);
    });
    document.addEventListener("keydown", event => {
        if (event.key === "Escape" && narrow.matches && shell.dataset.rail === "open") {
            setRail(false);
            railToggle.focus();
        }
    });
    document.addEventListener("click", event => {
        if (narrow.matches && shell.dataset.rail === "open" && !event.target.closest(".app-rail,[data-sidebar-toggle]")) setRail(false);
    });
}

const profile = document.querySelector("[data-profile-menu]");
if (profile) {
    document.addEventListener("click", event => { if (!profile.contains(event.target)) profile.open = false; });
    document.addEventListener("keydown", event => {
        if (event.key !== "Escape" || !profile.open) return;
        profile.open = false;
        profile.querySelector("summary").focus();
    });
}

for (const preview of document.querySelectorAll("dialog[data-open-dialog]")) {
    if (typeof preview.showModal === "function") {
        preview.close();
        preview.showModal();
    }
}

const dialog = document.querySelector("[data-confirm-dialog]");
let pending;
let confirmedForm;
if (dialog && typeof dialog.showModal === "function") {
    document.addEventListener("submit", event => {
        const form = event.target;
        const action = event.submitter;
        const message = action?.dataset.confirm || form.dataset.confirm;
        if (!message || form === confirmedForm) return;
        event.preventDefault();
        pending = { form, action };
        dialog.querySelector("[data-confirm-message]").textContent = message;
        dialog.querySelector("[data-confirm-label]").textContent = action?.textContent.trim() || "Continue";
        dialog.returnValue = "cancel";
        dialog.showModal();
    });
    dialog.addEventListener("close", () => {
        if (!pending) return;
        const { form, action } = pending;
        pending = undefined;
        if (dialog.returnValue !== "continue") {
            action?.focus();
            return;
        }
        confirmedForm = form;
        try { form.requestSubmit(action ?? undefined); }
        finally { confirmedForm = undefined; }
    });
}

document.addEventListener("submit", event => {
    const form = event.target;
    if (event.defaultPrevented || !form.matches("[data-progress-form]")) return;
    if (form.getAttribute("aria-busy") === "true") {
        event.preventDefault();
        return;
    }
    form.setAttribute("aria-busy", "true");
    form.querySelectorAll("button[type=submit]").forEach(button => button.setAttribute("aria-disabled", "true"));
    form.querySelector("[data-progress]").hidden = false;
});

window.addEventListener("pageshow", () => {
    document.querySelectorAll("[data-progress-form]").forEach(form => {
        form.removeAttribute("aria-busy");
        form.querySelectorAll("button[type=submit]").forEach(button => button.removeAttribute("aria-disabled"));
        form.querySelector("[data-progress]").hidden = true;
    });
});

document.addEventListener("keydown", event => {
    if (event.key !== "/" || event.altKey || event.ctrlKey || event.metaKey || event.defaultPrevented) return;
    if (event.target.closest("input, textarea, select, [contenteditable], dialog")) return;
    const search = document.querySelector("input[type=search]");
    if (!search) return;
    event.preventDefault();
    search.focus();
});


document.querySelector("[data-focus-feedback]")?.focus();

const catalogEditor = document.querySelector('[data-catalog-edit="true"]');
if (catalogEditor) {
    const dialog = document.createElement("dialog");
    dialog.className = "site-dialog catalog-dialog";
    dialog.setAttribute("aria-labelledby", "catalog-edit-heading");
    catalogEditor.replaceWith(dialog);
    dialog.append(catalogEditor);
    dialog.addEventListener("cancel", event => {
        event.preventDefault();
        location.assign(dialog.querySelector("[data-catalog-cancel]").href);
    });
    dialog.showModal();
    dialog.querySelector("[data-focus-feedback]")?.focus();
}
const anchor = document.getElementById(location.hash.slice(1));
if (anchor?.id.startsWith("catalog-") && anchor.tagName === "TR") {
    anchor.querySelector("a")?.focus();
}

document.querySelector("[data-focus-target]")?.addEventListener("click", event => {
    document.getElementById(event.currentTarget.dataset.focusTarget)?.focus();
});

const offeringDepartment = document.querySelector("[data-offering-department]");
if (offeringDepartment) {
    const form = offeringDepartment.form;
    const filterChoices = () => {
        for (const select of [form.elements.ReferenceId, form.elements.SectionId]) {
            for (const option of select.querySelectorAll("option[data-department]")) {
                option.hidden = option.disabled = offeringDepartment.value !== "" &&
                    option.dataset.department !== offeringDepartment.value;
                if (option.disabled && option.selected) select.value = "";
            }
        }
    };
    offeringDepartment.addEventListener("change", filterChoices);
    filterChoices();
}
