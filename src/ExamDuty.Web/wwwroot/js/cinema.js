const photoDuration = 7000;
const dissolveDuration = 780;
const reduced = matchMedia("(prefers-reduced-motion: reduce)");
const desktop = matchMedia("(min-width: 769px)");
const connection = navigator.connection;

class MediaSequence {
    constructor(root) {
        this.root = root;
        this.scenes = root.querySelector(".media-scenes");
        this.button = root.querySelector("[data-media-toggle]");
        this.icon = this.button.querySelector("use");
        this.label = root.dataset.sequenceLabel;
        this.templates = [...root.querySelector("[data-scene-template]").content.children];
        this.current = this.scenes.firstElementChild;
        this.poster = this.current.cloneNode(true);
        this.index = 0;
        this.remaining = photoDuration;
        this.visibility = 0;
        this.choice = null;
        this.running = false;
        this.loading = false;
        this.advancePending = false;
        this.failed = new Set();

        this.button.hidden = false;
        this.button.addEventListener("click", () => {
            const wasPlaying = this.wantsMotion();
            this.choice = !wasPlaying;
            if (!wasPlaying) this.failed.clear();
            coordinate();
        });
    }

    wantsMotion() {
        return this.choice ?? (desktop.matches && !reduced.matches && !connection?.saveData);
    }

    setRunning(running) {
        const action = this.wantsMotion() ? "Pause" : "Play";
        const title = action + " " + this.label;
        if (this.button.title !== title) {
            this.button.setAttribute("aria-label", title);
            this.button.title = title;
            this.icon.setAttribute("href", "/img/icons.svg#" + action.toLowerCase());
        }
        if (running === this.running) return;

        this.running = running;
        this.root.classList.toggle("is-running", running);
        if (running) this.root.classList.add("has-motion");
        if (!running) {
            if (this.timer !== undefined) {
                clearTimeout(this.timer);
                this.timer = undefined;
                this.remaining = Math.max(0, this.clockEnd - performance.now());
            }
            this.fade?.pause();
            if (this.current instanceof HTMLVideoElement) this.current.pause();
        } else {
            if (this.fade) this.fade.play();
            else this.resumeScene();
        }
    }

    resumeScene() {
        if (!this.running || this.loading) return;
        if (this.advancePending) {
            void this.advance();
        } else if (this.current instanceof HTMLVideoElement) {
            this.current.play().catch(() => {
                if (this.running) void this.advance();
            });
        } else {
            this.clockEnd = performance.now() + this.remaining;
            this.timer = setTimeout(() => {
                this.timer = undefined;
                void this.advance();
            }, this.remaining);
        }
    }

    async advance() {
        this.advancePending = true;
        if (!this.running || this.loading || this.fade) return;
        this.loading = true;
        let ready;
        let nextIndex = this.index;
        for (let tried = 1; tried <= this.templates.length; tried++) {
            nextIndex = (this.index + tried) % (this.templates.length + 1);
            if (this.failed.has(nextIndex)) continue;
            ready = await this.prepare(nextIndex);
            if (ready) break;
            this.failed.add(nextIndex);
            if (!this.running) {
                this.loading = false;
                return;
            }
        }
        this.loading = false;
        if (!ready) {
            this.choice = false;
            coordinate();
            return;
        }
        if (!this.running) {
            this.prepared = { scene: ready, index: nextIndex };
            return;
        }
        this.show(ready, nextIndex);
    }

    async prepare(index) {
        if (this.prepared?.index === index) {
            const scene = this.prepared.scene;
            this.prepared = undefined;
            return scene;
        }
        if (index === 0) {
            const poster = this.poster.cloneNode(true);
            try { await poster.querySelector("img").decode(); }
            catch { return null; }
            return poster;
        }

        const scene = document.importNode(this.templates[index - 1], true);
        scene.src = scene.dataset.src;
        if (scene instanceof HTMLVideoElement) {
            scene.preload = "auto";
            scene.muted = true;
            scene.hidden = true;
            this.scenes.append(scene);
            const ok = await waitForFrame(scene);
            if (!ok) {
                scene.remove();
                scene.removeAttribute("src");
                scene.load();
                return null;
            }
        } else {
            try { await scene.decode(); }
            catch { return null; }
        }
        return scene;
    }

    show(scene, index) {
        const previous = this.current;
        if (previous instanceof HTMLVideoElement) previous.pause();
        scene.classList.remove("is-current");
        scene.classList.add("is-entering");
        this.scenes.append(scene);
        scene.hidden = false;
        this.fade = scene.animate([{ opacity: 0 }, { opacity: 1 }],
            { duration: reduced.matches ? 0 : dissolveDuration, easing: "ease-in-out", fill: "both" });
        this.fade.finished.then(() => {
            scene.classList.replace("is-entering", "is-current");
            this.fade.cancel();
            this.fade = undefined;
            previous.remove();
            if (previous instanceof HTMLVideoElement) {
                previous.removeAttribute("src");
                previous.load();
            }
            this.current = scene;
            this.index = index;
            this.remaining = photoDuration;
            this.advancePending = false;
            if (scene instanceof HTMLVideoElement) {
                scene.addEventListener("ended", () => void this.advance(), { once: true });
                scene.addEventListener("error", () => {
                    this.failed.add(index);
                    void this.advance();
                }, { once: true });
            }
            this.resumeScene();
        });
    }
}

function waitForFrame(video) {
    if (video.readyState >= HTMLMediaElement.HAVE_CURRENT_DATA) return Promise.resolve(true);
    return new Promise(resolve => {
        const complete = ok => {
            clearTimeout(timeout);
            video.removeEventListener("loadeddata", loaded);
            video.removeEventListener("error", failed);
            resolve(ok);
        };
        const loaded = () => complete(true);
        const failed = () => complete(false);
        const timeout = setTimeout(failed, 8000);
        video.addEventListener("loadeddata", loaded, { once: true });
        video.addEventListener("error", failed, { once: true });
        video.load();
    });
}

const sequences = [...document.querySelectorAll("[data-media-sequence]")].map(root => new MediaSequence(root));

function coordinate() {
    let active;
    if (!document.hidden) {
        for (const sequence of sequences) {
            if (sequence.visibility >= .22 && sequence.wantsMotion() &&
                (!active || sequence.visibility > active.visibility)) active = sequence;
        }
    }
    for (const sequence of sequences) {
        if (sequence !== active) sequence.setRunning(false);
    }
    active?.setRunning(true);
}

if (sequences.length > 0) {
    if ("IntersectionObserver" in window) {
        const byRoot = new Map(sequences.map(sequence => [sequence.root, sequence]));
        const watch = new IntersectionObserver(entries => {
            for (const entry of entries) byRoot.get(entry.target).visibility = entry.intersectionRatio;
            coordinate();
        }, { threshold: [0, .22, .4, .65, .85, 1] });
        sequences.forEach(sequence => watch.observe(sequence.root));
    } else {
        sequences[0].visibility = 1;
        coordinate();
    }

    document.addEventListener("visibilitychange", coordinate);
    reduced.addEventListener("change", () => {
        sequences.forEach(sequence => sequence.choice = null);
        coordinate();
    });
    desktop.addEventListener("change", coordinate);
    connection?.addEventListener?.("change", coordinate);
}
