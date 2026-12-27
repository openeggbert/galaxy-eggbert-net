#!/usr/bin/env node
// Opens the web page in a Chrome without a window and tells whether the game plays: tools/try_web.mjs <page-folder> [options]
//   --query "mission=1&GALAXY_EFFECTS=0"   what follows the address
//   --seconds 60        how long it may take until the first frame
//   --play 5            how long to watch it then; the frames in a second are counted
//   --keys ArrowRight,Space   keys held down one after the other, a second each, while it is watched
//   --tap 60,600;60,600 touches there with a finger after that time, one after the other, two seconds between them
//   --resize 900x700    makes the window another size before the picture; the game's picture must become as large
//   --picture out.png   a picture of the page at the end
//   --twice             loads the page once more at the end and lists the player's files that the browser has kept
// The exit code is 0 when frames were drawn and nothing failed. CHROME names the browser. It draws without the graphics card;
// CHROME_GPU="--use-angle=gl-egl" uses the card.
import { spawn, spawnSync } from 'node:child_process';
import { createReadStream, existsSync, mkdtempSync, statSync, writeFileSync } from 'node:fs';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { extname, join, normalize } from 'node:path';

// Node 20 has WebSocket behind an option only.
if (typeof WebSocket === 'undefined' && !process.execArgv.includes('--experimental-websocket'))
    process.exit(spawnSync(process.execPath, ['--experimental-websocket', ...process.argv.slice(1)], { stdio: 'inherit' }).status ?? 1);

const args = process.argv.slice(2);
const folder = args.shift();
const option = (name, otherwise) => args.includes(name) ? args[args.indexOf(name) + 1] : otherwise;
const kinds = { '.html': 'text/html', '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css', '.wasm': 'application/wasm', '.json': 'application/json', '.png': 'image/png', '.ogg': 'audio/ogg' };
const server = createServer((request, answer) => {
    let path = normalize(decodeURIComponent(new URL(request.url, 'http://x').pathname));
    if (path.endsWith('/')) path += 'index.html';
    const file = join(folder, path);
    if (!existsSync(file) || !statSync(file).isFile()) {
        console.log(`[404] ${path}`);
        answer.writeHead(404).end();
        return;
    }
    answer.writeHead(200, { 'content-type': kinds[extname(file)] ?? 'application/octet-stream', 'content-length': statSync(file).size });
    createReadStream(file).pipe(answer);
});
await new Promise(ready => server.listen(0, '127.0.0.1', ready));
const address = `http://127.0.0.1:${server.address().port}/?autostart&${option('--query', '')}`;

const profile = mkdtempSync(join(process.env.RUNNER_TEMP ?? tmpdir(), 'galaxy-chrome-'));
const chrome = spawn(process.env.CHROME ?? 'google-chrome', ['--headless=new', '--no-first-run', '--no-default-browser-check', '--mute-audio', '--no-sandbox',
    ...(process.env.CHROME_GPU ?? '--use-angle=swiftshader --enable-unsafe-swiftshader').split(' '), '--ignore-gpu-blocklist', '--autoplay-policy=no-user-gesture-required', '--window-size=1280,800',
    `--user-data-dir=${profile}`, '--remote-debugging-port=0', 'about:blank'], {
    stdio: ['ignore', 'ignore', 'pipe'], env: { ...process.env, DISPLAY: undefined, WAYLAND_DISPLAY: undefined } // a dead display takes WebGL away
});
process.on('exit', () => chrome.kill()); // also after an error
const browser = await new Promise((good, bad) => {
    let text = '';
    chrome.stderr.on('data', data => {
        text += data;
        const found = /DevTools listening on ws:\/\/([^/]+)\//.exec(text);
        if (found) good(found[1]);
    });
    chrome.on('exit', () => bad(new Error('Chrome did not start: ' + text)));
});
const page = (await (await fetch(`http://${browser}/json/list`)).json()).find(target => target.type === 'page');
const socket = new WebSocket(page.webSocketDebuggerUrl);
await new Promise(open => socket.addEventListener('open', open));
let number = 0, failed = false;
const waiting = new Map();
const send = (method, params = {}) => new Promise(done => {
    waiting.set(++number, done);
    socket.send(JSON.stringify({ id: number, method, params }));
});
socket.addEventListener('message', ({ data }) => {
    const message = JSON.parse(data);
    if (message.id) {
        waiting.get(message.id)?.(message.result ?? message);
        waiting.delete(message.id);
    } else if (message.method === 'Runtime.consoleAPICalled') {
        const text = message.params.args.map(a => a.value ?? a.description ?? '').join(' ');
        console.log(`[${message.params.type}] ${text.slice(0, 1500)}`);
        if (message.params.type === 'error' || /the shader \w+ failed/.test(text)) failed = true;
    } else if (message.method === 'Runtime.exceptionThrown') {
        const { text, exception } = message.params.exceptionDetails;
        console.log(`[exception] ${text} ${exception?.description ?? ''}`.slice(0, 1500));
        failed = true;
    }
});
const evaluate = async expression => (await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true })).result?.value;
const sleep = seconds => new Promise(done => setTimeout(done, seconds * 1000));

// The frames are counted by what the page asks the browser for.
await send('Page.enable');
await send('Runtime.enable');
if (option('--tap')) await send('Emulation.setTouchEmulationEnabled', { enabled: true });
await send('Page.addScriptToEvaluateOnNewDocument', {
    source: 'window.framesDrawn = 0; const ask = requestAnimationFrame; window.requestAnimationFrame = f => ask(t => { f(t); if (window.theInstance) ++window.framesDrawn; });'
});
const began = Date.now();
await send('Page.navigate', { url: address });
while (!(await evaluate('window.framesDrawn > 2')) && !failed && (Date.now() - began) / 1000 < Number(option('--seconds', 60))) await sleep(0.5);
const first = await evaluate('window.framesDrawn');
console.log(first > 2 ? `playing after ${((Date.now() - began) / 1000).toFixed(1)} s` : 'no frame was drawn');
const watch = Date.now();
if (first > 2) {
    const keys = option('--keys', '').split(',').filter(Boolean);
    for (const key of keys) {
        const code = { Space: ' ' }[key] ?? key, virtual = { ArrowLeft: 37, ArrowUp: 38, ArrowRight: 39, ArrowDown: 40, Space: 32, Enter: 13, Escape: 27 }[key] ?? key.charCodeAt(0);
        const event = { key: code, code: key, windowsVirtualKeyCode: virtual, nativeVirtualKeyCode: virtual };
        await send('Input.dispatchKeyEvent', { type: 'rawKeyDown', ...event });
        await sleep(1);
        await send('Input.dispatchKeyEvent', { type: 'keyUp', ...event });
    }
    await sleep(Math.max(0, Number(option('--play', 5)) - keys.length));
    for (const place of option('--tap', '').split(';').filter(Boolean)) {
        const [x, y] = place.split(',').map(Number);
        await send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x, y }] });
        await sleep(0.2);
        await send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
        await sleep(2);
    }
    const drawn = await evaluate('window.framesDrawn') - first;
    console.log(`${(drawn / ((Date.now() - watch) / 1000)).toFixed(1)} frames a second`);
    if (drawn <= 0) failed = true;
}
if (option('--resize')) {
    const [width, height] = option('--resize').split('x').map(Number);
    await send('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile: false });
    await sleep(3);
    const size = await evaluate(`(c => c.width + 'x' + c.height)(document.querySelector('#canvasHolder canvas'))`);
    console.log(`the picture is ${size} in a window of ${width}x${height}`);
    if (size !== `${width}x${height}`) failed = true;
}
const picture = option('--picture');
if (picture) writeFileSync(picture, Buffer.from((await send('Page.captureScreenshot', { format: 'png' })).data, 'base64'));
if (args.includes('--twice')) {
    await send('Page.navigate', { url: 'about:blank' });
    await send('Page.navigate', { url: address });
    await sleep(1);
    console.log('kept:', await evaluate(`new Promise(done => { const open = indexedDB.open('galaxy-eggbert-net'); open.onsuccess = () => {
        const names = open.result.transaction('files').objectStore('files').getAllKeys(); names.onsuccess = () => done(names.result.join(' ')); }; })`));
}
socket.close();
chrome.kill();
server.close();
process.exitCode = first > 2 && !failed ? 0 : 1;
