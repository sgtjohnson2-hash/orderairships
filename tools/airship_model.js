// Generates the lighter-than-air craft: shapes, entity JSON, items, recipes for the four tiers.
// Run: node tools/airship_model.js
//   → OrderAirships/assets/orderairships/shapes/entity/airship-<tier>.json        (the craft)
//   → OrderAirships/assets/orderairships/shapes/entity/airship-<tier>-site.json   (building site: S0Site + every stage)
//   → OrderAirships/assets/orderairships/entities/airship-<tier>.json, airship-<tier>-site.json
//   → itemtypes airship.json, skyframe.json, burner.json; blocktypes mooringmast.json; their shapes and recipes
// Craft and site are built from the same parts, so they can never drift apart. Edit this script, not the JSON.
//
// Design frame (same as tools/flyingmachine_model.js): blocks, (0,0,0) = ground under the middle of the gondola,
// nose toward +X, up +Y, right +Z. Root is turned 180° like the vanilla boats.
const fs = require("fs");
const path = require("path");

const PX = 16;
const r3 = v => +v.toFixed(3);
const px = v => r3(v * PX);
const uvLen = v => Math.max(0.5, Math.min(16, r3(v * PX)));

function faces(tex, w, h, d, skip = []) {
  const f = (a, b) => ({ texture: "#" + tex, uv: [0, 0, uvLen(a), uvLen(b)] });
  const all = { north: f(w, h), east: f(d, h), south: f(w, h), west: f(d, h), up: f(w, d), down: f(w, d) };
  for (const s of skip) delete all[s];
  return all;
}

function box(name, a, b, tex, opts = {}) {
  const lo = [0, 1, 2].map(i => Math.min(a[i], b[i])), hi = [0, 1, 2].map(i => Math.max(a[i], b[i]));
  const [w, h, d] = [0, 1, 2].map(i => hi[i] - lo[i]);
  const e = { name, from: lo.map(px), to: hi.map(px), faces: tex ? faces(tex, w, h, d, opts.skip) : {} };
  if (opts.rot) {
    e.rotationOrigin = (opts.origin || lo.map((v, i) => (lo[i] + hi[i]) / 2)).map(px);
    if (opts.rot[0]) e.rotationX = opts.rot[0];
    if (opts.rot[1]) e.rotationY = opts.rot[1];
    if (opts.rot[2]) e.rotationZ = opts.rot[2];
  }
  return e;
}

const deg = rad => r3(rad * 180 / Math.PI);
function beam(name, p1, p2, t, tex, tw = t) {
  const d = [p2[0] - p1[0], p2[1] - p1[1], p2[2] - p1[2]];
  const L = Math.hypot(...d);
  const e = {
    name,
    from: [px(p1[0]), px(p1[1] - t / 2), px(p1[2] - tw / 2)],
    to: [px(p1[0] + L), px(p1[1] + t / 2), px(p1[2] + tw / 2)],
    rotationOrigin: p1.map(px),
    faces: faces(tex, L, t, tw)
  };
  const ry = deg(Math.atan2(-d[2], d[0])), rz = deg(Math.asin(d[1] / L));
  if (ry) e.rotationY = ry;
  if (rz) e.rotationZ = rz;
  return e;
}

const group = (name, children, extra = {}) => ({ name, from: [0, 0, 0], to: [0, 0, 0], faces: {}, ...extra, children });

function apBox(name, code, center, size, apAt = "corner") {
  const a = center.map((v, i) => v - size[i] / 2), b = center.map((v, i) => v + size[i] / 2);
  const e = box(name, a, b, null);
  const pos = apAt === "seat" ? [size[0] / 2, 0, size[2] / 2] : [0, 0, 0];
  e.attachmentpoints = [{
    code,
    posX: String(px(pos[0])), posY: String(px(pos[1])), posZ: String(px(pos[2])),
    rotationX: "0", rotationY: "0", rotationZ: "0"
  }];
  return e;
}

// ------------------------------------------------------------------ parts

// Round balloon envelope: horizontal slices, each a square plus the same square turned 45° (an eight-pointed
// rosette that reads as round at a distance). The turned square is inset a hair so its end faces never z-fight.
function roundEnvelope(prefix, cy, R, stripes) {
  const out = [];
  const step = 0.5;
  const bottom = cy - R * 0.92, top = cy + R;
  let i = 0;
  for (let y = bottom; y < top - 0.01; y += step, i++) {
    const mid = Math.min(top, y + step / 2) - cy;
    const r = Math.sqrt(Math.max(0.05, R * R - mid * mid));
    const s = r * 0.92;
    const tex = stripes[i % stripes.length];
    const y1 = Math.min(top, y + step);
    out.push(box(`${prefix}A${i}`, [-s, y, -s], [s, y1, s], tex));
    out.push(box(`${prefix}B${i}`, [-s, y + 0.01, -s], [s, y1 - 0.01, s], tex, { rot: [0, 45, 0], origin: [0, y, 0] }));
  }
  // Mouth ring and crown cap
  out.push(box(`${prefix}Mouth`, [-0.75, bottom - 0.25, -0.75], [0.75, bottom + 0.01, 0.75], "rope"));
  return out;
}

// Long airship envelope along X: slices along X, each a square cross-section plus the same turned 45° about X
function longEnvelope(prefix, cy, L, R, stripes) {
  const out = [];
  const n = Math.round(L);
  for (let i = 0; i < n; i++) {
    const x0 = -L / 2 + i * (L / n), x1 = x0 + L / n, xm = (x0 + x1) / 2;
    const k = xm / (L / 2);
    // Blunt nose, tapering tail
    const shape = k > 0 ? Math.sqrt(Math.max(0, 1 - Math.pow(k, 4))) : Math.sqrt(Math.max(0, 1 - k * k));
    const r = Math.max(0.35, R * shape);
    const s = r * 0.92;
    const tex = stripes[i % stripes.length];
    out.push(box(`${prefix}A${i}`, [x0, cy - s, -s], [x1, cy + s, s], tex));
    out.push(box(`${prefix}B${i}`, [x0 + 0.01, cy - s, -s], [x1 - 0.01, cy + s, s], tex, { rot: [45, 0, 0], origin: [xm, cy, 0] }));
  }
  return out;
}

// Wicker-look basket (planks and rope rims)
function basket(prefix, w, h, d) {
  const hx = w / 2, hz = d / 2, t = 0.08;
  return [
    box(`${prefix}Floor`, [-hx, 0, -hz], [hx, 0.1, hz], "planks"),
    box(`${prefix}N`, [-hx, 0.1, -hz], [hx, h, -hz + t], "basket"),
    box(`${prefix}S`, [-hx, 0.1, hz - t], [hx, h, hz], "basket"),
    box(`${prefix}W`, [-hx, 0.1, -hz + t], [-hx + t, h, hz - t], "basket"),
    box(`${prefix}E`, [hx - t, 0.1, -hz + t], [hx, h, hz - t], "basket"),
    box(`${prefix}RimN`, [-hx - 0.03, h - 0.08, -hz - 0.03], [hx + 0.03, h + 0.04, -hz + t + 0.03], "rope"),
    box(`${prefix}RimS`, [-hx - 0.03, h - 0.08, hz - t - 0.03], [hx + 0.03, h + 0.04, hz + 0.03], "rope"),
    box(`${prefix}RimW`, [-hx - 0.03, h - 0.08, -hz + t + 0.03], [-hx + t + 0.03, h + 0.04, hz - t - 0.03], "rope"),
    box(`${prefix}RimE`, [hx - t - 0.03, h - 0.08, -hz + t + 0.03], [hx + 0.03, h + 0.04, hz - t - 0.03], "rope")
  ];
}

// Plank gondola (a small boat hull with rails)
function gondola(prefix, len, w, h) {
  const hx = len / 2, hz = w / 2, t = 0.1;
  const out = [
    box(`${prefix}Keel`, [-hx + 0.3, 0, -0.2], [hx - 0.3, 0.15, 0.2], "wood"),
    box(`${prefix}Floor`, [-hx, 0.15, -hz], [hx, 0.25, hz], "planks"),
    box(`${prefix}SideL`, [-hx, 0.25, -hz], [hx, h, -hz + t], "planks"),
    box(`${prefix}SideR`, [-hx, 0.25, hz - t], [hx, h, hz], "planks"),
    box(`${prefix}Bow`, [hx - t, 0.25, -hz + t], [hx, h, hz - t], "planks"),
    box(`${prefix}Stern`, [-hx, 0.25, -hz + t], [-hx + t, h, hz - t], "planks"),
    box(`${prefix}RailL`, [-hx - 0.04, h, -hz - 0.04], [hx + 0.04, h + 0.1, -hz + t + 0.04], "wood"),
    box(`${prefix}RailR`, [-hx - 0.04, h, hz - t - 0.04], [hx + 0.04, h + 0.1, hz + 0.04], "wood")
  ];
  for (let x = -hx + 0.8; x < hx - 0.4; x += 1.4) {
    out.push(box(`${prefix}RibL${out.length}`, [x, 0.25, -hz - 0.05], [x + 0.12, h, -hz], "wood"));
    out.push(box(`${prefix}RibR${out.length}`, [x, 0.25, hz], [x + 0.12, h, hz + 0.05], "wood"));
  }
  return out;
}

function burner(prefix, y, size = 0.5) {
  const s = size / 2;
  return [
    box(`${prefix}Pan`, [-s, y, -s], [s, y + 0.2, s], "iron"),
    box(`${prefix}Grate`, [-s + 0.05, y + 0.2, -s + 0.05], [s - 0.05, y + 0.24, s - 0.05], "soot"),
    box(`${prefix}Hood`, [-s - 0.05, y + 0.3, -s - 0.05], [s + 0.05, y + 0.36, s + 0.05], "rust")
  ];
}

// Ropes from corner points up to the envelope
function rigging(prefix, from, to, t = 0.04) {
  return from.map((p, i) => beam(`${prefix}${i}`, p, to[i], t, "rope", t));
}

// Two-blade propeller turning about X; named Prop<n> for the propspin animation
function prop(name, at, len = 1.4) {
  return box(name, [at[0] - 0.05, at[1] - len / 2, at[2] - 0.08], [at[0] + 0.05, at[1] + len / 2, at[2] + 0.08], "planks2",
    { rot: [0.001, 0, 0], origin: at });
}

function propMount(prefix, at, gondolaSide) {
  return [
    beam(`${prefix}Outrigger`, [at[0], at[1], gondolaSide], [at[0], at[1], at[2]], 0.12, "wood"),
    box(`${prefix}Hub`, [at[0] - 0.25, at[1] - 0.12, at[2] - 0.12], [at[0] + 0.05, at[1] + 0.12, at[2] + 0.12], "iron")
  ];
}

function seat(name, ap, center) {
  return [
    box(`${name}Bench`, [center[0] - 0.3, center[1] - 0.1, center[2] - 0.3], [center[0] + 0.3, center[1], center[2] + 0.3], "planks2"),
    apBox(`${name}Box`, ap, [center[0], center[1] + 0.35, center[2]], [0.6, 0.7, 0.6], "seat")
  ];
}

function siteCradle(len, w) {
  const out = [];
  const hx = len / 2 + 0.5, hz = w / 2 + 0.5;
  for (const x of [-hx, hx]) for (const z of [-hz, hz]) out.push(box(`Post${out.length}`, [x - 0.1, 0, z - 0.1], [x + 0.1, 1.2, z + 0.1], "wood"));
  out.push(box("RailN", [-hx, 1.1, -hz - 0.05], [hx, 1.2, -hz + 0.05], "wood"));
  out.push(box("RailS", [-hx, 1.1, hz - 0.05], [hx, 1.2, hz + 0.05], "wood"));
  out.push(box("RopeN", [-hx, 0.6, -hz - 0.02], [hx, 0.64, -hz + 0.02], "rope"));
  out.push(box("RopeS", [-hx, 0.6, hz - 0.02], [hx, 0.64, hz + 0.02], "rope"));
  return out;
}

// ------------------------------------------------------------------ tiers

const textures = {
  wood: "game:block/wood/debarked/oak",
  planks: "game:block/wood/planks/aged1",
  planks2: "game:block/wood/planks/birch1",
  basket: "game:block/cloth/burlap/sides",
  fabric: "game:block/cloth/linen/normal1",
  band: "game:block/cloth/linen/village/darkbrown",
  patch: "game:block/cloth/linen/brown",
  rope: "game:block/cloth/reedrope",
  iron: "game:block/metal/sheet/iron1",
  rust: "game:block/metal/corroded/rusty1",
  soot: "game:block/metal/sheet/lead1"
};

const ING = {
  beams: { type: "block", code: "game:supportbeam-*", name: "orderairships:ingredient-supportbeams" },
  planks: { type: "item", code: "game:plank-*", name: "orderairships:ingredient-planks" },
  nails: { type: "item", code: "game:metalnailsandstrips-*", name: "orderairships:ingredient-nails", allowedVariants: ["iron", "meteoriciron", "steel"] },
  plates: { type: "item", code: "game:metalplate-*", name: "orderairships:ingredient-plates", allowedVariants: ["iron", "meteoriciron", "steel"] },
  rope: { type: "item", code: "game:rope" },
  twine: { type: "item", code: "game:flaxtwine" },
  sticks: { type: "item", code: "game:stick" },
  fabric: { type: "item", code: "orderairships:wingfabric" },
  burner: { type: "item", code: "orderairships:burner" },
  engine: { type: "item", code: "orderairships:engine" },
  chaindrive: { type: "item", code: "orderairships:chaindrive" },
  propeller: { type: "item", code: "orderairships:propeller" },
  chair: { type: "block", code: "game:chair-*", name: "orderairships:ingredient-chair" }
};
const need = (key, quantity, extra = {}) => ({ ...ING[key], quantity, ...extra });

function tetheredOrFree(tier) {
  const free = tier === "balloon";
  const bw = free ? 2.0 : 1.5, bh = 1.1;
  const R = free ? 3.3 : 2.7, cy = free ? 6.4 : 5.4;
  const burnY = 2.3;
  const envBottom = cy - R * 0.92;
  const hull = basket("Basket", bw, bh, bw);
  const burn = burner("Burner", burnY, 0.5);
  const corners = [[-1, -1], [1, -1], [1, 1], [-1, 1]];
  const rig = rigging("Rope", corners.map(([x, z]) => [x * bw / 2, bh, z * bw / 2]), corners.map(([x, z]) => [x * R * 0.6, cy - R * 0.55, z * R * 0.6]));
  rig.push(...rigging("BurnerRope", corners.map(([x, z]) => [x * bw / 2, bh, z * bw / 2]), corners.map(([x, z]) => [x * 0.25, burnY, z * 0.25]), 0.03));
  const env = roundEnvelope("Env", cy, R, free ? ["fabric", "band"] : ["fabric", "fabric", "band"]);
  const seats = [];
  seats.push(...seat("Pilot", "PilotAP", [bw / 4, 0.4, 0]));
  seats.push(...seat("Passenger", "PassengerAP", [-bw / 4, 0.4, -bw / 5]));
  if (free) seats.push(...seat("Passenger2", "Passenger2AP", [-bw / 4, 0.4, bw / 5]));
  const extras = [];
  if (free) {
    // Ballast sacks hanging outside the basket and a cargo hook
    for (const [i, z] of [[0, -1], [1, 1]].map(([i, s]) => [i, s * (bw / 2 + 0.12)])) {
      extras.push(box(`Sack${i}`, [-0.2, 0.3, z - 0.1], [0.2, 0.7, z + 0.1], "basket"));
    }
    extras.push(apBox("CargoBox", "CargoAP", [-bw / 2 - 0.55, 0.5, 0], [1.0, 1.0, 1.0]));
  } else {
    // Tether rope coiled on the basket floor and a winch drum
    extras.push(box("TetherCoil", [-0.35, 0.1, -0.35], [0.0, 0.25, 0.0], "rope"));
    extras.push(box("TetherLine", [-0.2, -0.6, -0.2], [-0.12, 0.1, -0.12], "rope"));
  }
  const stages = [
    ["S1Basket", hull, [need("planks", free ? 16 : 12), need("rope", free ? 6 : 4)]],
    ["S2Burner", burn, [need("burner", 1)]],
    ["S3Rigging", rig, [need("rope", free ? 16 : 12), need("twine", free ? 12 : 8)]],
    ["S4Envelope", env, [need("fabric", free ? 36 : 24)]],
    ["S5Fittings", [...seats, ...extras], free ? [need("planks", 4), need("rope", 4)] : [need("rope", 16), need("beams", 1, { storeWildCard: "wood" })]]
  ];
  return {
    stages, collision: [{ x1: -bw / 2, y1: 0, z1: -bw / 2, x2: bw / 2, y2: bh, z2: bw / 2 }],
    hitbox: { x: bw, y: bh, z: bw }, seats: seats.filter(e => e.attachmentpoints).map(e => e.attachmentpoints[0].code),
    cargo: free ? ["CargoAP"] : [], site: siteCradle(bw, bw), siteSize: free ? 9 : 7, clearance: free ? 12 : 10,
    burnerAt: [0, burnY + 0.3, 0], props: []
  };
}

function airship(tier) {
  const war = tier === "warship";
  const len = war ? 9 : 5, w = war ? 2.6 : 1.8, h = war ? 1.3 : 1.0;
  const L = war ? 20 : 12, R = war ? 3.4 : 2.3, cy = war ? 7.6 : 5.6;
  const envBottom = cy - R;
  const hull = gondola("Hull", len, w, h);
  const burnY = h + 0.4;
  const burn = burner("Burner", burnY, war ? 0.7 : 0.55);
  // Hot-air duct from the burner up into the envelope
  burn.push(box("Duct", [-0.2, burnY + 0.36, -0.2], [0.2, envBottom + 0.3, 0.2], "patch"));
  if (war) {
    const burn2 = burner("BurnerAft", burnY, 0.6).map(e => { e.from[0] -= px(2.5); e.to[0] -= px(2.5); return e; });
    burn.push(...burn2, box("DuctAft", [-2.7, burnY + 0.36, -0.2], [-2.3, envBottom + 0.3, 0.2], "patch"));
  }
  // Keel frame under the envelope and suspension ropes
  const frame = [box("EnvKeel", [-L * 0.4, envBottom - 0.15, -0.12], [L * 0.4, envBottom + 0.05, 0.12], "wood")];
  const rig = [];
  const nRopes = war ? 6 : 4;
  for (let i = 0; i < nRopes; i++) {
    const x = -len / 2 + 0.4 + i * (len - 0.8) / (nRopes - 1);
    for (const s of [-1, 1]) {
      rig.push(beam(`Susp${i}${s < 0 ? "L" : "R"}`, [x, h + 0.1, s * w / 2], [x * (L * 0.38) / (len / 2), envBottom + 0.1, s * R * 0.55], 0.04, "rope"));
    }
  }
  const env = longEnvelope("Env", cy, L, R, war ? ["fabric", "fabric", "band", "fabric"] : ["fabric", "band", "fabric"]);
  // Tail fins and rudder at the back of the envelope
  const tail = [
    box("FinTop", [-L / 2 + 0.2, cy + R * 0.4, -0.06], [-L / 2 + 2.4, cy + R * 0.4 + (war ? 2.2 : 1.6), 0.06], "patch"),
    box("FinL", [-L / 2 + 0.2, cy - 0.06, -R * 0.4 - (war ? 2.2 : 1.6)], [-L / 2 + 2.4, cy + 0.06, -R * 0.4], "patch"),
    box("FinR", [-L / 2 + 0.2, cy - 0.06, R * 0.4], [-L / 2 + 2.4, cy + 0.06, R * 0.4 + (war ? 2.2 : 1.6)], "patch"),
    box("Rudder", [-L / 2 - 0.6, cy - (war ? 1.6 : 1.1), -0.05], [-L / 2 + 0.3, cy + (war ? 1.6 : 1.1), 0.05], "planks2")
  ];
  // Engines and propellers on outriggers
  const engines = [];
  const props = [];
  const propXs = war ? [1.8, -2.8] : [-1.0];
  let p = 0;
  for (const x of propXs) for (const s of [-1, 1]) {
    const at = [x, h * 0.7, s * (w / 2 + 1.0)];
    engines.push(...propMount(`Eng${p}`, at, s * w / 2));
    const name = `Prop${p++}`;
    engines.push(prop(name, [at[0] - 0.3, at[1], at[2]], war ? 1.6 : 1.3));
    props.push(name);
  }
  if (war) {
    // Banner of the Order hanging from the bow
    engines.push(box("Banner", [len / 2 + 0.05, -0.9, -0.03], [len / 2 + 0.85, h - 0.1, 0.03], "band"));
    engines.push(box("BannerPole", [len / 2, h - 0.1, -0.05], [len / 2 + 1.0, h, 0.05], "wood"));
  }
  const seats = [];
  const seatRows = war ? [[3.4, 0], [1.6, -0.7], [1.6, 0.7], [0.2, -0.7], [0.2, 0.7], [-1.4, -0.7], [-1.4, 0.7], [-3.4, 0]] : [[1.7, 0], [0.3, -0.45], [0.3, 0.45], [-1.6, 0]];
  seatRows.forEach(([x, z], i) => seats.push(...seat(i === 0 ? "Pilot" : `Crew${i}`, i === 0 ? "PilotAP" : `Crew${i}AP`, [x, 0.6, z])));
  const cargo = war ? ["CargoAP", "Cargo2AP"] : ["CargoAP"];
  seats.push(apBox("CargoBox", "CargoAP", [war ? -2.4 : -0.6, 0.75, war ? -0.2 : 0], [1.0, 1.0, 1.0]));
  if (war) seats.push(apBox("Cargo2Box", "Cargo2AP", [war ? -2.4 : -0.6, 0.75, 1.0 - w / 2 + 0.6], [1.0, 1.0, 1.0]));

  const stages = war ? [
    ["S1Hull", hull, [need("beams", 16, { storeWildCard: "wood" }), need("planks", 48), need("nails", 8), need("plates", 4)]],
    ["S2Burners", burn, [need("burner", 3), need("fabric", 4)]],
    ["S3Keel", frame, [need("beams", 12), need("sticks", 48)]],
    ["S4Rigging", rig, [need("rope", 48), need("twine", 32)]],
    ["S5Envelope", env, [need("fabric", 128)]],
    ["S6Tail", tail, [need("planks", 16), need("fabric", 16), need("rope", 8)]],
    ["S7Engines", engines, [need("engine", 2), need("chaindrive", 4), need("propeller", 4)]],
    ["S8Seats", seats, [need("chair", 4), need("planks", 8)]]
  ] : [
    ["S1Hull", hull, [need("beams", 8, { storeWildCard: "wood" }), need("planks", 24), need("nails", 4)]],
    ["S2Burners", burn, [need("burner", 2), need("fabric", 2)]],
    ["S3Keel", frame, [need("beams", 6), need("sticks", 24)]],
    ["S4Rigging", rig, [need("rope", 24), need("twine", 16)]],
    ["S5Envelope", env, [need("fabric", 64)]],
    ["S6Tail", tail, [need("planks", 8), need("fabric", 6), need("rope", 4)]],
    ["S7Engines", engines, [need("engine", 1), need("chaindrive", 2), need("propeller", 2)]],
    ["S8Seats", seats, [need("chair", 2)]]
  ];
  return {
    stages, collision: [{ x1: -w / 2, y1: 0, z1: 0, x2: w / 2, y2: h, z2: len / 2 }, { x1: -w / 2, y1: 0, z1: -len / 2, x2: w / 2, y2: h, z2: 0 }],
    hitbox: { x: w, y: h, z: w }, seats: seats.filter(e => e.attachmentpoints && /Seat|Pilot|Crew/.test(e.attachmentpoints[0].code)).map(e => e.attachmentpoints[0].code),
    cargo, site: siteCradle(len, w), siteSize: war ? 25 : 15, clearance: war ? 14 : 10,
    burnerAt: [0, burnY + 0.3, 0], props
  };
}

// Flight tuning per tier. liftKg is at full heat at sea level; craft loads: empty + 80 kg a person + 12 kg a cargo slot
const TIERS = {
  tetheredballoon: {
    build: tetheredOrFree("tetheredballoon"),
    airship: { liftKg: 520, emptyKg: 230, ceiling: 140, maxClimb: 0.04, maxSink: 0.06, fuelCapacitySeconds: 1200, burnerAt: null, tether: { length: 32 } }
  },
  balloon: {
    build: tetheredOrFree("balloon"),
    airship: { liftKg: 820, emptyKg: 300, ceiling: 200, maxClimb: 0.045, maxSink: 0.07, fuelCapacitySeconds: 2400 }
  },
  airship: {
    build: airship("airship"),
    airship: { liftKg: 1500, emptyKg: 820, ceiling: 190, maxClimb: 0.04, maxSink: 0.06, heatRise: 0.05, fuelCapacitySeconds: 3600, windDrift: 0.025,
      engine: { maxSpeed: 0.11, thrustAccel: 0.018, throttleRate: 0.4, fuelRate: 0.6, turnRate: 0.3 } }
  },
  warship: {
    build: airship("warship"),
    airship: { liftKg: 3600, emptyKg: 2100, ceiling: 200, maxClimb: 0.035, maxSink: 0.05, heatRise: 0.04, heatLoss: 0.008, fuelCapacitySeconds: 7200, windDrift: 0.018,
      cargoSlotKg: 12, engine: { maxSpeed: 0.1, thrustAccel: 0.012, throttleRate: 0.3, fuelRate: 1.2, turnRate: 0.2 } }
  }
};

// ------------------------------------------------------------------ output

const root = path.join(__dirname, "..", "OrderAirships", "assets", "orderairships");
const out = (rel, obj) => {
  const p = path.join(root, rel);
  fs.mkdirSync(path.dirname(p), { recursive: true });
  fs.writeFileSync(p, JSON.stringify(obj, null, "\t") + "\n");
};

const spin = (code, els) => ({
  name: code, code, quantityframes: 31, onActivityStopped: "Stop", onAnimationEnd: "Repeat",
  keyframes: [0, 30].map(frame => ({ frame, elements: Object.fromEntries(els.map(el => [el, { rotationX: frame * 12, rotationY: 0, rotationZ: 0 }])) }))
});

function shape(b, includeSite) {
  const children = [];
  if (includeSite) children.push(group("S0Site", b.site));
  for (const [name, els] of b.stages) children.push(group(name, els));
  return {
    textureWidth: 16, textureHeight: 16, textures,
    ...(!includeSite && b.props.length ? { animations: [spin("propspin", b.props)] } : {}),
    elements: [{ name: "Root", from: [8, 0, 8], to: [8, 0, 8], rotationOrigin: [8, 0, 8], rotationY: 180, faces: {}, children }]
  };
}

const clientTextures = Object.fromEntries(Object.entries(textures).map(([k, v]) => [k, { base: v }]));
const tools = ["game:wrench-iron", "game:wrench-meteoriciron", "game:wrench-steel"];
const disassembly = { seconds: 8, tickSound: "game:sounds/effect/latch", tickInterval: 0.6, doneSound: "game:sounds/player/build" };

for (const [tier, def] of Object.entries(TIERS)) {
  const b = def.build;
  const a = { ...def.airship };
  if (a.burnerAt === undefined || a.burnerAt === null) a.burnerAt = b.burnerAt;
  out(`shapes/entity/airship-${tier}.json`, shape(b, false));
  out(`shapes/entity/airship-${tier}-site.json`, shape(b, true));

  const seatsCfg = b.seats.map((ap, i) => ({ apName: ap, ...(i === 0 ? { controllable: true } : {}), bodyYawLimit: 0.8, eyeHeight: 1 }));
  const slots = [
    ...b.seats.map(ap => ({ code: ap.replace(/AP$/, " Seat"), forCategoryCodes: [], attachmentPointCode: ap, emptyInteractPassThrough: true })),
    ...b.cargo.map(ap => ({ code: ap.replace(/AP$/, ""), forCategoryCodes: ["chest", "basket", "crate"], attachmentPointCode: ap,
      stepParentTo: { "": { elementName: ap === "CargoAP" ? "CargoBox" : "Cargo2Box" } } }))
  ];
  out(`entities/airship-${tier}.json`, {
    code: `airship-${tier}`,
    class: "EntityAirship",
    tags: ["inanimate", "vehicle"],
    weight: Math.round(a.emptyKg),
    attributes: {
      shouldSwivelFromMotion: false,
      disassemblyTools: tools,
      disassembly,
      constructionEntity: `orderairships:airship-${tier}-site`,
      speedMultiplier: 1,
      airship: a,
      swimmingOffsetY: 0.4,
      requiresPaddlingTool: false,
      rightClickPickup: false,
      mountAnimations: { idle: "sitboatidle", ready: "", forwards: "", backwards: "" }
    },
    hitboxSize: b.hitbox,
    behaviorConfigs: {
      passivephysicsmultibox: { collisionBoxes: b.collision, groundDragFactor: 0, airDragFallingFactor: 0, gravityFactor: 0 },
      creaturecarrier: { seats: seatsCfg },
      rideableaccessories: { dropContentsOnDeath: true, wearableSlots: slots },
      selectionboxes: { selectionBoxes: [...b.seats, ...b.cargo] }
    },
    client: {
      size: 1,
      renderer: "Shape",
      shape: { base: `orderairships:entity/airship-${tier}` },
      textures: clientTextures,
      animations: b.props.length ? [{ code: "propspin", animation: "propspin", animationSpeed: 0, weight: 1, blendMode: "Add" }] : [],
      behaviors: [
        { code: "repulseagents" }, { code: "passivephysicsmultibox" }, { code: "interpolateposition" },
        { code: "selectionboxes" }, { code: "rideableaccessories" }, { code: "creaturecarrier" }
      ]
    },
    server: {
      behaviors: [
        { code: "repulseagents" }, { code: "passivephysicsmultibox" }, { code: "selectionboxes" },
        { code: "rideableaccessories" }, { code: "creaturecarrier" }
      ]
    },
    sounds: {}
  });

  out(`entities/airship-${tier}-site.json`, {
    code: `airship-${tier}-site`,
    class: "EntityFlyingMachineConstruction",
    tags: ["inanimate", "structure"],
    hitboxSize: { x: Math.max(2, b.hitbox.x), y: 2 },
    attributes: {
      spawnsEntity: `orderairships:airship-${tier}`,
      returnsItem: `orderairships:skyframe-${tier}`,
      disassemblyTools: tools,
      disassembly,
      spawnYawOffset: 0,
      stages: [
        { addElements: ["Root/S0Site"] },
        ...b.stages.map(([name, , req]) => ({ requireStacks: req, addElements: [`Root/${name}`] })),
        { requireStacks: [], actionLangCode: "orderairships:launch" }
      ]
    },
    client: {
      size: 1, renderer: "Shape",
      shape: { base: `orderairships:entity/airship-${tier}-site` },
      textures: clientTextures,
      behaviors: [{ code: "interpolateposition" }]
    },
    server: { behaviors: [] },
    sounds: {}
  });
}

const tiers = Object.keys(TIERS);
const byTier = (f) => Object.fromEntries(tiers.map(t => [`*-${t}`, f(t)]));
const guiScale = { tetheredballoon: 0.16, balloon: 0.13, airship: 0.07, warship: 0.045 };

// Creative/admin placement item (survival builds them on site)
out("itemtypes/airship.json", {
  code: "airship",
  class: "ItemBoat",
  variantgroups: [{ code: "tier", states: tiers }],
  shapeByType: byTier(t => ({ base: `orderairships:entity/airship-${t}` })),
  texturesByType: byTier(() => clientTextures),
  heldTpIdleAnimation: "holdunderarm",
  maxstacksize: 1,
  materialDensity: 1,
  creativeinventory: { general: ["*"], items: ["*"] },
  guiTransformByType: byTier(t => ({ translation: { x: 0, y: 0, z: 0 }, rotation: { x: -22.6, y: -45, z: 0 }, origin: { x: 0.5, y: 0.5, z: 0.5 }, scale: guiScale[t] })),
  groundTransform: { translation: { x: 0, y: 0, z: 0 }, rotation: { x: 0, y: 0, z: 0 }, origin: { x: 0.5, y: 0, z: 0.5 }, scale: 0.5 },
  tpHandTransform: { translation: { x: -1, y: -1, z: -1 }, rotation: { x: 0, y: 180, z: 0 }, origin: { x: 0.5, y: 0.5, z: 0.5 }, scale: 0.1 }
});

// Building-site frame: same item class as the plane's trestles
out("itemtypes/skyframe.json", {
  code: "skyframe",
  class: "ItemFlyingMachineTrestles",
  variantgroups: [{ code: "tier", states: tiers }],
  attributesByType: byTier(t => ({ spawnsEntity: `orderairships:airship-${t}-site`, siteSize: TIERS[t].build.siteSize, clearance: TIERS[t].build.clearance })),
  shape: { base: "orderairships:item/trestles" },
  creativeinventory: { general: ["*"], items: ["*"] },
  maxstacksize: 1,
  guiTransform: { translation: { x: 0, y: 0, z: 0 }, rotation: { x: -22.6, y: -45, z: 0 }, origin: { x: 0.5, y: 0.5, z: 0.5 }, scale: 1.15 },
  groundTransform: { translation: { x: 0, y: 0.43, z: 0 }, rotation: { x: 0, y: 0, z: 0 }, origin: { x: 0.5, y: 0.5, z: 0.5 }, scale: 3 },
  tpHandTransform: { translation: { x: -0.83, y: -0.88, z: -0.77 }, rotation: { x: 0, y: 180, z: 0 }, origin: { x: 0.5, y: 0.5, z: 0.5 }, scale: 0.6 }
});

// Burner item
const burnerShape = {
  textureWidth: 16, textureHeight: 16, textures,
  elements: [
    box("Pan", [0.2, 0, 0.2], [0.8, 0.25, 0.8], "iron"),
    box("Grate", [0.25, 0.25, 0.25], [0.75, 0.3, 0.75], "soot"),
    box("Hood", [0.15, 0.4, 0.15], [0.85, 0.48, 0.85], "rust"),
    box("Leg0", [0.2, 0.25, 0.2], [0.26, 0.4, 0.26], "iron"),
    box("Leg1", [0.74, 0.25, 0.74], [0.8, 0.4, 0.8], "iron")
  ]
};
out("shapes/item/burner.json", burnerShape);
out("itemtypes/burner.json", {
  code: "burner",
  shape: { base: "orderairships:item/burner" },
  textures: { iron: { base: textures.iron }, soot: { base: textures.soot }, rust: { base: textures.rust } },
  creativeinventory: { general: ["*"], items: ["*"] },
  maxstacksize: 4,
  materialDensity: 2000
});

// Mooring mast block
const mastShape = {
  textureWidth: 16, textureHeight: 16, textures,
  elements: [
    box("Post", [0.35, 0, 0.35], [0.65, 1, 0.65], "wood"),
    box("Ring", [0.28, 0.82, 0.28], [0.72, 0.9, 0.72], "iron"),
    box("Coil", [0.3, 0.3, 0.3], [0.7, 0.45, 0.7], "rope"),
    box("Cleat", [0.2, 0.6, 0.45], [0.8, 0.66, 0.55], "iron")
  ]
};
out("shapes/block/mooringmast.json", mastShape);
out("blocktypes/mooringmast.json", {
  code: "mooringmast",
  class: "BlockMooringMast",
  attributes: { reach: 10 },
  shape: { base: "orderairships:block/mooringmast" },
  textures: { wood: { base: textures.wood }, iron: { base: textures.iron }, rope: { base: textures.rope } },
  creativeinventory: { general: ["*"], construction: ["*"] },
  blockmaterial: "Wood",
  drawtype: "json",
  faceCullMode: "NeverCull",
  sidesolid: { all: false },
  sideopaque: { all: false },
  emitsideao: { all: false },
  lightAbsorption: 0,
  replaceable: 500,
  resistance: 2.5,
  collisionbox: { x1: 0.3, y1: 0, z1: 0.3, x2: 0.7, y2: 1, z2: 0.7 },
  selectionbox: { x1: 0.25, y1: 0, z1: 0.25, x2: 0.75, y2: 1, z2: 0.75 },
  sounds: { place: "game:block/planks", walk: "game:walk/wood", hit: "game:block/planks", break: "game:block/planks" }
});

// Recipes
const frameRecipe = (tier, beams, rope) => ({
  ingredientPattern: "BRB,B_B",
  ingredients: { B: { type: "block", code: "game:supportbeam-*", quantity: beams }, R: { type: "item", code: "game:rope", quantity: rope } },
  width: 3, height: 2,
  output: { type: "item", code: `orderairships:skyframe-${tier}`, quantity: 1 }
});
out("recipes/grid/skyframe.json", [frameRecipe("tetheredballoon", 1, 2), frameRecipe("balloon", 1, 4), frameRecipe("airship", 2, 6), frameRecipe("warship", 4, 12)]);
out("recipes/grid/burner.json", [{
  ingredientPattern: "PNP",
  ingredients: {
    P: { type: "item", code: "game:metalplate-*", name: "platemetal", allowedVariants: ["iron", "meteoriciron", "steel"], quantity: 1 },
    N: { type: "item", code: "game:metalnailsandstrips-*", name: "nailmetal", allowedVariants: ["iron", "meteoriciron", "steel"], quantity: 1 }
  },
  width: 3, height: 1,
  output: { type: "item", code: "orderairships:burner", quantity: 1 }
}]);
out("recipes/grid/mooringmast.json", [{
  ingredientPattern: "RNR,_B_,_B_",
  ingredients: {
    R: { type: "item", code: "game:rope", quantity: 2 },
    N: { type: "item", code: "game:metalnailsandstrips-*", name: "nailmetal", allowedVariants: ["copper", "tinbronze", "bismuthbronze", "blackbronze", "iron", "meteoriciron", "steel"], quantity: 1 },
    B: { type: "block", code: "game:supportbeam-*", quantity: 1 }
  },
  width: 3, height: 3,
  output: { type: "block", code: "orderairships:mooringmast", quantity: 1 }
}]);

for (const tier of tiers) {
  const n = (els) => { let c = 0; const walk = es => es.forEach(e => { if (Object.keys(e.faces).length) c++; if (e.children) walk(e.children); }); walk(els); return c; };
  console.log(`airship-${tier}: ${n(shape(TIERS[tier].build, false).elements)} visible elements, seats ${TIERS[tier].build.seats.join(",")}`);
}
