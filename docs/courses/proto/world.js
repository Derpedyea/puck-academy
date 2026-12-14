// Rink, course objects, geometry rules. No UI.
import * as T from 'three';
import { KINDS, mat, net, COL } from './pieces.js';
export const HX = 45.75, HZ = 22.5, R = 11.5, GOAL = 40.235;
const rr = (hx, hz, r, S = T.Shape) => { const s = new S(); s.moveTo(-hx + r, -hz); s.lineTo(hx - r, -hz); s.absarc(hx - r, -hz + r, r, -Math.PI / 2, 0); s.lineTo(hx, hz - r); s.absarc(hx - r, hz - r, r, 0, Math.PI / 2); s.lineTo(-hx + r, hz); s.absarc(-hx + r, hz - r, r, Math.PI / 2, Math.PI); s.lineTo(-hx, -hz + r); s.absarc(-hx + r, -hz + r, r, Math.PI, Math.PI * 1.5); return s };
function ice() { // markings measured from the real rink seen from above
  const W = 4096, k = W / 94, c = document.createElement('canvas'); c.width = W; c.height = Math.round(48 * k); const g = c.getContext('2d'); g.fillStyle = '#eaf2fa'; g.fillRect(0, 0, W, c.height); g.translate(W / 2, c.height / 2); g.scale(k, k);
  const red = '#b9525b', blue = '#5566a8', line = (x, w, col) => { g.fillStyle = col; g.fillRect(x - w / 2, -24, w, 48) }, ring = (x, z, r, col) => { g.strokeStyle = col; g.lineWidth = .16; g.beginPath(); g.arc(x, z, r, 0, 7); g.stroke() }, dot = (x, z, r, col) => { g.fillStyle = col; g.beginPath(); g.arc(x, z, r, 0, 7); g.fill() };
  for (const s of [-1, 1]) { g.fillStyle = '#86b4d6'; g.beginPath(); g.arc(s * GOAL, 0, 2.56, s > 0 ? Math.PI / 2 : -Math.PI / 2, s > 0 ? Math.PI * 1.5 : Math.PI / 2); g.fill(); g.strokeStyle = red; g.lineWidth = .14; g.stroke(); line(s * GOAL, .16, red); line(s * 13.4, .36, blue);
    for (const t of [-1, 1]) { ring(s * 30, t * 10.1, 6.75, red); dot(s * 30, t * 10.1, .36, red); dot(s * 11.1, t * 10.1, .36, red) } }
  line(0, .36, red); ring(0, 0, 6.65, blue); dot(0, 0, .75, '#eaf2fa'); dot(0, 0, .36, blue);
  const t = new T.CanvasTexture(c); t.colorSpace = T.SRGBColorSpace; t.anisotropy = 8; return t;
}
export function rink() {
  const g = new T.Group(), flat = (s, y, m, d = 0) => { const q = d ? new T.ExtrudeGeometry(s, { depth: d, bevelEnabled: false, curveSegments: 14 }) : new T.ShapeGeometry(s, 24); q.rotateX(-Math.PI / 2); const o = new T.Mesh(q, m); o.position.y = y; o.receiveShadow = true; g.add(o); return o };
  const f = flat(rr(HX, HZ, R), 0, new T.MeshLambertMaterial({ map: ice() })), p = f.geometry.attributes.position, uv = f.geometry.attributes.uv; for (let i = 0; i < p.count; i++)uv.setXY(i, p.getX(i) / 94 + .5, .5 - p.getZ(i) / 48);
  const ring = (a, b) => { const s = rr(HX + b, HZ + b, R + b); s.holes.push(rr(HX + a, HZ + a, R + a, T.Path)); return s };
  flat(ring(0, .35), -.2, mat(COL.deck), 1.35).castShadow = true; flat(ring(-.04, .37), -.2, mat(COL.kick), .42); flat(ring(-.04, .4), 1.12, mat(COL.steel), .1);
  flat(rr(HX + 3, HZ + 3, R + 3), -2.6, mat(0x59656f), 2.5);
  for (const s of [-1, 1]) { const n = net(s > 0 ? 0xc8322b : 0x2b50b4); n.position.x = s * GOAL; n.rotation.y = s > 0 ? 0 : Math.PI; g.add(n) } return g;
}
/* ---- geometry rules ---- */
const rad = d => d * Math.PI / 180;
export const toLocal = (it, x, z) => { const a = rad(it.r), dx = x - it.x, dz = z - it.z; return [dx * Math.cos(a) + dz * Math.sin(a), -dx * Math.sin(a) + dz * Math.cos(a)] };
export const toWorld = (it, lx, lz) => { const a = rad(it.r); return [it.x + lx * Math.cos(a) - lz * Math.sin(a), it.z + lx * Math.sin(a) + lz * Math.cos(a)] };
export const top = (it, x, z) => { const k = KINDS[it.k]; if (!k.top) return null; const [lx, lz] = toLocal(it, x, z), [l, w] = k.foot; return Math.abs(lx) <= l / 2 + .001 && Math.abs(lz) <= w / 2 + .001 ? it.y + k.top(Math.min(l, Math.max(0, lx + l / 2))) : null };
export function surface(items, x, z, max = 99, skip) { let y = 0; for (const it of items) { if (skip && skip.includes(it)) continue; const t = top(it, x, z); if (t != null && t <= max && t > y) y = t } return y }
export const corners = it => { const [l, w] = KINDS[it.k].foot; return [[-1, -1], [1, -1], [1, 1], [-1, 1]].map(c => toWorld(it, c[0] * l / 2 * .98, c[1] * w / 2 * .98)) };
export const inside = (x, z) => { const ax = Math.abs(x), az = Math.abs(z); if (ax > HX || az > HZ) return false; const dx = ax - (HX - R), dz = az - (HZ - R); return dx < 0 || dz < 0 || Math.hypot(dx, dz) <= R };
export const fits = it => corners(it).every(c => inside(...c));
export function riders(items, it) { const out = []; const go = b => { const k = KINDS[b.k]; if (!k.top) return; for (const o of items) { if (o === b || out.includes(o) || o === it) continue; const t = top(b, o.x, o.z); if (t != null && o.y > b.y + .01 && Math.abs(o.y - t) < .06) { out.push(o); go(o) } } }; go(it); return out }
export const steps = items => items.filter(i => KINDS[i.k].step);
/* ---- the line through start, gates, loops and finish ---- */
export function route(items) {
  const s = items.find(i => i.k == 'start'), e = items.find(i => KINDS[i.k].one == 'end'); if (!s) return null; const pts = [[s.x, s.z, s.y]]; let a = rad(s.r); pts.push([s.x + Math.cos(a) * 2, s.z + Math.sin(a) * 2, s.y]);
  const through = (it, d) => { let nx = Math.cos(rad(it.r)), nz = Math.sin(rad(it.r)), l = pts[pts.length - 1]; if ((it.x - l[0]) * nx + (it.z - l[1]) * nz < 0) { nx = -nx; nz = -nz } pts.push([it.x - nx * d, it.z - nz * d, it.y], [it.x, it.z, it.y], [it.x + nx * d, it.z + nz * d, it.y]) };
  for (const it of steps(items)) { const k = KINDS[it.k]; if (k.loop) { const l = pts[pts.length - 1], d = -k.loop; let a0 = Math.atan2(l[1] - it.z, l[0] - it.x) + d * .75; for (let i = 0; i <= 12; i++) { const q = a0 + d * i / 12 * 5.6; pts.push([it.x + 2.1 * Math.cos(q), it.z + 2.1 * Math.sin(q), it.y]) } } else through(it, 1) }
  if (e) { if (e.k == 'goal') { const s = Math.sign(e.x); pts.push([e.x - s * 3, e.z, 0], [e.x - s * .9, e.z, 0]) } else through(e, 1) }
  const c = new T.CatmullRomCurve3(pts.map(p => new T.Vector3(p[0], 0, p[1])), false, 'centripetal'); c.arcLengthDivisions = pts.length * 12; const L = c.getLength(), n = Math.ceil(L / .2), out = [];
  let y = s.y, vy = 0; const dt = .2 / 7.5; // 7.5 m/s is the game's forward top speed
  for (let i = 0; i <= n; i++) { const p = c.getPointAt(i / n), g = surface(items, p.x, p.z, y + .35); if (y > g + .12 || vy > .5 && y > g) { vy -= 9.81 * dt; y = Math.max(g, y + vy * dt); if (y == g) vy = 0 } else { vy = Math.max(0, (g - y) / dt) > 12 ? 0 : (g - y) / dt; y = g } out.push([p.x, y, p.z]) }
  for (const h of items) if (KINDS[h.k].hop) for (const p of out) { const [x, z] = toLocal(h, p[0], p[2]); if (Math.abs(x) < 2 && Math.abs(z) < KINDS[h.k].foot[1] / 2 + .3 && Math.abs(p[1] - h.y) < .3) p[1] += 1.3 * (1 - x * x / 4) }
  return { pts: out, len: L, done: !!e };
}
export const why = items => !items.some(i => i.k == 'start') ? 'Place a start' : !items.some(i => KINDS[i.k].one == 'end') ? 'Place a finish' : '';
/* ---- building the scene objects ---- */
const tpl = {}; export const template = k => tpl[k] ??= KINDS[k].mk();
export function numberTag(n, on) { const c = document.createElement('canvas'); c.width = c.height = 64; const g = c.getContext('2d'); g.fillStyle = on ? '#fff' : '#323232'; g.fillRect(4, 4, 56, 56); g.fillStyle = on ? '#323232' : '#fff'; g.font = '700 46px Puck,sans-serif'; g.textAlign = 'center'; g.textBaseline = 'middle'; g.fillText(n, 32, 35); const t = new T.CanvasTexture(c); t.colorSpace = T.SRGBColorSpace; const s = new T.Sprite(new T.SpriteMaterial({ map: t, depthTest: false })); s.scale.set(1.25, 1.25, 1); s.renderOrder = 5; return s }
export function build(it, items) {
  const g = new T.Group(); g.add(template(it.k).clone()); g.position.set(it.x, it.y, it.z); g.rotation.y = -rad(it.r); g.userData.it = it;
  if (KINDS[it.k].build && it.y > 0) { // legs wherever nothing holds a raised piece up
    const [l, w] = KINDS[it.k].foot; for (const a of [-1, 1]) for (const b of [-1, 1]) { const lx = a * (l / 2 - .25), lz = b * (w / 2 - .25), [x, z] = toWorld(it, lx, lz), y = surface(items, x, z, it.y + .02, [it]); const h = it.y - y; if (h > .1) { const m = new T.Mesh(new T.BoxGeometry(.2, h, .2), mat(COL.steel)); m.position.set(lx, -h / 2, lz); m.castShadow = true; g.add(m) } }
  }
  return g;
}
export function outline(it, c = 0xffffff) { // glowing frame round the footprint
  const [l, w] = KINDS[it.k].foot, a = l / 2 + .25, b = w / 2 + .25, s = rr(a, b, .3); s.holes.push(rr(a - .2, b - .2, .2, T.Path)); const q = new T.ShapeGeometry(s, 5); q.rotateX(-Math.PI / 2);
  const m = new T.Mesh(q, new T.MeshBasicMaterial({ color: c, side: T.DoubleSide, depthTest: false, transparent: true })), h = new T.Mesh(new T.ShapeGeometry(rr(a, b, .3), 5).rotateX(-Math.PI / 2), new T.MeshBasicMaterial({ color: c, transparent: true, opacity: .25, side: T.DoubleSide, depthWrite: false })); m.renderOrder = 4; const g = new T.Group(); g.add(h, m); g.position.set(it.x, it.y + .07, it.z); g.rotation.y = -rad(it.r); return g;
}
export function dashes(r) { const n = Math.floor(r.pts.length / 6), m = new T.InstancedMesh(new T.BoxGeometry(.7, .02, .17), new T.MeshBasicMaterial({ color: 0x2b4a73, transparent: true, opacity: .75 }), n), o = new T.Object3D(); for (let i = 0; i < n; i++) { const a = r.pts[i * 6], b = r.pts[Math.min(r.pts.length - 1, i * 6 + 3)]; o.position.set((a[0] + b[0]) / 2, (a[1] + b[1]) / 2 + .05, (a[2] + b[2]) / 2); o.lookAt(b[0], b[1] + .05, b[2]); o.rotateY(Math.PI / 2); o.updateMatrix(); m.setMatrixAt(i, o.matrix) } return m }
export function course(items, o = {}) {
  const g = new T.Group(); let n = 0; for (const it of items) { const b = build(it, items); if (KINDS[it.k].step) { n++; if (!o.bare) { const t = numberTag(n, it === o.pick); t.position.y = KINDS[it.k].loop ? 1.5 : 2.75; b.add(t) } } g.add(b) }
  const r = route(items); if (r) g.add(dashes(r)); return g;
}
export function lights(scene, size) { scene.add(new T.HemisphereLight(0xffffff, 0x93a9c4, 1.75)); const d = new T.DirectionalLight(0xfffaf2, 2.0); d.position.set(-34, 46, -26); d.castShadow = true; d.shadow.mapSize.set(size, size); Object.assign(d.shadow.camera, { left: -52, right: 52, top: 40, bottom: -40, near: 1, far: 140 }); d.shadow.bias = -.0006; d.shadow.normalBias = .05; scene.add(d) }
