// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Shaders of the stage. One surface shader draws every solid object from the
// materials stored in its vertices; the floor, the light paths, Afi and the
// screens have their own. Light comes from a filtered picture of the room (its
// lamps and the glow at the far end) projected on the room's walls, so
// reflections slide over the metal as the camera moves.

export const COMMON = /* glsl */`
precision highp float;
#define sat(x) clamp(x, 0.0, 1.0)
// how fast a value changes from one finished pixel to the next, not from one drawn pixel to the next
#define fw(value) (fwidth(value) * uFine.x)
layout(location = 0) out vec4 outColor;
layout(location = 1) out vec4 outMove;   // how far this point has moved since the last picture, in parts of the window; for added light also how much of what lies behind it that replaces
in vec3 vWas;
uniform vec4 uGrid;     // size of the picture drawn in pixels, and how far its samples are shifted
uniform vec2 uFine;     // size of a finished pixel in pixels drawn, and its logarithm (for textures)
uniform float uTime;
uniform sampler2D uNoise;   // soft noise, 16 cells to a tile (tables.ts)
uniform samplerCube uEnv;
uniform float uEnvLod;
uniform vec3 uProbe, uBoxMin, uBoxMax;
uniform vec4 uFog;      // colour, density
uniform vec4 uFogB;     // colour towards the far glow, how fast the haze thins with height
uniform vec3 uGlowDir;
uniform float uLight;   // the room's lights, 0 off to 1 on
uniform vec4 uSpot;     // the visitor's light: position, strength
uniform vec4 uBlob;     // where Afi stands and how wide its shadow is
uniform float uMirror;  // 1 while the floor's reflection is drawn
uniform vec2 uSpin;     // the lights turned around the set: cosine, sine

float hash(vec2 p) { vec3 q = fract(vec3(p.xyx) * 0.1031); q += dot(q, q.yzx + 33.33); return fract((q.x + q.y) * q.z); }
float noise(vec2 p) { vec2 i = floor(p), f = fract(p); f = f * f * (3.0 - 2.0 * f); return mix(mix(hash(i), hash(i + vec2(1, 0)), f.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), f.x), f.y); }

// Every surface ends here. One invalid number would be spread by the glow into a
// black patch over half the picture, so none may leave: max() gives back the zero.
// Light that is only added (e = 0) leaves the movement of what lies behind it alone.
vec2 moved() { return (gl_FragCoord.xy - uGrid.zw) / uGrid.xy - (vWas.xy / vWas.z * 0.5 + 0.5); }
vec2 here() { return (gl_FragCoord.xy - uGrid.zw) / uGrid.xy; }
vec4 done(vec3 c, float e) {
  outMove = e > 0.0 ? vec4(moved(), 0.0, 1.0) : vec4(0.0);
  return vec4(min(max(c, vec3(0.0)), vec3(64.0)), e);
}
float sq(float x) { return x * x; }

vec3 toRoom(vec3 d, vec3 p) {
  p = clamp(p, uBoxMin + 0.01, uBoxMax - 0.01);   // the floor goes on outside of the room
  vec3 a = (uBoxMax - p) / d, b = (uBoxMin - p) / d, m = max(a, b);
  return p + d * min(min(m.x, m.y), m.z) - uProbe;
}
vec3 envAt(vec3 d, vec3 p, float rough) {
  float r = sat(rough);
  vec3 e = toRoom(d, p); e.xz = vec2(uSpin.x * e.x - uSpin.y * e.z, uSpin.y * e.x + uSpin.x * e.z);
  return textureLod(uEnv, e, uEnvLod * r * (2.0 - r)).rgb * (0.07 + 0.93 * uLight);
}
// The fourth channel: height while the mirror is drawn (the floor softens what
// stands higher), otherwise the distance from the lens (for its focus).
float extra(vec3 P) { return uMirror > 0.5 ? sat(P.y / 4.0) : distance(P, cameraPosition); }
float blob(vec3 P) { vec3 d = (P - uBlob.xyz) / uBlob.w; return 1.0 - 0.88 * exp(-dot(d.xz, d.xz) * 2.4) * (1.0 - smoothstep(0.02, 0.3, abs(d.y))); }
vec2 dfg(float rough, float nv) {
  vec4 r = rough * vec4(-1.0, -0.0275, -0.572, 0.022) + vec4(1.0, 0.0425, 1.04, -0.04);
  float a = min(r.x * r.x, exp2(-9.28 * nv)) * r.x + r.y;
  return vec2(-1.04, 1.04) * a + r.zw;
}
// a small round light near the set, held by the visitor's pointer
vec3 spotLight(vec3 P, vec3 N, vec3 V, vec3 alb, vec3 f0, float rough) {
  if (uSpot.w <= 0.0) return vec3(0.0);
  vec3 L = uSpot.xyz - P; float d2 = dot(L, L); L *= inversesqrt(d2);
  vec3 H = normalize(L + V); float nl = sat(dot(N, L)), nh = sat(dot(N, H)), a = max(0.05, rough * rough), k = nh * nh * (a * a - 1.0) + 1.0;
  return (alb / 3.14159 + f0 * a * a / (3.14159 * k * k) * 0.25) * nl * uSpot.w * vec3(0.8, 0.9, 1.0) / (d2 + 0.4);
}
vec3 haze(vec3 col, vec3 P) {
  vec3 v = P - cameraPosition; float d = length(v); v /= d;
  float hgt = exp(-max(0.0, P.y) * uFogB.w);
  float f = 1.0 - exp(-d * d * uFog.w * uFog.w * mix(1.0, 1.35, hgt));
  float g = pow(sat(dot(v, uGlowDir) * 0.5 + 0.5), 5.0);
  #ifdef DAY
  return mix(col, mix(uFog.rgb, uFogB.rgb, g), sat(f));
  #else
  return mix(col, mix(uFog.rgb, uFogB.rgb, g) * (0.35 + 0.65 * uLight), sat(f));
  #endif
}
`;

/** Where a point stood when the last picture was drawn: the camera has moved since, some things as well. */
const WAS = /* glsl */`
uniform mat4 uWas, uMoved, uView; out vec3 vWas;   // uView: from the room straight to the picture
void was(vec4 w) { vWas = (uWas * (uMoved * w)).xyw; }
`;
export const SOLID_V = /* glsl */`${WAS}
#define sat(x) clamp(x, 0.0, 1.0)
in vec4 aCol, aMat, aAux;
#ifdef USE_INSTANCING
in vec4 iState; in vec4 iSeed;
#endif
uniform vec4 uState;     // colour and level of the state light
uniform vec4 uGrid;      // size of the picture drawn in pixels
uniform vec2 uFine;
out vec3 vW, vN; out vec2 vUv; out vec4 vCol, vMat, vState; out vec3 vSeed; out float vDim;
void main() {
  vec3 p = position; mat4 M = modelMatrix;
  vState = uState; vSeed = vec3(aAux.x, 0.0, 0.0); vDim = 1.0;
  #ifdef USE_INSTANCING
  M = modelMatrix * instanceMatrix; vState = iState; vSeed.yz = iSeed.xy;
  #endif
  int lit = int(aMat.w * 25.5 + 0.5);
  if (lit >= 1 && lit <= 4 && aAux.y != 0.0) {
    // a small light covers a whole number of pixels, at least one, and gets darker instead of thinner:
    // every frame then hits it equally often, wherever it lies between the pixels
    vec3 c = p - vec3(aAux.yz, 0.0), C = (M * vec4(c, 1.0)).xyz; vec4 a = uView * vec4(C, 1.0), X = uView * M[0], Y = uView * M[1];
    // pixels a metre of its width and of its height take
    vec2 k = max(abs(vec2(X.x - a.x / a.w * X.w, Y.y - a.y / a.w * Y.w)) / max(a.w, 0.05) * uGrid.xy * 0.5, 0.01);
    vec2 w = 2.0 * abs(aAux.yz) * k, to = mix(max(floor(w + 0.5), 1.0), w, step(4.0, w)); if (lit == 4) to.y = w.y;
    // spread over a coarser pixel than the finished one it would look too weak
    vDim = sat(w.x * w.y / (to.x * to.y) * (lit == 4 ? 1.15 : 1.6 / uFine.x)) * smoothstep(0.03, 0.14, abs(dot(normalize(cameraPosition - C), mat3(M) * normal)));
    p = c + vec3(sign(aAux.yz) * to / k * 0.5, 0.0);
  }
  vec4 w = M * vec4(p, 1.0);
  vW = w.xyz; was(w); vN = mat3(M) * normal; vUv = uv; vCol = vec4(aCol.rgb * aCol.rgb, aCol.a * aCol.a); vMat = aMat;
  gl_Position = uView * w;
}`;

export const SOLID_F = /* glsl */`
in vec3 vW, vN; in vec2 vUv; in vec4 vCol, vMat, vState; in vec3 vSeed; in float vDim;
uniform vec4 uPath;     // light from the path in the floor: colour, level
uniform float uGain;    // of the parts that simply glow
uniform float uTop;     // of the state lights on top of the racks; for a running light, where it is
uniform vec4 uSock[4];  // the sockets of a release module: colour, level
uniform float uRun;     // 1 the machine is on: its small lights are busy
uniform float uGhost;   // 1 solid, 0 gone (dithered, no sorting needed)
// a perforated sheet: 0 hole, 1 metal; fades to its average before it would shimmer
float hexSheet(vec2 u, float s, vec2 d) {
  vec2 r = vec2(1.0, 1.7320508), h = r * 0.5, q = u / s;
  vec2 a = mod(q, r) - h, b = mod(q - h, r) - h, g = dot(a, a) < dot(b, b) ? a : b;
  float w = length(d) / s + 1e-5, e = smoothstep(0.36 - w, 0.36 + w, length(g));
  return mix(e, 0.55, smoothstep(0.35, 0.9, w));
}
float mip(vec2 d) { return log2(max(max(d.x, d.y) * 256.0, 1.0)); }   // which of its sizes the noise is read in
float lines(float x, float s, float duty, float d) {
  float q = x / s, w = d / s + 1e-5, t = abs(fract(q) - 0.5) * 2.0;
  return mix(smoothstep(duty - w * 2.0, duty + w * 2.0, t), 1.0 - duty, smoothstep(0.4, 1.0, w));
}
void main() {
  #ifndef WHOLE
  if (uMirror > 0.5 && vW.y < 0.0) discard;
  if (uGhost < 1.0 && hash(gl_FragCoord.xy + uGrid.zw * 71.0) >= uGhost) discard;
  #endif
  // how fine the pattern is here, asked before any branch: the card then works out only the pattern it needs
  vec2 fine = fw(vUv);
  vec3 N = normalize(vN), V = normalize(cameraPosition - vW), alb = sat(vCol.rgb), em = vec3(0.0);
  // at the rim of a face seen from its edge a value can come out a little beyond what its corners hold
  vec4 mat = sat(vMat);
  float rough = mat.x, metal = mat.y, ao = sat(vCol.a), id = vSeed.x + vSeed.y * 17.0;
  int pat = uMirror > 0.5 ? 0 : int(mat.z * 25.5 + 0.5), lit = int(mat.w * 25.5 + 0.5);
  if (pat == 1) { float k = hexSheet(vUv, 0.0052, fine); alb *= mix(0.02, 1.0, k); ao *= mix(0.12, 1.0, k); rough = mix(0.9, rough, k); }
  else if (pat == 2) { float k = lines(vUv.y, 0.0074, 0.42, fine.y); alb *= mix(0.03, 1.0, k); ao *= mix(0.15, 1.0, k); }
  else if (pat == 3) {
    // a switch: two rows of ports, each with a small link light
    vec2 g = vec2(0.0158, 0.0162), q = vUv / g, c = floor(q), f = fract(q) - 0.5; float w = max(length(fine / g), 0.02);
    float port = 1.0 - smoothstep(-w, w, max(abs(f.x) - 0.36, abs(f.y + 0.06) - 0.3));
    alb *= mix(1.0, 0.03, port); ao *= mix(1.0, 0.2, port);
    float on = step(0.3, hash(c + vSeed.y)), k = 1.0 - smoothstep(0.0, w + 0.05, max(abs(abs(f.x) - 0.22) - 0.06, abs(f.y - 0.36) - 0.05));
    float blink = 0.25 + 0.75 * step(0.45, noise(vec2(uTime * (5.0 + 9.0 * hash(c.yx + 3.1)), hash(c + 7.7) * 90.0)));
    em += vec3(0.2, 0.46, 1.0) * k * on * blink * 1.5 * uLight * uRun * (1.0 - smoothstep(0.35, 0.95, w));
  }
  else if (pat == 4) { vec2 s = vec2(0.875, 56.25); float b = textureLod(uNoise, vUv * s, mip(fine * s)).r - 0.5; b *= 1.0 - smoothstep(0.3, 1.0, fine.y * 900.0); rough = sat(rough + b * 0.16); N = normalize(N + vec3(0.0, b * 0.05, 0.0)); }
  else if (pat == 5) { rough = sat(rough + (textureLod(uNoise, vUv * 26.0, mip(fine * 26.0)).g - 0.5) * 0.08); }

  if (lit == 1) { // activity: short irregular flicker
    float t = uTime * (2.4 + 5.0 * hash(vec2(id, 1.7))), on = smoothstep(0.42, 0.6, noise(vec2(t, id * 3.17)));
    em += mix(vec3(0.6, 0.78, 1.0), vec3(0.2, 0.46, 1.0), step(0.45, hash(vec2(id, 4.2)))) * (0.1 + 1.5 * on) * vDim * uLight * uRun * 1.7;
  } else if (lit == 2) em += vState.rgb * vState.a * vDim * 3.4;
  else if (lit == 3) em += vec3(0.7, 0.84, 1.0) * vDim * uLight * uRun * 1.3;
  else if (lit == 4) { float k = smoothstep(vUv.y - 0.12, vUv.y + 0.02, vState.a * 2.1); em += vState.rgb * k * vDim * 4.2; }
  else if (lit == 5) em += vCol.rgb * uGain;
  else if (lit == 6) em += vState.rgb * vState.a * uTop;
  else if (lit == 8) em += vState.rgb * vState.a * 3.0;
  else if (lit == 9) { float q = fract(uTop - vUv.x); em += mix(vState.rgb, vec3(0.9, 0.96, 1.0), 0.75 * exp(-q * 26.0)) * vState.a * (1.1 + 5.0 * exp(-q * 11.0) + 5.0 * exp(-(1.0 - q) * 90.0)); }
  else if (lit == 7) { vec4 s = uSock[int(vSeed.x + 0.5)]; em += s.rgb * s.a * 3.2; }

  #ifdef DAY
  em *= 0.5;
  #endif
  vec3 f0 = mix(vec3(0.04), alb, metal), dif = alb * (1.0 - metal);
  float nv = clamp(dot(N, V), 1e-4, 1.0);
  vec3 R = reflect(-V, N); R = normalize(mix(R, N, pow(rough, 4.0)));
  vec2 b = dfg(rough, nv);
  if (N.y > 0.5) ao *= blob(vW);
  vec3 col = (envAt(R, vW, rough) * (f0 * b.x + b.y) + envAt(N, vW, 1.0) * dif) * ao;
  col += spotLight(vW, N, V, dif, f0, rough) * ao;
  col += uPath.rgb * uPath.a * ao * (f0 + dif * 0.5) * sat(N.z * 0.8 + 0.2 - N.y * 0.4) * 1.4 / (1.0 + vW.y * vW.y * 26.0);
  outColor = done(haze(col + em, vW), extra(vW));
}`;

export const FLAT_V = /* glsl */`${WAS}
out vec3 vW; out vec2 vUv; out float vOn;
#ifdef USE_INSTANCING
in float iOn;
#endif
void main() {
  mat4 M = modelMatrix; vOn = 1.0;
  #ifdef USE_INSTANCING
  M = modelMatrix * instanceMatrix; vOn = iOn;
  #endif
  vec4 w = M * vec4(position, 1.0); vW = w.xyz; was(w); vUv = uv; gl_Position = uView * w;
}`;

export const FLOOR_F = /* glsl */`
in vec3 vW; uniform mat4 uWas;
uniform sampler2D uRefl; uniform vec4 uReflSize;   // its size in pixels, how far its samples are shifted
uniform float uFloorRough, uTiles, uShine;
uniform vec4 uPool;   // a round pool of light on the floor: x, z, radius, strength
void main() {
  vec3 V = normalize(cameraPosition - vW);
  vec2 s = here();
  float d = length(cameraPosition - vW);
  // tiles of a raised floor: hairline joints, each tile a shade different
  vec2 q = vW.xz / 0.6, c = floor(q), f = abs(fract(q) - 0.5), w = fw(q);
  float j = max(smoothstep(0.496 - w.x, 0.5, f.x), smoothstep(0.496 - w.y, 0.5, f.y)) * exp(-d * 0.05) * uTiles;
  float tile = (hash(c) - 0.5) * uTiles;
  vec3 large = texture(uNoise, vW.xz * 0.11, uFine.y).rgb;
  float n = large.b * 0.7 + texture(uNoise, vW.xz * 0.57, uFine.y).a * 0.3;
  vec2 bump = vec2(large.r - 0.5, large.g - 0.5 + tile * 0.3);
  // the higher a mirrored thing stands, the softer the floor shows it
  vec2 u = vec2(s.x, 1.0 - s.y) + uReflSize.zw / uReflSize.xy + bump * 0.005;
  float hgt = textureLod(uRefl, u, 3.0).a * 4.0;
  float spread = 0.004 + uFloorRough * (0.9 + 0.35 * n) * hgt / max(0.6, d) * 0.9;
  float lod = log2(max(1.0, spread * uReflSize.y * 0.4));
  vec3 r = vec3(0.0); float wt = 0.0;
  float jit = hash(gl_FragCoord.xy + fract(uTime) * 61.0) - 0.5;
  for (int i = -1; i <= 1; i++) {   // three points, other ones every frame
    float o = (float(i) + jit) * 0.8, k = exp(-o * o * 1.6);
    r += textureLod(uRefl, u + vec2(o * spread * 0.18, o * spread), lod).rgb * k; wt += k;
  }
  r /= wt;
  float nv = sat(V.y), fr = (0.05 + 0.95 * pow(1.0 - nv, 4.2)) * uShine * (0.9 + 0.2 * n);
  vec3 base = vec3(0.0035, 0.0052, 0.0098) * (1.0 + 0.5 * tile);
  vec3 col = base * (envAt(vec3(0, 1, 0), vW, 1.0) * 1.2 + 0.05 * uLight) * blob(vW) + r * fr;
  #ifdef DAY
  // by day the floor is as light as the room and shows what stands on it softly, joints and shadows as a shade
  col = mix(uFog.rgb * (0.86 + 0.04 * tile) * blob(vW), r, sat(fr * 0.9 + 0.16)) * (1.0 - 0.3 * j);
  #else
  vec2 p = (vW.xz - uPool.xy) / uPool.z; col += vec3(0.012, 0.026, 0.066) * uPool.w * exp(-dot(p, p) * 1.8) * (0.85 + 0.3 * n);
  col *= 1.0 - 0.55 * j;
  col += spotLight(vW, vec3(0, 1, 0), V, base, vec3(0.05), 0.42) * 0.8;
  #endif
  outColor = done(haze(col, vW), extra(vW));
  // where the floor shows a mirrored thing more than itself, that is what moves: it stands as deep below as it is high
  vec3 lum = vec3(0.3, 0.6, 0.1);
  if (uMirror < 0.5 && dot(r, lum) * fr > 0.6 * dot(col, lum)) { vec4 was = uWas * vec4(vW - V * min(hgt / max(V.y, 0.03), 60.0), 1.0); outMove.xy = s - (was.xy / was.w * 0.5 + 0.5); }
}`;

export const SKY_F = /* glsl */`
in vec3 vW; void main() {
  vec3 v = normalize(vW - cameraPosition);
  float g = pow(sat(dot(v, uGlowDir) * 0.5 + 0.5), 5.0), y = v.y + 0.01, h = exp((0.06 - sqrt(y * y + 0.0036)) * 9.0);
  #ifdef DAY
  outColor = done(mix(uFog.rgb, uFogB.rgb, g), uMirror > 0.5 ? 1.0 : 60.0);
  #else
  outColor = done(mix(uFog.rgb, uFogB.rgb, g) * (0.1 + 0.9 * h) * (0.35 + 0.65 * uLight), uMirror > 0.5 ? 1.0 : 60.0);
  #endif
}`;

export const LAMP_F = /* glsl */`
in vec3 vW; in float vOn; uniform float uGain; void main() {
  // luminaires end to end, with a short gap between them
  float q = vW.x / 2.42, w = fw(q) + 1e-4, k = smoothstep(0.03 - w, 0.03 + w, abs(fract(q) - 0.5) * -1.0 + 0.5);
  outColor = done(haze(vec3(0.72, 0.85, 1.0) * uGain * vOn * mix(0.03, 1.0, k), vW), extra(vW));
}`;
// light hanging in the haze under a lamp
export const BEAM_F = /* glsl */`
in vec3 vW; in vec2 vUv; in float vOn; uniform float uGain; void main() {
  float y = 0.364 + 0.636 * vUv.y, k = y * y * y * sat(vUv.y * 3.0) * (0.55 + 0.45 * texture(uNoise, vec2(vW.x * 0.6 + uTime * 0.05, vW.y * 0.9 - uTime * 0.03) / 16.0).r);
  k *= smoothstep(0.0, 0.12, vUv.x) * smoothstep(1.0, 0.88, vUv.x) * smoothstep(1.0, 5.0, distance(vW, cameraPosition));
  #ifdef DAY
  k = 0.0;
  #endif
  outColor = done(vec3(0.16, 0.34, 0.8) * k * uGain * vOn, 0.0);
}`;

// a light set into the floor: u runs along it in metres, v across (0 is its centre)
export const PATH_F = /* glsl */`
in vec3 vW; in vec2 vUv;
uniform vec4 uLine;      // colour, level
uniform vec2 uReach;     // lit from, lit to (metres along the path)
uniform vec4 uPulse[4];  // position, length, strength, white
uniform float uW;
void main() {
  float v = abs(vUv.y), e = max(fw(vUv.y), 1e-5), core = 1.0 - smoothstep(uW - e, uW + e, v);
  core *= min(1.0, uW / e * 1.4 + 0.12);
  float on = smoothstep(uReach.x - 0.05, uReach.x + 0.05, vUv.x) * (1.0 - smoothstep(uReach.y - 0.35, uReach.y + 0.02, vUv.x));
  float glow = 0.05 / (1.0 + v * v * 900.0) + 0.012 / (1.0 + v * v * 90.0);
  vec3 col = uLine.rgb * uLine.a * on * (core * 2.6 + glow);
  for (int i = 0; i < 4; i++) {
    vec4 p = uPulse[i]; if (p.z <= 0.0) continue;
    float x = p.x - vUv.x, tail = x * sign(p.y) > 0.0 ? exp(-abs(x / p.y)) : exp(-abs(x) * 22.0);
    vec3 pc = mix(vec3(0.3, 0.56, 1.0), vec3(0.95, 0.98, 1.0), p.w);
    col += pc * p.z * tail * (core * 7.0 + glow * 3.4);
  }
  col *= 1.0 - smoothstep(0.75, 1.0, v / 0.5);
  #ifdef DAY
  // light would not show on a light floor: the line covers it like ink
  float ink = sat(max(col.b, max(col.r, col.g)) * 1.5) * exp(-sq(distance(vW, cameraPosition) * uFog.w));
  outColor = done(uLine.rgb * ink, 0.0); outColor.a = ink;
  #else
  outColor = done(haze(col, vW) - haze(vec3(0.0), vW), 0.0);
  #endif
  // the line moves with the floor, whatever the floor mirrors there
  if (v < uW + 1.6 * e / uFine.x && on > 0.1) outMove = vec4(moved(), 0.0, 1.0);
}`;
// a soft spot of light standing in space (the head of a pulse, a spark where evidence docks)
export const SPARK_V = /* glsl */`${WAS}
uniform vec4 uAt; uniform float uSize; out vec2 vUv; out vec3 vW;
void main() {
  vec3 r = vec3(viewMatrix[0][0], viewMatrix[1][0], viewMatrix[2][0]), u = vec3(viewMatrix[0][1], viewMatrix[1][1], viewMatrix[2][1]);
  vW = uAt.xyz + (r * position.x + u * position.y) * uSize; was(vec4(vW, 1.0)); vUv = position.xy; gl_Position = uView * vec4(vW, 1.0);
}`;
export const SPARK_F = /* glsl */`
in vec2 vUv; in vec3 vW; uniform vec4 uAt, uTint; void main() {
  float d = length(vUv), k = 0.03 / (d * d + 0.012) * (1.0 - smoothstep(0.55, 1.0, d));
  float ring = exp(-sq((d - uTint.a) * 14.0)) * step(0.001, uTint.a) * (1.0 - uTint.a);
  outColor = done(uTint.rgb * uAt.w * (k + ring * 1.4), 0.0);
  #ifdef DAY
  outColor.a = sat(uAt.w * (k + ring * 1.4) * 0.5); outColor.rgb = uTint.rgb * uTint.rgb * outColor.a;
  #endif
}`;

export const AFI_V = /* glsl */`${WAS}
out vec3 vW, vN; out vec2 vUv; out float vFront, vY;
void main() { vec4 w = modelMatrix * vec4(position, 1.0); vW = w.xyz; was(w); vN = normalize(mat3(modelMatrix) * normal); vUv = uv; vFront = normal.z; vY = position.y; gl_Position = uView * w; }`;
export const AFI_F = /* glsl */`
in vec3 vW, vN; in vec2 vUv; in float vFront, vY;
uniform sampler2D uFace; uniform vec3 uBody, uLook;   // where the eyes look (parts of the face), how far they are open
uniform float uWake;
void main() {
  vec3 N = normalize(vN), V = normalize(cameraPosition - vW);
  float nv = clamp(dot(N, V), 1e-4, 1.0), ink = 0.0;
  vec2 f = vUv - uLook.xy; f.y = 0.4875 + (f.y - 0.4875) / uLook.z;   // the eyes close towards their own middle
  if (vFront > 0.05) ink = texture(uFace, f, uFine.y).a;
  float ao = mix(0.3, 1.0, smoothstep(0.0, 0.34, vY));
  vec3 dif = uBody * (1.0 - ink) + vec3(0.004, 0.008, 0.016) * ink;
  vec3 wrap = envAt(N, vW, 1.0) * 1.15 + envAt(normalize(N + vec3(0, 0.6, 0)), vW, 1.0) * 0.45;
  vec3 col = dif * (wrap + 0.05 * uLight) * ao;
  // light passing through the thin edge of the body, and Afi's own light once awake
  col += uBody * uBody * pow(1.0 - nv, 2.6) * (0.22 + 0.5 * sat(N.y)) * (0.2 + 0.8 * uLight) * (1.0 - ink) * ao;
  col += uBody * uBody * 0.085 * uWake * (1.0 - ink) * mix(0.5, 1.0, ao);
  vec3 R = reflect(-V, N); float rough = 0.36; vec2 b = dfg(rough, nv);
  col += envAt(R, vW, rough) * (0.045 * b.x + b.y) * mix(1.6, 0.35, ink) * ao;
  col += spotLight(vW, N, V, dif, vec3(0.045), rough) * 1.6 * ao;
  outColor = done(haze(col, vW), extra(vW));
}`;

// a lit screen behind glass; uOn opens it from a bright line, uWipe lets a light run over it.
// Its picture is painted once for each thing it says: what fades, runs or lights up is done here
export const SCREEN_V = /* glsl */`${WAS}
out vec3 vW, vN; out vec2 vUv;
void main() { vec4 w = modelMatrix * vec4(position, 1.0); vW = w.xyz; was(w); vN = normalize(mat3(modelMatrix) * normal); vUv = uv; gl_Position = uView * w; }`;
export const SCREEN_F = /* glsl */`
in vec3 vW, vN; in vec2 vUv;
uniform sampler2D uMap; uniform float uGain, uOn, uWipe, uMask; uniform vec4 uCrop; uniform vec3 uTintC, uBase, uShake;
uniform vec4 uRow[4];    // rows that light up: lower and upper edge, how much, 0 blue to 1 pale
uniform vec4 uVeil[2]; uniform vec2 uHide;   // parts not written yet: a box (left, lower, right, upper) and how much of it is hidden
void main() {
  if (uMirror > 0.5 && vW.y < 0.0) discard;
  vec3 N = normalize(vN), V = normalize(cameraPosition - vW);
  float nv = clamp(dot(N, V), 1e-4, 1.0);
  vec2 at = vUv; if (at.y > uShake.x && at.y < uShake.y) at.x += uShake.z;
  vec4 ui = texture(uMap, uCrop.xy + at * uCrop.zw, uFine.y);
  for (int i = 0; i < 2; i++) if (uHide[i] > 0.0) {
    vec4 b = uVeil[i]; vec2 s = smoothstep(b.xy - 0.006, b.xy + 0.006, vUv) * (1.0 - smoothstep(b.zw - 0.006, b.zw + 0.006, vUv));
    ui.rgb = mix(ui.rgb, uBase, s.x * s.y * uHide[i]);
  }
  for (int i = 0; i < 4; i++) if (uRow[i].z > 0.0 && vUv.y > uRow[i].x && vUv.y < uRow[i].y && abs(vUv.x - 0.5) < 0.481)
    ui.rgb = mix(ui.rgb, max(ui.rgb, mix(vec3(0.022, 0.138, 0.807), vec3(0.159, 0.238, 0.418), uRow[i].w)), uRow[i].z);
  float open = smoothstep(0.0, 0.03, uOn * 0.53 - abs(vUv.y - 0.5)), line = exp(-abs(vUv.y - 0.5) * 220.0) * smoothstep(0.0, 0.08, uOn) * (1.0 - smoothstep(0.25, 0.6, uOn));
  vec3 e = ui.rgb * (0.4 + 0.6 * ui.rgb) * uTintC * uGain * open * mix(1.0, ui.a, uMask) + vec3(0.5, 0.72, 1.0) * line * 3.0;
  #ifdef DAY
  e *= 2.4;
  #endif
  float x = (vUv.x - uWipe) * 9.0; e += vec3(0.1, 0.24, 0.62) * exp(-x * x) * open * step(-0.4, uWipe) * step(uWipe, 1.4);
  vec3 R = reflect(-V, N); vec2 b = dfg(0.14, nv);
  vec3 col = e + envAt(R, vW, 0.14) * (0.04 * b.x + b.y) * 0.8 + spotLight(vW, N, V, vec3(0.0), vec3(0.04), 0.2);
  if (uMask > 0.5 && ui.a < 0.02) discard;
  outColor = done(haze(col, vW), extra(vW));
}`;

// ---------------------------------------------------------------- the finished picture
// It is kept as brightness and two colour differences, with bright light pressed
// below 1: half a lamp and half darkness then make a pixel that looks half lit.
const KEPT = /* glsl */`
vec3 toKept(vec3 c) { c /= 0.5 + max(c.r, max(c.g, c.b)); return vec3(dot(c, vec3(0.25, 0.5, 0.25)), 0.5 * (c.r - c.b), 0.5 * c.g - 0.25 * (c.r + c.b)); }
vec3 toLight(vec3 k) { vec3 c = max(vec3(k.x - k.z + k.y, k.x + k.z, k.x - k.z - k.y), vec3(0.0)); return 0.5 * c / max(1.0 - max(c.r, max(c.g, c.b)), 0.004); }
`;
export const POST_V = /* glsl */`out vec2 vUv; void main() { vUv = uv; gl_Position = vec4(position.xy, 0.0, 1.0); }`;
/** A frame fills only as much of its targets as the graphics card has time for: uPart, how much of their width and height. */
export const PART_V = /* glsl */`uniform vec4 uPart; out vec2 vUv; void main() { vUv = uv * uPart.xy; gl_Position = vec4(position.xy, 0.0, 1.0); }`;
// Every frame draws only some of the points of the finished picture, each time
// others. First, for each point drawn: how the nearest thing there moves (an edge
// moves with what is in front), what the past may look like there, and how much
// of it still counts. What is thinner than the points are apart is hit only now
// and then; while the camera rests it is held on to for some frames, or it would
// be lost in between.
const HOLD = '#define HOLD 32.0\n';
export const AROUND_F = /* glsl */`${HOLD}
precision highp float; uniform sampler2D uT, uMove;
uniform vec4 uIn;    // size of the new picture in pixels
uniform vec4 uOut;   // size of the finished one
uniform vec3 uKeep;  // how many frames count where things move, where they rest; 0 starts afresh
layout(location = 0) out vec4 oNow;    // the new point; how many frames before it count, above uKeep.y how firmly they are held
layout(location = 1) out vec4 oMove;   // the movement, the middle of the brightness around it and how far the past may be from that
void main() {
  ivec2 c = ivec2(gl_FragCoord.xy), end = ivec2(uIn.xy) - 1, W = ivec2(max(c.x - 1, 0), c.y), E = ivec2(min(c.x + 1, end.x), c.y), S = ivec2(c.x, max(c.y - 1, 0)), N = ivec2(c.x, min(c.y + 1, end.y)), at = c;
  vec4 now = texelFetch(uT, c, 0), w = texelFetch(uT, W, 0), e = texelFetch(uT, E, 0), s = texelFetch(uT, S, 0), n = texelFetch(uT, N, 0), b = vec4(w.x, e.x, s.x, n.x);
  float near = min(min(w.a, e.a), min(s.a, n.a));
  if (near < now.a) at = near == w.a ? W : near == e.a ? E : near == s.a ? S : N;
  float x = now.x, m = 0.2 * (x + dot(b, vec4(1.0))), q = 0.2 * (x * x + dot(b, b)) - m * m;
  // brighter than what lies on both sides of it, or darker: a small light, an edge
  float thin = max(x - min(max(b.x, b.y), max(b.z, b.w)), max(min(b.x, b.y), min(b.z, b.w)) - x);
  vec2 v = texelFetch(uMove, at, 0).xy; float speed = length(v * uOut.xy), still = 1.0 - smoothstep(0.1, 2.0, speed);
  oNow = vec4(now.rgb, mix(uKeep.x, uKeep.y, still) * (1.0 - 0.6 * smoothstep(3.0, 12.0, speed)) + HOLD * still * smoothstep(0.15, 0.5, thin / (0.04 + max(x, m))));
  oMove = vec4(v, m, sqrt(max(q, 0.0)) * mix(1.2, 2.1, still) + 0.0004 + (0.012 + 0.5 * m) * still);
}`;
// Then the new points join what the frames before have gathered: that picture is
// moved to where its things are now, and gives way where it no longer fits. This
// runs for every finished pixel, so it reads and reckons as little as it can.
export const KEEP_F = /* glsl */`${HOLD}
precision highp float; in vec2 vUv; uniform sampler2D uNow, uMove, uPast;
uniform vec4 uIn;    // size of the new picture in pixels, how far its samples are shifted
uniform vec4 uOut;   // size of the finished one, and of its pixels
uniform vec3 uKeep;
uniform vec3 uNear;  // how quickly a new point says less with the distance from it; what a pixel is of the targets
out vec4 o;          // the picture; how much was gathered here, above uKeep.y how firmly it is held
// the past between its pixels, as sharp as it was (Catmull-Rom in five steps)
vec4 past(vec2 uv) {
  vec2 p = uv * uOut.xy, c = floor(p - 0.5) + 0.5, f = p - c, g = f * f, h = g * f;
  vec2 a = -0.5 * h + g - 0.5 * f, b1 = 1.5 * h - 2.5 * g + 1.0, b2 = -1.5 * h + 2.0 * g + 0.5 * f, d = 0.5 * h - 0.5 * g, b = b1 + b2;
  vec2 A = (c - 1.0) * uOut.zw, B = (c + b2 / b) * uOut.zw, D = (c + 2.0) * uOut.zw;
  float w0 = b.x * b.y, w1 = b.x * a.y, w2 = a.x * b.y, w3 = d.x * b.y, w4 = b.x * d.y;
  return (textureLod(uPast, B, 0.0) * w0 + textureLod(uPast, vec2(B.x, A.y), 0.0) * w1 + textureLod(uPast, vec2(A.x, B.y), 0.0) * w2 + textureLod(uPast, vec2(D.x, B.y), 0.0) * w3 + textureLod(uPast, vec2(B.x, D.y), 0.0) * w4) / (w0 + w1 + w2 + w3 + w4);
}
void main() {
  vec2 p = clamp(vUv * uIn.xy + uIn.zw, vec2(0.5), uIn.xy - 0.5), d = fract(p) - 0.5, at = p * uNear.yz;
  vec4 move = textureLod(uMove, at, 0.0), now = textureLod(uNow, at, 0.0), h;
  float fresh = max(1.0 - uNear.x * dot(d, d), 0.0); fresh = fresh * fresh + 0.01;   // the closer the new point, the more it says
  vec2 from = vUv - move.xy, way = move.xy * uOut.xy; float far = dot(way, way);
  if (far < 1.6e-5) h = texelFetch(uPast, ivec2(gl_FragCoord.xy), 0);
  else if (far > 9.0 || move.w < 0.5 * move.z + 0.015) h = textureLod(uPast, from, 0.0);   // what moves quickly is drawn out, what is plain stays plain
  else h = past(from);
  if (uKeep.z < 0.5 || any(isnan(h)) || from != clamp(from, 0.0, 1.0)) { o = vec4(now.rgb, fresh); return; }
  fresh = max(fresh, 0.5 * smoothstep(1.0, 30.0, far));   // where things move there is no time to wait for a closer point
  // what the past may look like here: something its surroundings show now
  vec2 firm = clamp((vec2(h.a, now.a) - uKeep.y) / HOLD, 0.0, 1.0); vec3 mid = vec3(move.z, now.yz), most = move.w * vec3(1.0, 1.4, 1.4);
  vec3 fit = mix(clamp(h.rgb, mid - most, mid + most), h.rgb, firm.x), off = fit - h.rgb;
  float wrong = length(off) / (move.w + 0.03), n = min(max(h.a, 0.0), mix(min(now.a, uKeep.y), 16.0, firm.x)) / (1.0 + 1.1 * wrong);
  wrong = min(wrong, 1.0); fresh = max(fresh, 0.6 * wrong); fit.yz = mix(fit.yz, now.yz, 0.8 * wrong);
  float held = max(firm.x * (now.a < uKeep.y - 0.5 ? 0.5 : 0.93), firm.y * clamp(0.2 * n - 1.0, 0.0, 1.0));
  o = vec4(mix(fit, now.rgb, fresh / (n + fresh)), held > 0.04 ? uKeep.y + HOLD * held : n + fresh);
}`;

// ---------------------------------------------------------------- the lens
export const DOWN_F = /* glsl */`
precision highp float; in vec2 vUv; uniform sampler2D uT; uniform vec2 uPx; uniform float uFirst; out vec4 o;
${KEPT}
void main() {
  vec2 h = uPx; vec3 a = texture(uT, vUv + vec2(-h.x, -h.y)).rgb + texture(uT, vUv + vec2(h.x, -h.y)).rgb + texture(uT, vUv + vec2(-h.x, h.y)).rgb + texture(uT, vUv + h).rgb;
  if (uFirst > 0.5) { a = toLight(a / 4.0); float l = max(a.r, max(a.g, a.b)); a *= min(1.0, 6.0 / max(l, 1e-3)); }   // sixteen finished pixels into one
  else a = (a + texture(uT, vUv).rgb * 4.0) / 8.0;
  o = vec4(a, 1.0);
}`;
export const UP_F = /* glsl */`
precision highp float; in vec2 vUv; uniform sampler2D uT, uB; uniform vec2 uPx; uniform float uMix; out vec4 o;
void main() {
  vec2 h = uPx; vec3 a = vec3(0.0);
  a += texture(uT, vUv + vec2(-h.x * 2.0, 0)).rgb + texture(uT, vUv + vec2(h.x * 2.0, 0)).rgb + texture(uT, vUv + vec2(0, -h.y * 2.0)).rgb + texture(uT, vUv + vec2(0, h.y * 2.0)).rgb;
  a += 2.0 * (texture(uT, vUv + vec2(-h.x, -h.y)).rgb + texture(uT, vUv + vec2(h.x, -h.y)).rgb + texture(uT, vUv + vec2(-h.x, h.y)).rgb + texture(uT, vUv + h).rgb);
  o = vec4(mix(texture(uB, vUv).rgb, a / 12.0, uMix), 1.0);
}`;
// how far out of focus each point is: below 0 in front of the focus, above 0 behind it
export const FOCUS_F = /* glsl */`
precision highp float; in vec2 vUv; uniform sampler2D uT; uniform vec2 uPx; uniform vec4 uFocus; out vec4 o;
float coc(float d) { return clamp((d - uFocus.x) / max(d, 0.05) * uFocus.y, -1.0, 1.0); }
void main() {
  vec3 c = vec3(0.0); float w = 0.0, n = 1e6;
  for (int i = 0; i < 4; i++) {
    vec4 a = texture(uT, vUv + (vec2(i & 1, i >> 1) - 0.5) * uPx); float k = 1.0 / (1.0 + max(a.r, max(a.g, a.b)));
    c += a.rgb * k; w += k; n = min(n, a.a);
  }
  o = vec4(c / w, coc(n));
}`;
export const BLUR_F = /* glsl */`
precision highp float; in vec2 vUv; uniform sampler2D uT; uniform vec2 uPx; uniform vec4 uFocus, uPart; uniform int uTaps; uniform float uTurn;   // uPart: how much of the picture is in use, the last place to read in it
layout(location = 0) out vec4 o; layout(location = 1) out vec4 oAll;   // what is out of focus and how much of it shows; the whole picture, as it is kept
${KEPT}
void main() {
  // a few points of the blurred disc, turned a little every frame: the frames together have them all
  vec4 c = texture(uT, vUv); float R = uFocus.z, own = abs(c.a) * R, near = 0.0, n = 1.0; vec3 a = c.rgb;
  for (int i = 0; i < uTaps; i++) {
    float r = sqrt((float(i) + 0.5) / float(uTaps)) * R, t = float(i) * 2.399963 + uTurn;
    vec4 s = textureLod(uT, min(vUv + vec2(cos(t), sin(t)) * r * uPx, uPart.zw), 0.0);
    float k = abs(s.a) * R;
    if (s.a > c.a) k = min(k, own * 1.6);      // what lies behind never spreads over what is sharp
    float m = smoothstep(r - 1.0, r + 1.0, k);
    a += mix(a / n, s.rgb, m); n += 1.0; near += s.a < -0.02 ? m : 0.0;
  }
  o = vec4(a / n, clamp(max(smoothstep(0.35, 1.6, own), near / float(uTaps) * 2.6), 0.0, 1.0)); oAll = vec4(toKept(mix(c.rgb, o.rgb, o.a)), 1.0);
}`;
export const LENS_F = /* glsl */`
precision highp float; in vec2 vUv; uniform sampler2D uT, uSoft; uniform vec4 uPart; uniform float uOn; out vec4 o;
${KEPT}
void main() { vec4 c = texelFetch(uT, ivec2(gl_FragCoord.xy), 0); if (uOn > 0.5) { vec4 s = textureLod(uSoft, min(vUv, uPart.zw), 0.0); c.rgb = mix(c.rgb, s.rgb, s.a); } o = vec4(toKept(c.rgb), c.a); }`;
// While the camera moves, the picture is open for a part of the time between two
// frames, as in a film: what moves is drawn out along its way, lights leave a trace.
export const TRAIL_F = /* glsl */`
precision highp float; in vec2 vUv; uniform sampler2D uT, uHalf, uMove; uniform vec4 uIn, uPart; uniform vec2 uShut; out vec4 o;   // how much of the movement is seen, another start every frame
void main() {
  ivec2 at = ivec2(gl_FragCoord.xy); vec4 c = texelFetch(uT, at, 0); vec2 v = texelFetch(uMove, at, 0).xy * uShut.x; float way = length(v * uIn.xy);
  if (way < 0.6) { o = c; return; }
  v *= min(1.0, 26.0 / way) * uPart.xy;
  // from the picture of half the size, so that no gaps show between the steps; it opens and closes softly.
  // Mixed as it is kept, not as light: a lamp then leaves a soft trace instead of a bright block
  float j = fract(52.9829189 * fract(dot(gl_FragCoord.xy + uShut.y, vec2(0.06711056, 0.00583715)))); vec4 a = vec4(0.0);
  for (int i = 0; i < 8; i++) { float s = (float(i) + j) / 4.0 - 1.0; a += vec4(textureLod(uHalf, min(vUv + v * s * 0.5, uPart.zw), 0.0).rgb, 1.0) * (1.05 - s * s); }
  o = vec4(mix(c.rgb, a.rgb / a.w, smoothstep(0.6, 2.5, way)), c.a);
}`;
// The last step: a little sharper, the glow, the tone of the film, the grain. What
// changes slowly over the picture is worked out at the corners of a coarse grid.
export const GRADE_V = /* glsl */`
uniform vec4 uShade; uniform float uVig, uText, uExpo; out vec2 vUv; out float vDim, vText;
void main() {
  vUv = uv; vec2 q = uv - 0.5; vDim = 1.0 - uVig * dot(q, q) * 1.6;
  // the picture gives way to the text beside it
  vDim *= (1.0 - uShade.x * (1.0 - smoothstep(0.12, 0.6, uv.x))) * (1.0 - uShade.y * smoothstep(0.4, 0.88, uv.x)) * (1.0 - uShade.z * (1.0 - smoothstep(uText - 0.22, uText + 0.14, uv.y))) * (1.0 - uShade.w * smoothstep(0.5, 0.86, uv.y));
  #ifdef DAY
  vText = 1.0 - vDim; vDim = uExpo;
  #else
  vText = 0.0; vDim *= uExpo;
  #endif
  gl_Position = vec4(position.xy, 0.0, 1.0);
}`;
export const GRADE_F = /* glsl */`
precision highp float; in vec2 vUv; in float vDim, vText;
uniform sampler2D uT, uBloom, uGrain; uniform highp sampler3D uTone; uniform vec2 uPx, uSeed; uniform vec3 uScale, uPage; uniform float uSharp, uBloomK, uFade; out vec4 o;
${KEPT}
void main() {
  ivec2 at = ivec2(gl_FragCoord.xy); vec3 k = texelFetch(uT, at, 0).rgb;
  // edges a little crisper: two looks at the surroundings, each in the middle of four pixels
  if (uSharp > 0.01) { float d = k.x - 0.5 * (textureLod(uT, vUv + 0.5 * uPx, 0.0).x + textureLod(uT, vUv - 0.5 * uPx, 0.0).x); float most = 0.12 * max(k.x, 0.0); k.x += clamp(d * uSharp, -most, most); }
  vec3 c = mix(toLight(k), texture(uBloom, vUv).rgb, uBloomK) * vDim;
  c = texture(uTone, log2(c + uScale.x) * uScale.y + uScale.z).rgb;
  #ifdef DAY
  c = mix(c * uPage, uPage, max(uFade, vText));   // its lightest tone is the page's colour, and what gives way to text gives way to it
  #else
  c = mix(1.0 - (1.0 - c) * (1.0 - uPage), uPage, uFade);   // its darkest tone is the page's colour
  #endif
  o = vec4(c + (texelFetch(uGrain, (at + ivec2(uSeed)) & 63, 0).r - 0.5) * (2.6 / 255.0), 1.0);
}`;
