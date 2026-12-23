const flow = document.querySelector("[data-auth-flow]");
const stages = new Map([...flow.querySelectorAll("[data-auth-stage]")].map(panel => [panel.dataset.authStage, panel]));
const form = stages.get("form");
const email = form.querySelector("input[autocomplete=username]");
const password = form.querySelector("input[autocomplete=current-password]");
const choice = form.querySelector("[data-account-experience]");

function show(stage) {
    for (const [name, panel] of stages) panel.hidden = name !== stage;
    stages.get(stage).classList.add("stage-transition");
    document.body.dataset.publicStage = stage;
    const target = stage === "form" ? email : stages.get(stage).querySelector("h1");
    target.focus({ preventScroll: true });
    if (window.scrollY > 0) window.scrollTo({ top: 0 });
}

document.addEventListener("click", event => {
    const link = event.target.closest("a[data-auth-go], a[data-account-type]");
    if (!link || event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    if (link.dataset.accountType) {
        choice.value = link.dataset.accountType;
        form.dataset.role = choice.value;
        form.querySelector("[data-role-label]").textContent = link.dataset.role;
        for (const part of ["heading", "description", "help"]) {
            form.querySelector("[data-role-" + part + "]").textContent = link.dataset[part];
        }
        show("form");
    } else {
        password.value = "";
        password.dispatchEvent(new Event("vigil:mask-password"));
        for (const error of form.querySelectorAll(".validation-summary-errors, .field-validation-error")) {
            error.textContent = "";
            error.classList.replace("validation-summary-errors", "validation-summary-valid");
            error.classList.replace("field-validation-error", "field-validation-valid");
        }
        for (const input of form.querySelectorAll(".input-validation-error")) input.classList.remove("input-validation-error");
        show(link.dataset.authGo);
    }
});

const initialError = form.querySelector(".validation-summary-errors, .input-validation-error");
if (initialError && !form.hidden) requestAnimationFrame(() => initialError.focus({ preventScroll: true }));
