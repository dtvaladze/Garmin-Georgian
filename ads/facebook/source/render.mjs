// Draws the ads from ad.html with the installed Chrome.
//   node render.mjs stills <folder>
//   node render.mjs look <folder> <seconds> [<seconds> ...]
//   node render.mjs frames <folder>          (30 pictures a second, for ffmpeg)
// Needs: npm install puppeteer-core (NODE_PATH or a node_modules folder above this file).
import { createRequire } from "node:module";
import { mkdirSync, writeFileSync } from "node:fs";
import path from "node:path";
import { pathToFileURL, fileURLToPath } from "node:url";

const require = createRequire(process.env.PUPPETEER_FROM ? pathToFileURL(process.env.PUPPETEER_FROM) : import.meta.url);
const puppeteer = require("puppeteer-core");
const here = path.dirname(fileURLToPath(import.meta.url));
const [mode, folder, ...rest] = process.argv.slice(2);
mkdirSync(folder, { recursive: true });

// One browser for each worker: tabs in the background of a shared one can stop drawing.
const browsers = [];
async function open(width, height) {
  const browser = await puppeteer.launch({
    executablePath: "C:/Program Files/Google/Chrome/Application/chrome.exe",
    headless: true,
    args: ["--allow-file-access-from-files", "--force-color-profile=srgb", "--hide-scrollbars"],
  });
  browsers.push(browser);
  const page = await browser.newPage();
  page.on("pageerror", e => { console.error(String(e)); process.exitCode = 1; });
  await page.setViewport({ width, height, deviceScaleFactor: 1 });
  await page.goto(pathToFileURL(path.join(here, "ad.html")).href);
  await page.evaluate(() => ready());
  return page;
}
try {
  if (mode === "stills") {
    for (const tall of [false, true]) {
      const [w, h] = tall ? [1440, 2560] : [1440, 1800];
      const page = await open(w, h);
      for (const name of ["deda", "mta", "api"]) {
        await page.evaluate((n, t) => still(n, t), name, tall);
        await page.screenshot({ path: path.join(folder, `${name}-${w}x${h}.png`) });
      }
      await page.close();
    }
  } else {
    const all = mode === "frames";
    const seconds = await (async () => { const p = await open(100, 100); const s = await p.evaluate(() => VIDEO.seconds); await p.close(); return s; })();
    const times = all ? Array.from({ length: Math.round(seconds * 30) }, (_, i) => i / 30) : rest.map(Number);
    let next = 0;
    await Promise.all(Array.from({ length: all ? 5 : 1 }, async () => {
      const page = await open(1080, 1920);
      while (next < times.length) {
        const i = next++;
        await page.evaluate(t => frame(t), times[i]);
        const shot = await page.screenshot({ type: "jpeg", quality: 96 });
        writeFileSync(path.join(folder, all ? `f${String(i).padStart(4, "0")}.jpg` : `t${times[i].toFixed(2)}.jpg`), shot);
      }
    }));
  }
} finally {
  await Promise.all(browsers.map(b => b.close()));
}
