// SPDX-License-Identifier: AGPL-3.0-or-later
"use strict";

let toastTimer;
function toast(text) {
    $("toast").textContent = text;
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => { $("toast").textContent = ""; }, 2800);
}

function showPane(id) {
    for (const tab of document.querySelectorAll("nav button")) {
        const panel = tab.getAttribute("aria-controls");
        tab.setAttribute("aria-pressed", String(id === panel));
        $(panel).hidden = id !== panel;
    }
    if (id === "library")
        showLibrary();
    if (id === "saved")
        showPlaylists();
}

for (const tab of document.querySelectorAll("nav button"))
    tab.onclick = () => showPane(tab.getAttribute("aria-controls"));
$("browse").onclick = () => showPane("library");
for (const close of document.querySelectorAll("[data-close]"))
    close.onclick = () => close.closest("dialog").close();

function credit(text, url) {
    const link = document.createElement("a");
    link.textContent = text;
    link.href = url;
    link.target = "_blank";
    link.rel = "noreferrer";
    return link;
}

function showLibrary() {
    const term = $("search").value.trim().toLowerCase();
    const rows = [];
    for (const track of config.library) {
        if (!(track.name + " " + track.artist).toLowerCase().includes(term))
            continue;
        const row = document.createElement("li");
        const credits = document.createDocumentFragment();
        const license = "https://creativecommons.org/licenses/by/" + track.license.split("-").pop() + "/";
        credits.append(credit(track.artist, track.source), " · ", credit(track.license, license));
        const append = button("Додати до черги " + track.name, () => {
            enqueue([{ ...track, kind: "library" }]);
            toast("У черзі · " + track.name);
        }, "plus", "append");
        const label = document.createElement("span");
        label.textContent = "До черги";
        append.append(label);
        row.append(icon("note"), details(track.name, credits), append);
        rows.push(row);
    }
    $("catalog").replaceChildren(...rows);
    $("noResults").hidden = rows.length > 0;
}

$("search").oninput = showLibrary;

function openRemote(station) {
    $("remoteForm").reset();
    $("address").setCustomValidity("");
    $("remoteForm").dataset.kind = station ? "station" : "url";
    $("remoteTitle").textContent = station ? "Додати інтернет-радіо" : "Додати аудіо за посиланням";
    $("address").placeholder = station ? "https://radio.example.org/stream" : "https://example.org/track.mp3";
    $("guidance").textContent = station
        ? "Вкажіть адресу потоку MP3 або OGG із підтримкою CORS. Для переходу до наступного треку натисніть «Наступний трек»."
        : "Потрібна пряма адреса аудіофайлу з підтримкою CORS. Посилання на сторінки плеєрів не працюють.";
    $("remote").showModal();
}

function audioUrl(value) {
    try {
        const url = new URL(value);
        if (url.protocol === "https:" && !url.username && !url.password)
            return url;
    } catch {
        // Invalid URL, including when reading an old playlist.
    }
    return null;
}

$("station").onclick = () => openRemote(true);
$("url").onclick = () => openRemote(false);
$("address").oninput = () => $("address").setCustomValidity("");
$("remoteForm").onsubmit = event => {
    event.preventDefault();
    const url = audioUrl($("address").value);
    if (!url) {
        $("address").setCustomValidity("Вкажіть HTTPS-адресу без логіна й пароля.");
        $("address").reportValidity();
        return;
    }
    const kind = event.target.dataset.kind;
    let name = $("alias").value.trim();
    if (!name && kind === "url") {
        const file = url.pathname.split("/").pop();
        try {
            name = decodeURIComponent(file);
        } catch {
            name = file;
        }
    }
    enqueue([{ kind, name: name || url.hostname, url: url.href }]);
    $("remote").close();
    $("list").scrollTop = $("list").scrollHeight;
};

// Resolve library items against the current build. Saved data cannot introduce
// a new endpoint for authenticated requests.
function restore(item) {
    if (item?.kind === "library") {
        const track = config.library.find(entry => entry.url === item.url);
        return track && { ...track, kind: "library" };
    }
    if (item?.kind === "file" && item.file instanceof File)
        return { kind: "file", file: item.file, name: item.file.name };
    if ((item?.kind === "url" || item?.kind === "station") && audioUrl(item.url))
        return { kind: item.kind, url: item.url, name: item.name };
}

async function appendPlaylist(name) {
    try {
        const tracks = await playlists.load(name);
        const valid = tracks.map(restore).filter(Boolean);
        if (!ready)
            return;
        if (valid.length) {
            enqueue(valid);
            showPane("queue");
        }
        toast(valid.length ? "Додано до черги · " + valid.length : "Плейлист порожній або недоступний");
        if (valid.length !== tracks.length)
            notice("Пропущено недоступні треки · " + (tracks.length - valid.length));
    } catch {
        toast("Не вдалося відкрити плейлист у цьому браузері.");
    }
}

async function removePlaylist(name) {
    if (!await ask("Видалити плейлист «" + name + "» із цього браузера?", "Видалити"))
        return;
    try {
        await playlists.remove(name);
        await showPlaylists();
    } catch {
        toast("Не вдалося видалити плейлист.");
    }
}

async function showPlaylists() {
    try {
        const saved = await playlists.list();
        const rows = saved.map(({ name, count }) => {
            const row = document.createElement("li");
            const append = button("Додати плейлист «" + name + "» до черги", () => appendPlaylist(name), "plus", "append");
            append.append("До черги");
            const remove = button("Видалити плейлист «" + name + "»", () => removePlaylist(name), "trash", "quiet remove");
            row.append(icon("bookmark"), details(name, "Треків · " + count), append, remove);
            return row;
        });
        $("collections").replaceChildren(...rows);
        $("noSaved").hidden = saved.length > 0;
    } catch {
        toast("Браузер не надав доступу до сховища плейлистів.");
    }
}

$("save").onclick = $("saveCurrent").onclick = () => {
    $("saveError").hidden = true;
    $("saveForm").reset();
    $("playlistName").setCustomValidity("");
    $("saveDialog").showModal();
};
$("playlistName").oninput = () => $("playlistName").setCustomValidity("");
$("saveForm").onsubmit = async event => {
    event.preventDefault();
    const name = $("playlistName").value.trim();
    if (!name) {
        $("playlistName").setCustomValidity("Введіть назву плейлиста.");
        $("playlistName").reportValidity();
        return;
    }
    $("confirmSave").disabled = true;
    $("saveError").hidden = true;
    try {
        const saved = await playlists.list();
        if (!$("saveDialog").open || !ready)
            return;
        if (saved.some(p => p.name === name) && !await ask("Замінити плейлист «" + name + "» поточною чергою?", "Замінити"))
            return;
        $("saveDialog").oncancel = event => event.preventDefault();
        $("saveForm").querySelector("[data-close]").disabled = true;
        $("confirmSave").textContent = "Збереження…";
        await playlists.save(name, queue);
        $("saveDialog").close();
        toast("Плейлист збережено · " + name);
        if (!$("saved").hidden)
            await showPlaylists();
    } catch (error) {
        $("saveError").textContent = error?.name === "QuotaExceededError"
            ? "Бракує місця. Звільніть місце або скоротіть чергу."
            : "Не вдалося зберегти плейлист. Перевірте доступ до сховища браузера.";
        $("saveError").hidden = false;
    } finally {
        $("saveDialog").oncancel = null;
        $("saveForm").querySelector("[data-close]").disabled = false;
        $("confirmSave").textContent = "Зберегти";
        $("confirmSave").disabled = false;
    }
};
