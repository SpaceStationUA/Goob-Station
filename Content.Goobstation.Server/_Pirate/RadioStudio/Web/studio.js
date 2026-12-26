// SPDX-License-Identifier: AGPL-3.0-or-later
"use strict";
const $ = id => document.getElementById(id);
const config = JSON.parse($("config").textContent);
const ticket = location.hash.slice(1);
history.replaceState(null, "", location.pathname);

const player = new Audio();
player.crossOrigin = "anonymous";
const queue = [];
let pending;
let current = -1;
let sourceUrl;
let socket, context, graph, worklet, music, mic, monitor;
let input, stream;
let ready = false;
let playing = false;
let finished = false;
let requesting = false;

function notice(text = "") {
    $("notice").textContent = text;
    $("notice").hidden = !text;
}

// Native confirm() would block the audio worklet messages during the broadcast.
function ask(question, action) {
    const dialog = $("confirmation");
    $("question").textContent = question;
    $("accept").textContent = action;
    dialog.returnValue = "";
    return new Promise(resolve => {
        dialog.onclose = () => resolve(dialog.returnValue === "ok" && ready);
        dialog.showModal();
    });
}

function refresh() {
    const active = ready && (playing || stream);
    $("air").classList.toggle("live", !!active);
    $("air").textContent = active ? "В ефірі" : "Поза ефіром";
    $("talk").setAttribute("aria-pressed", String(!!stream));
    $("micLabel").textContent = stream ? "Вимкнути мікрофон" : requesting ? "Дозвольте доступ…" : "Увімкнути мікрофон";
    $("talk").disabled = !ready || requesting;
    $("end").disabled = !ready;
    $("workspace").inert = !ready;
    $("save").disabled = $("saveCurrent").disabled = $("clear").disabled = !queue.length;
    $("play").disabled = !ready || current < 0;
    $("prev").disabled = !ready || current < 1;
    $("next").disabled = !ready || current < 0 || current + 1 >= queue.length;
    const stop = pending || queue[current]?.kind === "station";
    const idle = !pending && player.paused;
    $("playIcon").setAttribute("d", idle ? "M6 3v18l15-9z" : stop ? "M4 4h16v16H4z" : "M5 4h5v16H5zM14 4h5v16h-5z");
    $("playLabel").textContent = idle ? "В ефір" : pending ? "Скасувати" : stop ? "Зупинити" : "Пауза";
    $("track").closest(".display").classList.toggle("playing", playing);
    const buffering = !playing && !player.paused;
    const source = queue[current] ? describe(queue[current]) : "Додайте музику до черги";
    $("source").textContent = pending ? "Підключення…" : buffering ? "Буферизація…" : source;
}

function updateInputs() {
    worklet?.port.postMessage({ music: playing && ready, mic: !!stream && ready });
    refresh();
}

function updateGains() {
    $("musicLevel").textContent = $("music").value + "%";
    $("micLevel").textContent = $("mic").value + "%";
    if (!music)
        return;
    music.gain.setTargetAtTime($("music").value / 100, context.currentTime, 0.015);
    mic.gain.setTargetAtTime($("mic").value / 100, context.currentTime, 0.015);
    monitor.gain.setTargetAtTime($("monitor").checked ? 1 : 0, context.currentTime, 0.015);
}

function stopMic() {
    input?.disconnect();
    input = null;
    stream?.getTracks().forEach(track => track.stop());
    stream = null;
    $("micMeter").style.clipPath = "inset(0 100% 0 0)";
    updateInputs();
}

function finish(message) {
    if (finished)
        return;
    finished = true;
    ready = false;
    for (const dialog of document.querySelectorAll("dialog[open]"))
        dialog.close("cancel");
    resetPlayer();
    stopMic();
    socket?.close();
    context?.close();
    $("status").classList.remove("ready");
    $("status").textContent = "Студію закрито";
    $("seek").disabled = true;
    notice(message);
}

function connect(urls) {
    socket = new WebSocket(urls.shift());
    socket.onopen = () => socket.send(JSON.stringify({ t: "studio", token: ticket }));
    socket.onmessage = event => {
        if (finished || JSON.parse(event.data).t !== "ready")
            return;
        ready = true;
        $("status").classList.add("ready");
        $("status").textContent = "Пульт підключено";
        refresh();
    };
    socket.onclose = () => {
        if (!ready && !finished && urls.length)
            return connect(urls);
        finish("Зв’язок із пультом припинено. Для нового ефіру відкрийте студію з мікшера в грі.");
    };
}

async function buildGraph() {
    await context.audioWorklet.addModule("studio-worklet.js");
    if (!ready)
        return;
    worklet = new AudioWorkletNode(context, "radio-studio", {
        numberOfInputs: 2, numberOfOutputs: 1, outputChannelCount: [1], channelCount: 1, channelCountMode: "explicit",
    });
    worklet.onprocessorerror = () => finish("Не вдалося обробити звук. Відкрийте студію ще раз.");
    music = context.createGain();
    mic = context.createGain();
    monitor = context.createGain();
    context.createMediaElementSource(player).connect(music);
    music.connect(worklet, 0, 0);
    mic.connect(worklet, 0, 1);
    music.connect(monitor).connect(context.destination);
    // The worklet leaves its output silent. Never monitor the microphone locally.
    worklet.connect(context.destination);
    updateGains();

    worklet.port.onmessage = ({ data: { buffer, at } }) => {
        // Do not replay stale audio in a burst after the tab or its main thread was suspended.
        if (!ready || socket.readyState !== WebSocket.OPEN || context.currentTime - at > 0.18 ||
            (!stream && (buffer.byteLength === 2560 || !playing)))
            return;
        if (socket.bufferedAmount < 12800)
            socket.send(buffer);
        const samples = new DataView(buffer);
        for (const [id, offset] of [["musicMeter", 0], ["micMeter", 1280]]) {
            let peak = 0;
            if (offset < buffer.byteLength)
                for (let i = offset; i < offset + 1280; i += 4)
                    peak = Math.max(peak, Math.abs(samples.getInt16(i, true)) / 32768);
            $(id).style.clipPath = "inset(0 " + (100 - 100 * Math.sqrt(peak)) + "% 0 0)";
        }
    };
}

async function enableSound() {
    context ??= new AudioContext();
    const resumed = context.resume();
    graph ??= buildGraph();
    await Promise.all([resumed, graph]);
}

$("talk").onclick = async () => {
    if (stream)
        return stopMic();

    notice();
    requesting = true;
    refresh();
    let capture;
    try {
        await enableSound();
        if (!ready)
            return;
        capture = await navigator.mediaDevices.getUserMedia({
            audio: { echoCancellation: true, noiseSuppression: true, channelCount: 1 },
        });
        if (!ready) {
            capture.getTracks().forEach(track => track.stop());
            return;
        }
        input = context.createMediaStreamSource(capture);
        input.connect(mic);
        stream = capture;
        capture.getAudioTracks()[0].onended = () => {
            if (capture === stream)
                stopMic();
        };
    } catch {
        capture?.getTracks().forEach(track => track.stop());
        if (ready)
            notice("Не вдалося увімкнути мікрофон. Перевірте дозвіл браузера та обраний пристрій.");
    } finally {
        requesting = false;
        updateInputs();
    }
};

function time(value) {
    const seconds = Number.isFinite(value) ? Math.floor(value) : 0;
    return Math.floor(seconds / 60) + ":" + String(seconds % 60).padStart(2, "0");
}

function describe(track) {
    switch (track.kind) {
        case "file": return "Файл · " + track.file.name.split(".").pop().toUpperCase();
        case "library": return track.artist + " · Медіатека";
        case "station": return "Радіо · " + new URL(track.url).hostname;
        case "url": return "Посилання · " + new URL(track.url).hostname;
    }
}

function icon(id) {
    const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    const use = document.createElementNS(svg.namespaceURI, "use");
    use.setAttribute("href", "#" + id);
    svg.append(use);
    svg.setAttribute("aria-hidden", "true");
    return svg;
}

function button(label, action, symbol, style = "quiet") {
    const btn = document.createElement("button");
    btn.className = style;
    btn.title = label;
    btn.setAttribute("aria-label", label);
    btn.onclick = action;
    if (symbol)
        btn.append(icon(symbol));
    return btn;
}

function details(name, subtitle) {
    const box = document.createElement("span");
    box.className = "details";
    const title = document.createElement("strong");
    title.dir = "auto";
    title.textContent = title.title = name;
    const sub = document.createElement("small");
    sub.append(subtitle);
    box.append(title, sub);
    return box;
}

function move(from, to) {
    const active = queue[current];
    queue.splice(to, 0, ...queue.splice(from, 1));
    current = queue.indexOf(active);
    renderQueue();
    $("list").children[to].querySelector(".entry").focus();
}

function remove(index) {
    queue.splice(index, 1);
    if (current === index)
        return select(Math.min(index, queue.length - 1), false);
    if (index < current)
        current--;
    renderQueue();
}

function renderQueue() {
    $("empty").hidden = queue.length > 0;
    $("count").textContent = queue.length;
    $("track").textContent = $("track").title = queue[current]?.name ?? "Виберіть трек";
    $("position").textContent = current < 0 ? "Програвач" : "Трек " + (current + 1) + " / " + queue.length;
    const rows = queue.map((track, index) => {
        const row = document.createElement("li");
        row.classList.toggle("current", index === current);
        const item = button("Вибрати " + track.name, () => {
            if (current !== index)
                select(index, !player.paused || !!pending);
        }, null, "entry");
        const number = document.createElement("span");
        number.className = "index";
        if (current === index) {
            number.append(icon("wave"));
            item.setAttribute("aria-current", "true");
        } else
            number.textContent = index + 1;
        item.append(number, details(track.name, describe(track)));
        const up = button("Перемістити вгору", () => move(index, index - 1), "up");
        const down = button("Перемістити вниз", () => move(index, index + 1), "down");
        up.disabled = index === 0;
        down.disabled = index === queue.length - 1;
        row.append(item, up, down, button("Прибрати " + track.name, () => remove(index), "cross", "quiet remove"));
        return row;
    });
    $("list").replaceChildren(...rows);
    refresh();
}

function enqueue(tracks) {
    if (!ready || !tracks.length)
        return;
    for (const track of tracks)
        queue.push({ ...track });
    if (current < 0)
        select(0, false);
    else
        renderQueue();
}

function resetPlayer() {
    pending?.abort();
    pending = null;
    playing = false;
    player.pause();
    player.removeAttribute("src");
    player.load();
    if (sourceUrl)
        URL.revokeObjectURL(sourceUrl);
    sourceUrl = null;
    $("musicMeter").style.clipPath = "inset(0 100% 0 0)";
    $("seek").disabled = true;
    $("seek").value = 0;
    $("elapsed").textContent = "0:00";
    $("duration").textContent = queue[current]?.kind === "station" ? "Наживо" : "0:00";
    updateInputs();
}

function select(index, start) {
    current = index;
    resetPlayer();
    notice();
    const track = queue[current];
    if (track?.kind === "file")
        player.src = sourceUrl = URL.createObjectURL(track.file);
    renderQueue();
    const list = $("list");
    const row = list.children[current];
    if (row)
        list.scrollTop = Math.max(0, row.offsetTop - list.offsetTop - (list.clientHeight - row.clientHeight) / 2);
    if (start && track)
        play();
}

function playbackError() {
    if (!ready || !queue[current])
        return;
    const kind = queue[current].kind;
    resetPlayer();
    if (kind === "library")
        notice("Не вдалося завантажити трек із медіатеки. Спробуйте ще раз.");
    else if (kind === "file")
        notice("Браузер не може прочитати цей файл. Виберіть інший трек.");
    else
        notice("Джерело недоступне. Перевірте пряме HTTPS-посилання, формат аудіо й дозвіл на доступ (CORS).");
}

async function play() {
    notice();
    const track = queue[current];
    const request = pending = new AbortController();
    refresh();
    try {
        await enableSound();
        if (request.signal.aborted)
            return;
        // Only the built-in catalog may receive a studio ticket. Never forward it on redirects.
        if (!player.hasAttribute("src")) {
            if (track.kind === "library") {
                const item = config.library.find(t => t.url === track.url);
                const response = await fetch(item.url, {
                    mode: "same-origin", redirect: "error", signal: request.signal,
                    headers: { "X-Studio-Ticket": ticket },
                });
                if (!response.ok)
                    throw new Error("Library request failed");
                const blob = await response.blob();
                if (request.signal.aborted)
                    return;
                player.src = sourceUrl = URL.createObjectURL(blob);
            } else if (track.kind === "file")
                player.src = sourceUrl = URL.createObjectURL(track.file);
            else
                player.src = track.url;
        }
        await player.play();
    } catch {
        if (!request.signal.aborted)
            playbackError();
    } finally {
        if (request === pending) {
            pending = null;
            refresh();
        }
    }
}

function add(files) {
    const valid = Array.from(files).filter(file => /\.(mp3|ogg|wav)$/i.test(file.name));
    enqueue(valid.map(file => ({ kind: "file", name: file.name, file })));
    notice(valid.length === files.length ? "" : "Оберіть аудіофайли MP3, OGG або WAV.");
}

player.ondurationchange = () => {
    const seekable = ready && queue[current]?.kind !== "station" && Number.isFinite(player.duration);
    $("seek").disabled = !seekable;
    if (seekable)
        $("seek").max = player.duration;
    $("duration").textContent = seekable ? time(player.duration) :
        queue[current]?.kind === "station" || player.duration === Infinity ? "Наживо" : "0:00";
};
player.ontimeupdate = () => {
    $("elapsed").textContent = time(player.currentTime);
    if (!$("seek").disabled)
        $("seek").value = player.currentTime;
};
player.onplaying = () => { playing = true; updateInputs(); };
player.onpause = player.onwaiting = () => {
    playing = false;
    $("musicMeter").style.clipPath = "inset(0 100% 0 0)";
    updateInputs();
};
player.onended = () => {
    playing = false;
    updateInputs();
    if (ready && queue[current]?.kind === "station") {
        resetPlayer();
        notice("Радіопотік завершився. Натисніть «В ефір», щоб підключитися знову.");
    } else if (ready && current + 1 < queue.length)
        select(current + 1, true);
};
player.onerror = playbackError;
$("seek").oninput = () => { player.currentTime = Number($("seek").value); };
$("play").onclick = () => {
    if (pending || (!player.paused && queue[current].kind === "station"))
        resetPlayer();
    else if (player.paused)
        play();
    else
        player.pause();
};
$("prev").onclick = () => select(current - 1, !player.paused || !!pending);
$("next").onclick = () => select(current + 1, !player.paused || !!pending);
$("clear").onclick = async () => {
    if (await ask("Очистити чергу й зупинити музику?", "Очистити")) {
        queue.length = 0;
        select(-1, false);
    }
};
$("add").onclick = () => $("files").click();
$("files").onchange = event => { add(event.target.files); event.target.value = ""; };
// Dropping a file outside the queue must not navigate away from a single-use session.
for (const type of ["dragover", "drop"]) {
    document.addEventListener(type, event => {
        if (event.dataTransfer.types.includes("Files"))
            event.preventDefault();
    });
}
$("workspace").ondragover = event => {
    if (event.dataTransfer.types.includes("Files"))
        $("workspace").classList.add("drag");
};
$("workspace").ondragleave = event => {
    if (!$("workspace").contains(event.relatedTarget))
        $("workspace").classList.remove("drag");
};
$("workspace").ondrop = event => {
    event.preventDefault();
    $("workspace").classList.remove("drag");
    if (event.dataTransfer.files.length) {
        showPane("queue");
        add(event.dataTransfer.files);
    }
};
for (const id of ["music", "mic", "monitor"])
    $(id).oninput = updateGains;
$("end").onclick = () => finish("Ефір завершено. Студію можна відкрити з мікшера.");
window.addEventListener("pagehide", () => finish("Ефір завершено."));

if (!window.isSecureContext || !window.AudioWorkletNode)
    finish("Для студії потрібен браузер із підтримкою Web Audio та захищене з’єднання HTTPS або localhost.");
else if (!ticket)
    finish("Відкрийте радіостудію кнопкою на мікшері у грі.");
else {
    const local = new URL("../ws", location.href);
    local.protocol = location.protocol === "https:" ? "wss:" : "ws:";
    const urls = [local.href];
    if (location.protocol === "http:" && config.wsPort)
        urls.push("ws://" + location.hostname + ":" + config.wsPort + "/voice/ws");
    connect(config.wsUrl ? [config.wsUrl] : urls);
}
