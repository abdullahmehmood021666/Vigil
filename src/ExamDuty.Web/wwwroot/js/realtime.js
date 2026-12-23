const notice = document.querySelector("[data-duty-notice]");
if (notice && window.signalR) {
    const connection = new window.signalR.HubConnectionBuilder()
        .withUrl("/hubs/duties")
        .withAutomaticReconnect()
        .build();

    connection.on("DutiesRevised", message => {
        notice.querySelector("span").textContent = message;
        notice.hidden = false;
        const badge = document.querySelector("[data-duty-badge]");
        if (badge) badge.hidden = false;
    });

    connection.start().catch(() => {
        // Stored notices remain available on My Duties.
    });
}
