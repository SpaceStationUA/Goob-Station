// SPDX-License-Identifier: AGPL-3.0-or-later
"use strict";

// Store the files themselves, never temporary blob URLs. Keep the list view
// separate so opening it doesn't deserialize every saved queue.
const playlists = (() => {
    async function run(mode, action) {
        const db = await new Promise((resolve, reject) => {
            const open = indexedDB.open("pirate-fm", 1);
            open.onupgradeneeded = () => {
                open.result.createObjectStore("playlists", { keyPath: "name" });
                open.result.createObjectStore("tracks");
            };
            open.onerror = () => reject(open.error);
            open.onsuccess = () => resolve(open.result);
        });

        try {
            return await new Promise((resolve, reject) => {
                const tx = db.transaction(["playlists", "tracks"], mode);
                tx.onabort = () => reject(tx.error);
                try {
                    const request = action(tx.objectStore("playlists"), tx.objectStore("tracks"));
                    tx.oncomplete = () => resolve(request?.result);
                } catch (error) {
                    tx.abort();
                    reject(error);
                }
            });
        } finally {
            db.close();
        }
    }

    return {
        async list() {
            const rows = await run("readonly", lists => lists.getAll());
            return rows.sort((a, b) => a.name.localeCompare(b.name, "uk", { numeric: true }));
        },
        async load(name) {
            return (await run("readonly", (_, tracks) => tracks.get(name))) ?? [];
        },
        save(name, queue) {
            const snapshot = [...queue];
            return run("readwrite", (lists, tracks) => {
                tracks.put(snapshot, name);
                lists.put({ name, count: snapshot.length });
            });
        },
        remove(name) {
            return run("readwrite", (lists, tracks) => {
                tracks.delete(name);
                lists.delete(name);
            });
        },
    };
})();
