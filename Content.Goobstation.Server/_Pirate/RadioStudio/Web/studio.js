// SPDX-License-Identifier: AGPL-3.0-or-later
"use strict";
const $ = id => document.getElementById(id);
const config = JSON.parse($("config").textContent);
const ticket = location.hash.slice(1);
history.replaceState(null, "", location.pathname);

const player = new Audio();
const queue = [];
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

function refresh() {
    const active = ready && (playing || stream);
    $("air").classList.toggle("live", !!active);
    $("air").textContent = active ? "В ефірі" : "Поза ефіром";
    $("talk").setAttribute("aria-pressed", String(!!stream));
    $("micLabel").textContent = stream ? "Вимкнути мікрофон" : requesting ? "Дозвольте доступ…" : "Увімкнути мікрофон";
    $("talk").disabled = !ready || requesting;
    $("add").disabled = $("end").disabled = !ready;
    $("play").disabled = !ready || current < 0;
    $("prev").disabled = !ready || current < 1;
    $("next").disabled = !ready || current < 0 || current + 1 >= queue.length;
    $("playIcon").setAttribute("d", player.paused ? "M6 3v18l15-9z" : "M5 4h5v16H5zM14 4h5v16h-5z");
    $("playLabel").textContent = player.paused ? "В ефір" : "Пауза";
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
    playing = false;
    player.pause();
    stopMic();
    if (sourceUrl)
        URL.revokeObjectURL(sourceUrl);
    socket?.close();
    context?.close();
    $("status").classList.remove("ready");
    $("status").textContent = "Студію закрито";
    $("seek").disabled = true;
    $("list").inert = true;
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

function renderQueue() {
    $("empty").hidden = queue.length > 0;
    $("count").textContent = queue.length;
    $("track").textContent = queue[current]?.name ?? "Додайте музику до черги";
    $("position").textContent = current < 0 ? "Програвач" : "Трек " + (current + 1) + " / " + queue.length;
    $("list").replaceChildren();
    queue.forEach((file, index) => {
        const row = document.createElement("li");
        row.classList.toggle("current", index === current);
        const track = document.createElement("button");
        track.textContent = (index + 1) + ".  " + file.name;
        track.title = file.name;
        track.onclick = () => select(index, !player.paused);
        const remove = document.createElement("button");
        remove.textContent = "×";
        remove.setAttribute("aria-label", "Прибрати " + file.name);
        remove.onclick = () => {
            queue.splice(index, 1);
            if (current === index)
                return select(Math.min(index, queue.length - 1), false);
            if (index < current)
                current--;
            renderQueue();
        };
        row.append(track, remove);
        $("list").append(row);
    });
    refresh();
}

function select(index, start) {
    player.pause();
    playing = false;
    updateInputs();
    $("musicMeter").style.clipPath = "inset(0 100% 0 0)";
    if (sourceUrl)
        URL.revokeObjectURL(sourceUrl);
    current = index;
    player.removeAttribute("src");
    if (current >= 0) {
        sourceUrl = URL.createObjectURL(queue[current]);
        player.src = sourceUrl;
    }
    player.load();
    $("seek").disabled = true;
    $("seek").value = 0;
    $("elapsed").textContent = $("duration").textContent = "0:00";
    renderQueue();
    if (start && current >= 0)
        play();
}

async function play() {
    notice();
    const url = sourceUrl;
    try {
        await enableSound();
        if (ready && url === sourceUrl)
            await player.play();
    } catch (error) {
        if (ready && error.name !== "AbortError")
            notice("Не вдалося відтворити трек. Перевірте файл або оберіть інший формат.");
    }
}

function add(files) {
    if (!ready)
        return;
    const valid = Array.from(files).filter(file => /\.(mp3|ogg|wav)$/i.test(file.name));
    notice(valid.length === files.length ? "" : "Оберіть аудіофайли MP3, OGG або WAV.");
    queue.push(...valid);
    if (current < 0 && queue.length)
        select(0, false);
    else
        renderQueue();
}

player.onloadedmetadata = () => {
    if (!ready || !Number.isFinite(player.duration))
        return;
    $("duration").textContent = time(player.duration);
    $("seek").max = player.duration;
    $("seek").disabled = false;
};
player.ontimeupdate = () => {
    $("elapsed").textContent = time(player.currentTime);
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
    if (ready && current + 1 < queue.length)
        select(current + 1, true);
};
player.onerror = () => {
    if (current >= 0 && ready)
        notice("Браузер не може прочитати цей файл. Виберіть інший трек.");
};
$("seek").oninput = () => { player.currentTime = Number($("seek").value); };
$("play").onclick = () => player.paused ? play() : player.pause();
$("prev").onclick = () => select(current - 1, !player.paused);
$("next").onclick = () => select(current + 1, !player.paused);
$("add").onclick = () => $("files").click();
$("files").onchange = event => { add(event.target.files); event.target.value = ""; };
$("queue").ondragover = event => { event.preventDefault(); $("queue").classList.add("drag"); };
$("queue").ondragleave = () => $("queue").classList.remove("drag");
$("queue").ondrop = event => {
    event.preventDefault();
    $("queue").classList.remove("drag");
    add(event.dataTransfer.files);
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
