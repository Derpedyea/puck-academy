// Sample list for the prototype. The first uses the 3D pieces; the rest are the mod's own drills. Like counts are placeholders.
const g = (k, x, z, r = 0, y = 0) => ({ k, x, z, r, y }), weave = (n, x0, z0 = 0) => Array.from({ length: n }, (_, i) => [g('cone', x0 + i * 5, z0), g('gate', x0 + i * 5, z0 + (i % 2 ? 2.6 : -2.6))]).flat();
export const DRILLS = [
  { name: 'Over and Under', tip: 'Snake the cones, go up and over, then slip the puck through the gap.', gold: 20, silver: 28, likes: 12, items: [g('start', -35, -9), ...weave(3, -27, -9),
    g('ramp', -7.5, -9), g('platw', -1.5, -9), g('gate', -1.5, -9, 0, 1), g('platw', 7.5, -9), g('gate', 7.5, -9, 0, 1), g('ramp', 13.5, -9, 180),
    g('loopr', 27, -4), g('wallw', 12, 13.5, 90), g('wallw', 12, 7.5, 90), g('gate', 18, 10.5, 180), g('slot', 12, 12), g('slot', 12, 9), g('gate', 6, 10.5, 180),
    g('cone', -3, 10.5), g('cone', -8, 10.5), g('gate', -8, 13, 180), g('cone', -13, 10.5), g('gate', -13, 8, 180), g('goal', -40.235, 0, 180)] },
  { name: 'Control Circuit', tip: 'Snake 3 cones, loop the 4th cone left, then score.', gold: 20, silver: 28, likes: 128, medal: 'silver', best: 24.6, items: [g('start', -30, 0), ...weave(3, -24), g('loopl', -6, -3), g('goal', 40.235, 0)] },
  { name: 'Snake', tip: 'Small taps around each cone.', gold: 13, silver: 17, likes: 97, medal: 'gold', best: 12.4, items: [g('start', -27, 0), ...weave(5, -20), g('finish', 5, 0)] },
  { name: 'Figure 8', tip: 'Loop left around one cone, then right around the other.', gold: 20, silver: 27, likes: 64, items: [g('start', -14, 0), g('loopl', -10, -5), g('loopr', -10, 5), g('finish', -2, 0)] },
  { name: 'Straight Carry', tip: 'Carry the puck through every gate.', gold: 9, silver: 12, likes: 41, medal: 'bronze', best: 13.9, items: [g('start', -27, -6), g('gate', -12, -6), g('gate', 0, -6), g('gate', 12, -6), g('finish', 24, -6)] }
].map(c => ({ by: 'Puck Academy', pub: true, ...c }));
