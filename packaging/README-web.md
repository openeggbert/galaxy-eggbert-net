# Galaxy Eggbert for the web

Put this folder on any web server and open its `index.html`; opening the file from the disk does not work. To try it on a computer:

```sh
python3 -m http.server 8000      # in this folder, then http://localhost:8000/
```

The browser needs WebAssembly and WebGL 2 (Chrome, Edge, Firefox, Safari 15 or newer). The first start downloads about 110 MB.
Your saved games stay in the browser's storage for the page. The network game is not here: a web page cannot use it.

`LICENSE` and `LICENSE-EXCEPTION.md` apply to Galaxy Eggbert, `THIRD_PARTY.txt` and `licenses/` to what it is built on,
`CHANGELOG.md` tells what is new.
