try {
    const stored = localStorage.getItem("vigil-theme");
    document.documentElement.dataset.theme = stored === "midnight" || stored === "night"
        || (!stored && matchMedia("(prefers-color-scheme: dark)").matches) ? "midnight" : "daylight";
} catch {
    document.documentElement.dataset.theme = "daylight";
}
