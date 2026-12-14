// Every piece the builder offers. Metres. A piece faces +x (the way you skate), +z is the skater's right, y is up.
import * as T from 'three';
import { RoundedBoxGeometry } from 'three/addons/geometries/RoundedBoxGeometry.js';
export const COL = { green: 0x4df273, cone: 0xf2331f, blue: 0x5a96ff, steel: 0x3f7fd0, deck: 0xf4f8fc, kick: 0xe8bf2e, dark: 0x262b31, mark: 0xffffff, top: 0xf9b233 };
const mats = {};
export const mat = (c, o = {}) => mats[c + JSON.stringify(o)] ??= new T.MeshLambertMaterial({ color: c, flatShading: true, ...o });
const mesh = (g, m, x = 0, y = 0, z = 0, shadow = true) => { const o = new T.Mesh(g, typeof m == 'number' ? mat(m) : m); o.position.set(x, y, z); o.castShadow = shadow; o.receiveShadow = true; return o };
const group = (...a) => { const g = new T.Group(); g.add(...a); return g };
const box = (l, h, w, c, x = 0, y = h / 2, z = 0, r = .06) => mesh(new RoundedBoxGeometry(l, h, w, 2, Math.min(r, l / 2.1, h / 2.1, w / 2.1)), c, x, y, z);
const cyl = (r1, r2, h, c, x = 0, y = h / 2, z = 0, n = 20) => mesh(new T.CylinderGeometry(r1, r2, h, n), c, x, y, z);

/* ---- route ---- */
const fade = (() => { const c = document.createElement('canvas'); c.width = 4; c.height = 64; const g = c.getContext('2d'), k = g.createLinearGradient(0, 0, 0, 64); k.addColorStop(0, 'rgba(255,255,255,.28)'); k.addColorStop(1, 'rgba(255,255,255,.8)'); g.fillStyle = k; g.fillRect(0, 0, 4, 64); return new T.CanvasTexture(c) })();
const curtain = new T.MeshBasicMaterial({ color: COL.green, map: fade, transparent: true, side: T.DoubleSide, depthWrite: false });
const solidGreen = new T.MeshBasicMaterial({ color: 0x2bc653 });
function gate(w) {
  const p = mesh(new T.PlaneGeometry(w, 1.9), curtain, 0, .97, 0, false); p.rotation.y = Math.PI / 2; p.receiveShadow = false; p.renderOrder = 2;
  return group(p, box(.14, 2.05, .14, 0x23a846, 0, 1.02, -w / 2), box(.14, 2.05, .14, 0x23a846, 0, 1.02, w / 2), mesh(new T.BoxGeometry(.16, .02, w), solidGreen, 0, .03, 0, false));
}
export function skater(c, stick = true) {
  const g = group(box(.34, .12, .13, 0x1d1f22, .02, .06, -.17), box(.34, .12, .13, 0x1d1f22, .02, .06, .17), box(.24, .62, .22, 0x2b3038, 0, .42, -.17), box(.24, .62, .22, 0x2b3038, 0, .42, .17),
    box(.4, .28, .62, 0x2b3038, 0, .78, 0, .1), box(.42, .62, .74, c, 0, 1.18, 0, .14), box(.2, .5, .2, c, .16, 1.16, -.44), box(.2, .5, .2, c, .16, 1.16, .44),
    mesh(new T.SphereGeometry(.19, 14, 10), 0xe3b28d, .03, 1.64, 0), mesh(new T.SphereGeometry(.225, 14, 8, 0, 7, 0, 1.75), c, 0, 1.67, 0));
  g.children[6].rotation.z = g.children[7].rotation.z = .7;
  if (stick) { const s = box(1.5, .05, .04, 0x1d1f22, .88, .58, .32, .02); s.rotation.z = -.72; g.add(s, box(.1, .1, .34, 0x1d1f22, 1.42, .06, .22, .02)) }
  return g;
}
function arrow(c, s = 1) { const h = new T.Shape([[0, -.28], [1.1, -.28], [1.1, -.75], [2.1, 0], [1.1, .75], [1.1, .28], [0, .28]].map(p => new T.Vector2(p[0] * s, p[1] * s))); const m = mesh(new T.ShapeGeometry(h), new T.MeshBasicMaterial({ color: c, side: T.DoubleSide }), 0, .05, 0, false); m.rotation.x = -Math.PI / 2; return m }
function start() { const r = mesh(new T.RingGeometry(.8, 1.05, 40), new T.MeshBasicMaterial({ color: COL.blue }), 0, .04, 0, false); r.rotation.x = -Math.PI / 2; const a = arrow(COL.blue); a.position.x = 1.2; return group(r, a, skater(COL.blue)) }
export const cone = () => group(box(.62, .07, .62, COL.dark, 0, .035, 0, .03), cyl(.09, .23, .62, COL.cone, 0, .38, 0, 18));
function loop(dir) { // dir 1 = left (counter-clockwise seen from above, +z is right)
  const g = group(cone()), m = new T.MeshBasicMaterial({ color: 0x2bc653, side: T.DoubleSide }), a = new T.RingGeometry(1.75, 2.02, 48, 1, .35, Math.PI * 2 - .7);
  const r = mesh(a, m, 0, .045, 0, false); r.rotation.x = -Math.PI / 2; r.rotation.z = Math.PI; g.add(r);
  const fill = mesh(new T.CircleGeometry(1.75, 40), new T.MeshBasicMaterial({ color: COL.green, transparent: true, opacity: .2, depthWrite: false }), 0, .035, 0, false); fill.rotation.x = -Math.PI / 2; g.add(fill);
  const an = Math.PI - .35 * dir, tip = new T.Shape([[-.5, 0], [.5, 0], [0, .8]].map(p => new T.Vector2(...p))), t = mesh(new T.ShapeGeometry(tip), m, 1.885 * Math.cos(an), .05, -1.885 * Math.sin(an), false);
  t.rotation.set(-Math.PI / 2, 0, an + (dir > 0 ? 0 : Math.PI)); g.add(t); return g;
}
const check = (() => { const c = document.createElement('canvas'); c.width = 128; c.height = 32; const g = c.getContext('2d'); g.fillStyle = '#fff'; g.fillRect(0, 0, 128, 32); g.fillStyle = '#23282e'; for (let x = 0; x < 8; x++)for (let y = 0; y < 2; y++)if ((x + y) % 2) g.fillRect(x * 16, y * 16, 16, 16); const t = new T.CanvasTexture(c); t.colorSpace = T.SRGBColorSpace; return t })();
function finish(w) { const m = new T.MeshBasicMaterial({ map: check, side: T.DoubleSide }); const f = mesh(new T.PlaneGeometry(w, w / 4 * .8), m, 0, .04, 0, false); f.rotation.set(-Math.PI / 2, 0, Math.PI / 2); const b = mesh(new T.PlaneGeometry(w, .7), m, 0, 2.15, 0); b.rotation.y = Math.PI / 2; return group(f, b, box(.14, 2.5, .14, COL.dark, 0, 1.25, -w / 2), box(.14, 2.5, .14, COL.dark, 0, 1.25, w / 2)) }
export function net(c) { // opening at x=0, depth to +x
  const W = 1.82, H = 1.75, D = 1.5, g = new T.Group(), tube = (a, b, r = .06) => { const A = new T.Vector3(...a), B = new T.Vector3(...b), m = mesh(new T.CylinderGeometry(r, r, A.distanceTo(B), 10), c); m.position.copy(A).lerp(B, .5); m.quaternion.setFromUnitVectors(new T.Vector3(0, 1, 0), B.sub(A).normalize()); g.add(m) };
  tube([0, 0, -W], [0, H, -W], .08); tube([0, 0, W], [0, H, W], .08); tube([0, H, -W], [0, H, W], .08);
  for (const s of [-1, 1]) { tube([0, .05, s * W], [D, .05, s * W * .92]); tube([0, H, s * W], [D * .5, H, s * W * .95]); tube([D * .5, H, s * W * .95], [D, .05, s * W * .92]) } tube([D, .05, -W * .92], [D, .05, W * .92]); tube([D * .5, H, -W * .95], [D * .5, H, W * .95]);
  const p = [], L = (a, b) => p.push(...a, ...b), n = 16;
  for (let i = 0; i <= n; i++) { const z = (i / n * 2 - 1) * W * .94; L([D * .5, H, z], [D, .05, z]); L([0, H, z], [D * .5, H, z]) }
  for (let i = 0; i <= 8; i++) { const t = i / 8, x = D * (.5 + t * .5), y = H + (.05 - H) * t; L([x, y, -W * .94], [x, y, W * .94]); for (const s of [-1, 1]) { L([0, y, s * W], [x, y, s * W * .94]); if (i < 8) L([D * t * .5 + .001, H, s * W * .97], [D * t, .05, s * W * .94]) } }
  const q = new T.BufferGeometry(); q.setAttribute('position', new T.Float32BufferAttribute(p, 3)); g.add(new T.LineSegments(q, new T.LineBasicMaterial({ color: 0xffffff, transparent: true, opacity: .75 }))); return g;
}
function goalMark() { const p = mesh(new T.PlaneGeometry(3.5, 1.7), curtain, 0, .85, 0, false); p.rotation.y = Math.PI / 2; p.renderOrder = 2; return group(p) }

/* ---- ramps and platforms: amber means you can skate on it ---- */
const strip = (pts, t) => { const s = new T.Shape(); pts.forEach((p, i) => s[i ? 'lineTo' : 'moveTo'](p[0], p[1])); for (let i = pts.length - 1; i >= 0; i--)s.lineTo(pts[i][0], pts[i][1] - t); return s };
const ext = (shape, w, c) => { const g = new T.ExtrudeGeometry(shape, { depth: w, bevelEnabled: false }); g.translate(0, 0, -w / 2); return mesh(g, c) };
function chevron(x, y, pitch, s = 1, c = COL.mark) { const h = new T.Shape([[-.35, -.8], [.05, -.8], [.5, 0], [.05, .8], [-.35, .8], [.1, 0]].map(p => new T.Vector2(p[0] * s, p[1] * s))), m = mesh(new T.ShapeGeometry(h), new T.MeshBasicMaterial({ color: c, side: T.DoubleSide, polygonOffset: true, polygonOffsetFactor: -2 }), 0, 0, 0, false), g = group(m); m.rotation.x = -Math.PI / 2; g.rotation.z = pitch; g.position.set(x, y + .015, 0); return g }
function ramp(len, w, H, curve) {
  const f = x => H * (curve ? Math.pow(x / len, 1.8) : x / len), n = curve ? 10 : 1, top = []; for (let i = 0; i <= n; i++)top.push([i / n * len - len / 2, f(i / n * len)]);
  const body = new T.Shape(); body.moveTo(-len / 2, 0); top.forEach(p => body.lineTo(p[0], Math.max(0, p[1] - .05))); body.lineTo(len / 2, 0);
  const g = group(ext(body, w - .16, COL.steel), ext(strip(top, .1), w, COL.top)), k = Math.max(1, Math.round(len / 3));
  for (let i = 0; i < k; i++) { const x = (i + .5) / k * len, d = .1; chevron && g.add(chevron(x - len / 2, f(x), Math.atan((f(x + d) - f(x - d)) / d / 2))) } return g;
}
const platform = (l, w, H) => group(box(l - .16, H - .1, w - .16, COL.steel, 0, (H - .1) / 2), box(l, .12, w, COL.top, 0, H - .06, 0, .03), box(l - .1, .14, w - .1, COL.deck, 0, .07, 0, .03));
function bridge(l, w, H) { const g = group(box(l, .16, w, COL.top, 0, H - .08, 0, .03), box(l, .2, .14, COL.steel, 0, H - .22, -w / 2 + .2), box(l, .2, .14, COL.steel, 0, H - .22, w / 2 - .2)); for (const x of [-1, 1]) for (const z of [-1, 1]) g.add(box(.22, H - .16, .22, COL.steel, x * (l / 2 - .2), (H - .16) / 2, z * (w / 2 - .2)), box(.4, .1, .4, COL.deck, x * (l / 2 - .2), .05, z * (w / 2 - .2))); return g }

/* ---- walls: cut from the same cloth as the rink boards ---- */
const wall = (l, H) => group(box(.22, H, l, COL.deck, 0, H / 2, 0, .04), box(.26, .18, l + .02, COL.kick, 0, .09, 0, .03), box(.28, .1, l + .04, COL.steel, 0, H, 0, .03));
function curved(R, H) { // quarter circle, centre at the footprint's corner
  const arc = (r1, r2, y, h, c) => { const s = new T.Shape(); s.absarc(0, 0, r2, 0, Math.PI / 2); s.absarc(0, 0, r1, Math.PI / 2, 0, true); const g = new T.ExtrudeGeometry(s, { depth: h, bevelEnabled: false, curveSegments: 20 }); g.rotateX(-Math.PI / 2); return mesh(g, c, -R / 2, y, R / 2) };
  return group(arc(R - .22, R, 0, H, COL.deck), arc(R - .24, R + .02, 0, .18, COL.kick), arc(R - .25, R + .03, H - .05, .1, COL.steel));
}
const slot = (l, H) => group(box(.22, H - .3, l, COL.deck, 0, .3 + (H - .3) / 2, 0, .04), box(.28, .1, l + .04, COL.steel, 0, H, 0, .03), box(.26, .12, l + .02, COL.cone, 0, .36, 0, .03), box(.5, .34, .16, COL.dark, 0, .17, -l / 2 + .08), box(.5, .34, .16, COL.dark, 0, .17, l / 2 - .08));

const row = (k, n, d, f = () => 0) => Array.from({ length: n }, (_, i) => ({ k, x: (i - (n - 1) / 2) * d, z: f(i), r: 0 }));
// foot = footprint [along, across]; top(x) = skating height inside the footprint; step = counts in the route order
// heights come from tests in the game: up to .6 m you skate straight over it, .9 to 1.5 m needs a jump, 1.8 m and up stops you, 2 m of headroom is enough
export const KINDS = {
  start: { n: 'Start', foot: [2.4, 2.4], mk: start, one: 'start', turn: 15 },
  gate: { n: 'Gate', foot: [.6, 4.5], w: 4.5, mk: () => gate(4.5), step: 1, turn: 15 },
  gatew: { n: 'Wide gate', foot: [.6, 8], w: 8, mk: () => gate(8), step: 1, turn: 15 },
  loopl: { n: 'Loop left', foot: [4.2, 4.2], mk: () => loop(1), step: 1, loop: 1, turn: 15 },
  loopr: { n: 'Loop right', foot: [4.2, 4.2], mk: () => loop(-1), step: 1, loop: -1, turn: 15 },
  finish: { n: 'Finish line', foot: [1.4, 5], mk: () => finish(5), one: 'end', turn: 15 },
  goal: { n: 'Goal', foot: [1.7, 3.8], mk: goalMark, thumb: () => { const g = net(0xc8322b); g.add(goalMark()); return g }, one: 'end', snapNet: true, turn: 0 },
  cone: { n: 'Cone', foot: [.8, .8], mk: cone, turn: 15 },
  cones: { n: 'Cone row', parts: row('cone', 5, 3) },
  conez: { n: 'Zigzag', parts: row('cone', 6, 2.5, i => i % 2 ? 1.5 : -1.5) },
  conec: { n: 'Cone curve', parts: Array.from({ length: 6 }, (_, i) => ({ k: 'cone', x: 5 * Math.sin((i / 5 - .5) * 1.9), z: 5 * (1 - Math.cos((i / 5 - .5) * 1.9)) - 1, r: 0 })) },
  man: { n: 'Defender', foot: [1, 1.2], mk: () => { const g = skater(0xc8322b); g.rotation.y = Math.PI; return group(g) }, turn: 15 },
  ramp: { n: 'Ramp', foot: [6, 3], mk: () => ramp(6, 3, 1), top: x => x / 6, build: 1 },
  rampw: { n: 'Wide ramp', foot: [6, 6], mk: () => ramp(6, 6, 1), top: x => x / 6, build: 1 },
  steep: { n: 'Steep ramp', foot: [3, 3], mk: () => ramp(3, 3, 1), top: x => x / 3, build: 1 },
  jump: { n: 'Jump', foot: [4.5, 3], mk: () => ramp(4.5, 3, 1.2, true), top: x => 1.2 * Math.pow(x / 4.5, 1.8), build: 1 },
  plat: { n: 'Platform', foot: [3, 3], mk: () => platform(3, 3, 1), top: () => 1, flat: 1, build: 1 },
  platw: { n: 'Big platform', foot: [6, 6], mk: () => platform(6, 6, 1), top: () => 1, flat: 1, build: 1 },
  bridge: { n: 'Bridge', foot: [6, 3], mk: () => bridge(6, 3, 3), top: () => 3, flat: 1, build: 1, under: 2.7 },
  wall: { n: 'Wall', foot: [.3, 3], mk: () => wall(3, 2), turn: 45, grid: .75 },
  wallw: { n: 'Long wall', foot: [.3, 6], mk: () => wall(6, 2), turn: 45, grid: .75 },
  curve: { n: 'Curved wall', foot: [3, 3], mk: () => curved(3, 2), turn: 90, grid: 1.5 },
  low: { n: 'Hurdle', foot: [.3, 3], mk: () => wall(3, 1), hop: 1, turn: 45, grid: .75 },
  slot: { n: 'Puck gap', foot: [.5, 3], mk: () => slot(3, 1.2), hop: 1, turn: 45, grid: .75 },
  snake: { n: 'Snake', parts: Array.from({ length: 4 }, (_, i) => [{ k: 'cone', x: i * 5 - 7.5, z: 0, r: 0 }, { k: 'gate', x: i * 5 - 7.5, z: (i % 2 ? 1 : -1) * 2.6, r: 0 }]).flat() },
  eight: { n: 'Figure 8', parts: [{ k: 'loopl', x: 0, z: -4.5, r: 0 }, { k: 'loopr', x: 0, z: 4.5, r: 0 }] },
  over: { n: 'Over the top', parts: [{ k: 'ramp', x: -7.5, z: 0, r: 0 }, { k: 'plat', x: -3, z: 0, r: 0 }, { k: 'plat', x: 0, z: 0, r: 0 }, { k: 'plat', x: 3, z: 0, r: 0 }, { k: 'ramp', x: 7.5, z: 0, r: 180 }, { k: 'gate', x: 0, z: 0, y: 1, r: 0 }] },
  gap: { n: 'Gap jump', parts: [{ k: 'jump', x: -5.25, z: 0, r: 0 }, { k: 'plat', x: 3, z: 0, r: 0 }, { k: 'ramp', x: 7.5, z: 0, r: 180 }] },
  chicane: { n: 'Chicane', parts: [{ k: 'wallw', x: -4.5, z: -3, r: 0 }, { k: 'wallw', x: 0, z: 3, r: 0 }, { k: 'wallw', x: 4.5, z: -3, r: 0 }] },
};
export const TABS = [['route', 'Route', 'start gate gatew loopl loopr finish goal'], ['cones', 'Cones', 'cone cones conez conec man'], ['ramps', 'Ramps', 'ramp rampw steep jump plat platw bridge'], ['walls', 'Walls', 'wall wallw curve low slot'], ['sets', 'Ready-made', 'snake eight over gap chicane']].map(t => ({ id: t[0], n: t[1], k: t[2].split(' ') }));
