// Optional asset refresh with Node and sharp. The build uses the checked-in PNG.
// Keep the two-pixel gutters and the order of tiles in sync with ChatButton.StarUv.
const sharp = require("sharp");
const path = require("node:path");
const sizes = [10, 12, 14, 16, 18, 20, 22, 24, 26, 28, 30, 32, 35, 36, 40, 44, 48, 50, 56, 60, 70, 80, 100];

async function render() {
    const original = sharp(path.join(__dirname, "icon.png"));
    const layers = [];
    let x = 1;
    for (const size of sizes) {
        const input = await original.clone().resize(size, size).png().toBuffer();
        layers.push({ input, left: x, top: 1 });
        x += size + 2;
    }
    if (x > 1024) throw Error("Star icons exceed the image width");
    await sharp({ create: { width: 1024, height: 102, channels: 4, background: "#00000000" } })
        .composite(layers).png({ compressionLevel: 9 }).toFile(path.join(__dirname, "button.png"));
}
render().catch(error => { console.error(error); process.exitCode = 1; });
