// Build a standalone offline preview. No dependencies or network access.
const fs = require('node:fs');
const path = require('node:path');
const read = file => fs.readFileSync(path.join(__dirname, file), 'utf8');
const logo = fs.readFileSync(path.join(__dirname, '../../assets/branding/wingman-48.png')).toString('base64');
const html = read('index.html')
    .replace('../../assets/branding/wingman-48.png', 'data:image/png;base64,' + logo)
    .replace('<link rel="stylesheet" href="style.css">', () => '<style>\n'+read('style.css')+'\n</style>')
    .replace(/<script src="([\w-]+\.js)"><\/script>/g, (_, file) => '<script>\n'+read(file)+'\n</script>');
const output = path.join(__dirname, '../../artifacts/WingMan-layout-preview.html');
fs.mkdirSync(path.dirname(output), { recursive:true });
fs.writeFileSync(output, html);
console.log(output);
