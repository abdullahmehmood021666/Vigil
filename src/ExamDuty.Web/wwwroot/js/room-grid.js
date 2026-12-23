const grid = document.querySelector("#availability");
const filters = grid.querySelector(":scope > form");
filters.querySelector("button").hidden = true;
filters.addEventListener("change", () => filters.requestSubmit());
grid.addEventListener("click", event => {
    const tile = event.target.closest("button[aria-controls]");
    if (tile) {
        document.getElementById(tile.getAttribute("aria-controls")).showModal();
        return;
    }
    const link = event.target.closest("dialog a");
    if (!link) return;
    const { editRoom, bookRoom, start, end } = link.dataset;
    const edit = document.getElementById("room-" + editRoom);
    const form = document.getElementById("new-booking");
    link.closest("dialog").close();
    if (edit) {
        event.preventDefault();
        edit.open = true;
        edit.querySelector("summary").focus();
        edit.scrollIntoView({ block: "center" });
    } else if (bookRoom && form?.elements.roomCode) {
        form.elements.roomCode.value = bookRoom;
        form.elements.date.value = filters.elements.day.value;
        form.elements.start.value = start;
        form.elements.end.value = end;
        form.elements.departmentId.focus();
    }
});
