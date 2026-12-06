export function matchesSchedule(change, branch, day) {
    return change?.branchId === branch && (change.day === null || change.day === day);
}

export function mountScheduleLive(root, connection, environment = globalThis) {
    const select = root.querySelector('[data-branch-select]');
    const date = root.querySelector('[data-schedule-date]');
    const banner = root.querySelector('[data-schedule-offline]');
    const doc = root.ownerDocument;
    const branch = () => Number(select?.value ?? root.dataset.branch);
    const refresh = () => root.dispatchEvent(new CustomEvent('aerozone:schedule-live-refresh'));
    let poll;
    let debounce;
    let active = true;
    let denied = false;
    let joining = false;
    let selected = 0;
    let generation = 0;

    function degraded() {
        banner.hidden = false;
        if (active && !denied && poll === undefined) {
            poll = environment.setInterval(() => {
                if (doc.hidden) return;
                refresh();
                void join();
            }, 15000);
        }
    }

    function connected() {
        environment.clearInterval(poll);
        poll = undefined;
        banner.hidden = true;
    }

    async function join() {
        if (!active || denied || joining || !branch() || !connection) return;
        const id = branch();
        const attempt = generation;
        joining = true;
        try {
            if (connection.state === 'Disconnected') await connection.start();
            if (connection.state !== 'Connected' || attempt !== generation) return;
            if (selected !== id) {
                await connection.invoke('JoinBranch', id);
                if (!active || denied || attempt !== generation) return;
                selected = id;
                connected();
                if (!doc.hidden) refresh();
            }
        } catch {
            if (active && !denied) degraded();
        } finally {
            joining = false;
            if (attempt !== generation && active && !denied) void join();
        }
    }

    function disconnected() {
        selected = 0;
        generation++;
        if (active && !denied) degraded();
    }

    connection?.on('bookingChanged', change => {
        if (!active || denied || doc.hidden || selected !== branch() || !matchesSchedule(change, branch(), date.value)) return;
        environment.clearTimeout(debounce);
        debounce = environment.setTimeout(() => {
            if (!doc.hidden && selected === branch() && matchesSchedule(change, branch(), date.value)) refresh();
        }, 150);
    });
    connection?.onreconnecting(disconnected);
    connection?.onreconnected(() => { disconnected(); void join(); });
    connection?.onclose(disconnected);
    select?.addEventListener('change', () => { disconnected(); void join(); });
    root.addEventListener('aerozone:schedule-denied', () => {
        denied = true;
        connected();
        environment.clearTimeout(debounce);
        void connection?.stop();
    });
    environment.addEventListener('offline', disconnected);
    environment.addEventListener('online', () => { if (!denied) { refresh(); void join(); } });
    doc.addEventListener('visibilitychange', () => {
        if (!active || denied || doc.hidden) return;
        environment.clearTimeout(debounce);
        refresh();
        void join();
    });
    environment.addEventListener('pagehide', () => {
        active = false;
        connected();
        environment.clearTimeout(debounce);
        void connection?.stop();
    });
    environment.addEventListener('pageshow', event => {
        if (!event.persisted || denied) return;
        active = true;
        disconnected();
        void join();
    });
    degraded();
    void join();
}

if (typeof document !== 'undefined') {
    const root = document.querySelector('[data-schedule]');
    if (root?.querySelector('[data-schedule-offline]')) {
        const connection = globalThis.signalR && new signalR.HubConnectionBuilder().withUrl('/hubs/schedule')
            .withAutomaticReconnect().configureLogging(signalR.LogLevel.None).build();
        mountScheduleLive(root, connection);
    }
}
