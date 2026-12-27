// What the page does for the game: Shared/Page.cs calls these. Both web programs (KNI's and FNA's) use this file.

export const query = () => location.search;

const element = id => document.getElementById(id);

// ---- the start ----

function progress(part) {
    element('bar').value = part;
    element('note').textContent = `Loading... ${Math.floor(part * 100)} %`;
}

// ---- the game's files: a tar.gz, handed over file by file while it comes, so that it is never in the memory as a whole ----

const arrived = [];
let archiveState = 'coming', archiveError = null, wake = () => { };

export async function fetchArchive(address) {
    try {
        const answer = await fetch(address);
        if (!answer.ok) throw new Error(`${address}: ${answer.status} ${answer.statusText}`);
        const whole = Number(answer.headers.get('content-length'));
        let count = 0;
        const counted = answer.body.pipeThrough(new TransformStream({
            transform(chunk, next) {
                count += chunk.length;
                if (whole) progress(Math.min(1, count / whole));
                next.enqueue(chunk);
            }
        }));
        const reader = counted.pipeThrough(new DecompressionStream('gzip')).getReader();
        let chunk = new Uint8Array(0), at = 0;
        const read = async size => {
            const out = new Uint8Array(size);
            for (let have = 0; have < size;) {
                if (at === chunk.length) {
                    const { done, value } = await reader.read();
                    if (done) throw new Error(`${address} is cut short`);
                    [chunk, at] = [value, 0];
                }
                const n = Math.min(size - have, chunk.length - at);
                out.set(chunk.subarray(at, at + n), have);
                have += n;
                at += n;
            }
            return out;
        };
        const text = (header, start, length) => new TextDecoder().decode(header.subarray(start, start + length)).split('\0')[0];
        for (; ;) {
            const header = await read(512); // name at 0, size in octal at 124, the name's first part at 345
            if (!header[0]) break; // the empty one at the end
            const folder = text(header, 345, 155), size = parseInt(text(header, 124, 12), 8);
            const data = await read(size);
            await read((512 - size % 512) % 512);
            arrived.push([(folder ? folder + '/' : '') + text(header, 0, 100), data]);
            wake();
        }
        archiveState = 'done';
    } catch (error) {
        archiveError = error;
        archiveState = 'failed';
    }
    wake();
}

export async function moreFiles() {
    while (!arrived.length && archiveState === 'coming') await new Promise(done => { wake = done; });
    if (archiveState === 'failed') throw archiveError;
    return arrived.length > 0;
}

export const arrivedName = () => arrived.length ? arrived[0][0] : '';
export const takeArrived = () => arrived.shift()[1];

const single = new Map();

export function fetchFile(address) {
    if (!single.has(address)) {
        single.set(address, 'coming');
        fetch(address).then(async answer => {
            if (!answer.ok) throw new Error(`${address}: ${answer.status} ${answer.statusText}`);
            single.set(address, new Uint8Array(await answer.arrayBuffer()));
        }).catch(error => {
            console.warn(String(error));
            single.set(address, 'failed');
        });
    }
    const state = single.get(address);
    return typeof state === 'string' ? state : 'here';
}

export function takeFile(address) {
    const data = single.get(address);
    single.delete(address);
    return data;
}

/** A page may play a sound only after the player has touched it, so the game starts with a click. */
export function waitForPlayer() {
    element('bar').hidden = true;
    element('note').textContent = '';
    const play = element('play');
    play.hidden = false;
    play.focus();
    return new Promise(start => {
        const go = () => {
            element('loading').hidden = true;
            start();
        };
        if (new URLSearchParams(location.search).has('autostart')) go();
        else play.addEventListener('click', go, { once: true });
    });
}

export function failed(text) {
    console.error(text);
    element('loading').hidden = false;
    element('bar').hidden = element('play').hidden = true;
    element('note').textContent = 'The game could not start. ' + text.split('\n')[0];
}

/** The picture just drawn, the top row first; in the same frame, before the browser takes it. */
export function readPicture(width, height) {
    const gl = document.querySelector('#canvasHolder canvas').getContext('webgl2'), from = new Uint8Array(width * height * 4), to = new Uint8Array(from.length);
    gl.readPixels(0, 0, width, height, gl.RGBA, gl.UNSIGNED_BYTE, from);
    for (let y = 0, row = width * 4; y < height; ++y) to.set(from.subarray((height - 1 - y) * row, (height - y) * row), y * row);
    for (let i = 3; i < to.length; i += 4) to[i] = 255;
    return to;
}

/** After the game's goodbye; what it has saved is given a moment to reach the disk. */
export const startAgain = () => { setTimeout(() => location.reload(), 300); };

// ---- the player's files: IndexedDB, path -> bytes ----

const STORE = 'files';
let database = null;
let stored = new Map();

const finished = request => new Promise((good, bad) => {
    request.onsuccess = () => good(request.result);
    request.onerror = () => bad(request.error);
});

export async function openStore() {
    try {
        const open = indexedDB.open('galaxy-eggbert-net', 1);
        open.onupgradeneeded = () => open.result.createObjectStore(STORE);
        database = await finished(open);
        const files = database.transaction(STORE).objectStore(STORE);
        const [names, contents] = await Promise.all([finished(files.getAllKeys()), finished(files.getAll())]);
        stored = new Map(names.map((name, i) => [name, contents[i]]));
        navigator.storage?.persist?.().catch(() => { });
    } catch (error) {
        console.warn('The browser keeps no files for this page; the progress will be lost.', error);
    }
}

export const storedNames = () => [...stored.keys()];

export function storedFile(name) {
    const data = stored.get(name);
    stored.delete(name);
    return data;
}

const change = f => {
    try {
        if (database) f(database.transaction(STORE, 'readwrite').objectStore(STORE));
    } catch (error) {
        console.warn('Not saved:', error);
    }
};

// The bytes that come from the program are a view of its memory or a copy: what is kept must be a copy.
export const store = (name, data) => {
    const copy = new Uint8Array(data);
    change(files => files.put(copy, name));
};
export const unstore = name => change(files => files.delete(name));

// ---- files out and in ----

export function download(name, data) {
    const link = document.createElement('a');
    link.href = URL.createObjectURL(new Blob([new Uint8Array(data)]));
    link.download = name;
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 60000);
}

const chosen = [];

export function chooseFiles(extension) {
    const input = document.createElement('input');
    input.type = 'file';
    input.multiple = true;
    // iOS shows no file at all for an extension it does not know.
    if (!/iPad|iPhone|iPod/.test(navigator.userAgent)) input.accept = extension;
    input.addEventListener('change', async () => {
        for (const file of input.files) chosen.push([file.name, new Uint8Array(await file.arrayBuffer())]);
        chosen.push(['*', new Uint8Array(0)]);
    });
    input.click();
}

export const chosenName = () => chosen.length ? chosen[0][0] : '';
export const takeChosen = () => chosen.shift()[1];

// ---- tilting ----

const G = 9.80665;
const askFirst = typeof DeviceMotionEvent !== 'undefined' && typeof DeviceMotionEvent.requestPermission === 'function'; // iOS
let felt = null;

const listen = () => addEventListener('devicemotion', event => {
    const a = event.accelerationIncludingGravity;
    if (a && a.x !== null) felt = a;
});
if (!askFirst) listen(); // so that by the game's start it is known whether there is a sensor

export const tiltPresent = () => askFirst || felt !== null;

export function tiltStart() {
    if (!askFirst || felt) return;
    // iOS asks the player, and only right after a touch.
    addEventListener('pointerup', () => DeviceMotionEvent.requestPermission().then(answer => {
        if (answer === 'granted') listen();
    }).catch(() => { }), { once: true });
}

export function tilt(axis) {
    if (!felt) return NaN;
    // iOS gives the opposite sign to the standard's (at rest the standard's points up).
    const sign = askFirst ? -1 / G : 1 / G;
    if (axis === 2) return felt.z * sign;
    // From the device's frame to that of the screen, which is turned against it by the angle.
    const angle = (screen.orientation?.angle ?? window.orientation ?? 0) * Math.PI / 180;
    const [x, y, c, s] = [felt.x * sign, felt.y * sign, Math.cos(angle), Math.sin(angle)];
    return axis === 0 ? x * c + y * s : y * c - x * s;
}
