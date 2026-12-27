import { dotnet } from './_framework/dotnet.js';

const canvas = document.getElementById('canvas'), holder = document.getElementById('canvasHolder');
const { getAssemblyExports, getConfig, runMain } = await dotnet.withModuleConfig({ canvas }).create();
const program = (await getAssemblyExports(getConfig().mainAssemblyName)).GalaxyEggbert.WebFna.Program;

globalThis.startFrames = () => {
    window.theInstance = program;
    canvas.addEventListener('contextmenu', event => event.preventDefault());
    canvas.focus();
    document.addEventListener('visibilitychange', () => { if (document.hidden && window.theInstance) program.Hidden(); });
    const frame = () => {
        if (program.Frame(holder.clientWidth, holder.clientHeight)) requestAnimationFrame(frame);
        else window.theInstance = null;
    };
    requestAnimationFrame(frame);
};
addEventListener('wheel', event => event.preventDefault(), { passive: false });
await runMain();
