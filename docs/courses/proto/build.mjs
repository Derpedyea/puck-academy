// npm ci && npm run build -> ../prototype.html, one file that opens anywhere
import { build } from 'esbuild';
import fs from 'node:fs';

const r = await build({
  entryPoints: ['main.js'], bundle: true, minify: true, format: 'iife',
  write: false, target: 'es2022', legalComments: 'inline'
});
const licenses = ['MIT-three.txt', 'OFL-NotoSans.txt']
  .map(name => fs.readFileSync('../../../licenses/' + name, 'utf8'))
  .join('\n');
let s = fs.readFileSync('page.html', 'utf8');
s = s.replace('{{font}}', () => 'data:font/woff2;base64,' + fs.readFileSync('font.woff2').toString('base64'));
s = s.replace('{{js}}', () => r.outputFiles[0].text.replaceAll('</script', '<\\/script'));
s = s.replace('</body>', () => '<script type="text/plain" id="licenses">\n' + licenses + '</script></body>');
fs.writeFileSync('../prototype.html', s);
console.log((s.length / 1024 | 0) + ' KB');
