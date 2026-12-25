// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Draws one world of the stage into the page: the floor's mirror first, then the
// picture (high dynamic range) and the lens in front of it. A frame draws only
// some of the points of the finished picture, every time others; together with
// what the frames before have gathered, moved to where things are now, they make
// a picture finer and smoother than any single frame. Glow around the lights and
// the film grade come last. Everything a frame needs is allocated in resize(), so
// drawing allocates nothing.
import {
  BackSide, BoxGeometry, Color, CustomBlending, HalfFloatType, GLSL3, LinearFilter, LinearMipmapLinearFilter, Matrix4, Mesh, MeshBasicMaterial, NearestFilter, NoBlending, NoToneMapping, OneFactor, OneMinusSrcAlphaFactor, OrthographicCamera, PerspectiveCamera,
  type Object3D, PlaneGeometry, PMREMGenerator, RGBAFormat, RGBFormat, RGFormat, Scene, ShaderMaterial, UnsignedInt101111Type, Vector2, Vector3, Vector4, WebGLRenderer, WebGLRenderTarget, ZeroFactor,
  type IUniform, type ShaderMaterialParameters, type Texture,
} from 'three';
import { AROUND_F, BLUR_F, COMMON, DOWN_F, FOCUS_F, GRADE_F, GRADE_V, KEEP_F, LENS_F, PART_V, POST_V, TRAIL_F, UP_F } from './glsl';
import { TONE, grain, noiseTile, tone } from './tables';
import type { View, V3 } from './shots';

export interface Look {
  /** haze: colour, density */
  fog: readonly [number, number, number, number];
  /** haze towards the far light: colour, how fast it thins with height */
  glow: readonly [number, number, number, number];
  glowDir: V3;
  /** the room the reflections come from: two corners and the point they were taken at */
  room: readonly [V3, V3, V3];
  expo: number;
}
export interface World {
  readonly scene: Scene;
  readonly look: Look;
  readonly env: { tex: Texture; lod: number };
  /** things that move by themselves, each with a material of its own */
  readonly movers: readonly Mesh[];
  /** Called once the cameras of a picture stand: what each of them sees, and the size of a pixel one metre away;
   *  `fine`: of the finest detail that the frames together can show. */
  arrange?(picture: PerspectiveCamera, pix: number, fine: number, mirror: PerspectiveCamera, mirrorPix: number, tier: number): void;
}
/** Layers for things that only the picture shows, or only the floor's mirror. */
export const ONLY = { picture: 1, mirror: 2 } as const;
/** What a drawing may cost, from a weak graphics card (0) to a strong one (3): the most pixels of the finished
 *  picture and of one frame, finished pixels for one of the page, size of the floor's mirror, points of the lens,
 *  the finest detail worth drawing in finished pixels. */
export const TIERS = [
  { all: 2.3e6, px: 0.8e6, dpr: 1.25, mirror: 0.4, taps: 10, fine: 0.85 },
  { all: 3.4e6, px: 1.3e6, dpr: 1.5, mirror: 0.42, taps: 12, fine: 0.75 },
  { all: 4.4e6, px: 2.2e6, dpr: 2, mirror: 0.45, taps: 16, fine: 0.62 },
  { all: 5.6e6, px: 4.4e6, dpr: 2, mirror: 0.5, taps: 24, fine: 0.62 },
] as const;
/** Where frame n takes its samples inside a pixel: evenly spread however many frames there are (Halton 2 and 3). */
const spread = (n: number, b: number) => { let f = 1, r = 0; for (; n > 0; n = Math.floor(n / b)) { f /= b; r += f * (n % b); } return r - 0.5; };
const SHIFT = Array.from({ length: 16 }, (_, i) => [spread(i + 1, 2), spread(i + 1, 3)] as const);

/** What a frame costs even if it draws hardly a point, as a part of a whole one: the finished picture, the mirror, the glow. */
const FIXED = 0.56;
/** While the camera moves a frame is to take no longer than this (ms): with the page around it that makes sixty a second. */
export const IN_TIME = 11.5;
/** How long the graphics card works on a picture, where the browser tells it (Chrome and Edge do). The
 *  answer comes some frames later; waiting for it would cost more than the picture. */
class Meter {
  /** milliseconds, the middle of the last pictures; 0 while unknown */
  ms = 0;
  /** what they would have been, had every frame filled the whole of its targets */
  full = 0;
  private x: { TIME_ELAPSED_EXT: number; GPU_DISJOINT_EXT: number } | null;
  private free: WebGLQuery[] = []; private asked: { q: WebGLQuery; k: number }[] = []; private last: { ms: number; full: number }[] = []; private on: { q: WebGLQuery; k: number } | null = null;
  constructor(private gl: WebGL2RenderingContext) { this.x = gl.getExtension('EXT_disjoint_timer_query_webgl2'); }
  /** `k`: how much of the width and height of its targets the frame fills. */
  start(k: number) {
    const { gl, x } = this;
    if (!x || this.asked.length > 4) return;
    const q = this.free.pop() ?? gl.createQuery(); if (q) { this.on = { q, k }; gl.beginQuery(x.TIME_ELAPSED_EXT, q); }
  }
  stop() {
    const { gl, x } = this;
    if (!x) return;
    if (this.on) { gl.endQuery(x.TIME_ELAPSED_EXT); this.asked.push(this.on); this.on = null; }
    const wrong = gl.getParameter(x.GPU_DISJOINT_EXT) as boolean;
    while (this.asked.length && gl.getQueryParameter(this.asked[0]!.q, gl.QUERY_RESULT_AVAILABLE)) {
      const { q, k } = this.asked.shift()!, ms = (gl.getQueryParameter(q, gl.QUERY_RESULT) as number) / 1e6; this.free.push(q);
      if (wrong || !(ms > 0)) continue;
      this.last.push({ ms, full: ms / (FIXED + (1 - FIXED) * k * k) }); if (this.last.length > 9) this.last.shift();
      const middle = (of: 'ms' | 'full') => this.last.map((l) => l[of]).sort((a, b) => a - b)[this.last.length >> 1]!;
      if (this.last.length > 4) { this.ms = middle('ms'); this.full = middle('full'); }
    }
  }
  /** What was measured says nothing about what comes now. */
  forget() { this.ms = this.full = 0; this.last = []; }
}

type U = Record<string, IUniform>;
const target = (w: number, h: number, o: object = {}) => new WebGLRenderTarget(w, h, { type: HalfFloatType, format: RGBAFormat, depthBuffer: false, minFilter: LinearFilter, magFilter: LinearFilter, ...o });
const LEVELS = 5;

export class Engine {
  readonly r: WebGLRenderer; readonly meter: Meter;
  /** how long a frame may take while the camera moves */
  time = IN_TIME;
  readonly shared: U = {
    uTime: { value: 0 }, uEnv: { value: null }, uEnvLod: { value: 5 }, uProbe: { value: new Vector3() }, uBoxMin: { value: new Vector3() }, uBoxMax: { value: new Vector3() },
    uFog: { value: new Vector4() }, uFogB: { value: new Vector4() }, uGlowDir: { value: new Vector3(0, 0, -1) }, uLight: { value: 1 }, uSpot: { value: new Vector4() },
    uBlob: { value: new Vector4(0, -9, 0, 1) }, uSpin: { value: new Vector2(1, 0) }, uMirror: { value: 0 }, uView: { value: new Matrix4() }, uRefl: { value: null }, uReflSize: { value: new Vector4(1, 1, 0, 0) },
    uGrid: { value: new Vector4(1, 1, 0, 0) }, uFine: { value: new Vector2(1, 0) }, uWas: { value: new Matrix4() }, uNoise: { value: noiseTile() },
  };
  readonly cam = new PerspectiveCamera(30, 1, 0.08, 140);
  /** the size of the page area drawn, in CSS pixels */
  w = 1; h = 1;
  tier = 3;
  /** how much of the width and height of its targets a frame fills: all while the picture rests, less while it moves and the card is slow */
  k = 1;
  /** how much crisper edges are made; not at all (`crisp` 0) while the picture moves, nobody would see it and it takes time */
  private sharp = 0.65; private crisp = 1;
  /** where the text below a picture starts, from the bottom of the window (0..1) */
  text = 0.4;
  private mcam = new PerspectiveCamera();
  private main = target(1, 1); private refl = target(1, 1); private soft = target(1, 1); private trail = target(1, 1); private near = target(1, 1);
  /** the finished picture and the one before it */
  private kept = [target(1, 1), target(1, 1)] as [WebGLRenderTarget, WebGLRenderTarget];
  private n = 0; private last = 0; private fresh = true; private now = new Matrix4(); private before = new Matrix4(); private m = new Matrix4();
  private down: WebGLRenderTarget[] = []; private up: WebGLRenderTarget[] = [];
  private half: WebGLRenderTarget[] = [];
  /** light without a fourth channel takes half the space, where the graphics card can draw into it */
  private light3: object;
  private quad: Mesh; private plain = new PlaneGeometry(2, 2); private fine = new PlaneGeometry(2, 2, 24, 16); private qs = new Scene(); private ocam = new OrthographicCamera(-1, 1, 1, -1, 0, 1);
  private flip = new Matrix4().makeScale(1, -1, 1);
  private pDown: ShaderMaterial; private pUp: ShaderMaterial; private pFocus: ShaderMaterial; private pBlur: ShaderMaterial; private pLens: ShaderMaterial; private pTrail: ShaderMaterial; private pAround: ShaderMaterial; private pKeep: ShaderMaterial; private pGrade: ShaderMaterial;
  private world: World | null = null;
  private get defines(): Record<string, string> { return this.day ? { DAY: '' } : {}; }
  private filter: PMREMGenerator | null = null; private speck = target(1, 1, { count: 2, depthBuffer: true });

  /** `day`: the set stands in a light room, for the light theme of the page. */
  constructor(canvas: HTMLCanvasElement, context: WebGL2RenderingContext, readonly day = false) {
    this.r = new WebGLRenderer({ canvas, context, antialias: false, alpha: false, stencil: false, depth: false });
    this.meter = new Meter(context);
    this.cam.layers.enable(ONLY.picture); this.mcam.layers.enable(ONLY.mirror);
    this.r.toneMapping = NoToneMapping; this.r.autoClear = false; this.r.setPixelRatio(1); this.r.setClearColor(0x000000, 1);
    this.light3 = context.getExtension('EXT_color_buffer_float') ? { type: UnsignedInt101111Type, format: RGBFormat } : {};
    const uPart = { value: new Vector4(1, 1, 1, 1) }, uIn = this.shared.uGrid!, uOut = { value: new Vector4() }, uKeep = { value: new Vector3(9, 26, 1) };
    const post = (f: string, u: U, v = POST_V) => new ShaderMaterial({ glslVersion: GLSL3, vertexShader: v, fragmentShader: f, uniforms: u, defines: this.defines, depthTest: false, depthWrite: false, blending: NoBlending });
    const px = () => ({ value: new Vector2() }), tex = (): IUniform => ({ value: null });
    this.pDown = post(DOWN_F, { uT: tex(), uPx: px(), uFirst: { value: 0 } });
    this.pUp = post(UP_F, { uT: tex(), uB: tex(), uPx: px(), uMix: { value: 0.62 } });
    this.pFocus = post(FOCUS_F, { uPart, uT: tex(), uPx: px(), uFocus: { value: new Vector4(5, 0, 12, 0) } }, PART_V);
    this.pBlur = post(BLUR_F, { uPart, uT: tex(), uPx: px(), uFocus: this.pFocus.uniforms.uFocus!, uTaps: { value: 12 }, uTurn: { value: 0 } }, PART_V);
    this.pLens = post(LENS_F, { uPart, uT: tex(), uSoft: tex(), uOn: { value: 1 } }, PART_V);
    this.pTrail = post(TRAIL_F, { uPart, uIn, uT: tex(), uHalf: tex(), uMove: tex(), uShut: px() }, PART_V);
    this.pAround = post(AROUND_F, { uT: tex(), uMove: tex(), uIn, uOut, uKeep });
    this.pKeep = post(KEEP_F, { uNow: tex(), uMove: tex(), uPast: tex(), uIn, uOut, uKeep, uNear: { value: new Vector3() } });
    const { size: n, floor, stops } = TONE, step = (n - 1) / n / stops;
    this.pGrade = post(GRADE_F, { uT: tex(), uBloom: tex(), uGrain: { value: grain() }, uTone: { value: tone(day) }, uScale: { value: new Vector3(floor, step, 0.5 / n - Math.log2(floor) * step) }, uPx: px(), uSeed: px(), uSharp: { value: 0.6 }, uBloomK: { value: day ? 0.012 : 0.045 }, uExpo: { value: 1 }, uVig: { value: day ? 0 : 0.4 }, uText: { value: 0.4 }, uFade: { value: 0 }, uPage: { value: new Color(day ? '#f7f9fd' : '#070c17').convertLinearToSRGB() }, uShade: { value: new Vector4() } }, GRADE_V);
    this.quad = new Mesh(this.plain, this.pGrade); this.quad.frustumCulled = false; this.qs.add(this.quad);
  }

  /** A material that shares the room, the haze and the clock with everything else. */
  material(v: string, f: string, u: U = {}, o: ShaderMaterialParameters = {}) {
    return new ShaderMaterial({ glslVersion: GLSL3, vertexShader: v, fragmentShader: COMMON + f, uniforms: { ...this.shared, uMoved: { value: new Matrix4() }, ...u }, ...o, defines: { ...this.defines, ...o.defines } });
  }
  /** Light added to the picture; the distance stored for the lens stays as it was. */
  static readonly glowing: ShaderMaterialParameters = { transparent: true, depthWrite: false, blending: CustomBlending, blendSrc: OneFactor, blendDst: OneMinusSrcAlphaFactor, blendSrcAlpha: ZeroFactor, blendDstAlpha: OneFactor };

  /** Light of a room from boxes that glow, filtered for every roughness. */
  room(probe: V3, wall: readonly [number, number, number], size: V3, centre: V3, lights: readonly (readonly [size: V3, at: V3, colour: V3])[]) {
    const s = new Scene();
    const add = (sz: V3, at: V3, c: V3, inside = false) => { const m = new Mesh(new BoxGeometry(...sz), new MeshBasicMaterial({ color: new Color(...c), ...(inside ? { side: BackSide } : {}) })); m.position.set(...at); s.add(m); };
    add(size, centre, wall, true);
    lights.forEach(([sz, at, c]) => add(sz, at, c));
    const rt = (this.filter ??= new PMREMGenerator(this.r)).fromScene(s, 0.008, 0.1, 200, { position: new Vector3(...probe) });
    s.traverse((o) => { if (o instanceof Mesh) { o.geometry.dispose(); (o.material as MeshBasicMaterial).dispose(); } });
    return { tex: rt.texture, lod: Math.log2(rt.width) - 3 };
  }

  resize(w: number, h: number, dpr: number) {
    const T = TIERS[this.tier]!, k = Math.min(dpr, T.dpr, Math.sqrt(T.all / (w * h)));
    const W = Math.max(2, Math.round(w * k)), H = Math.max(2, Math.round(h * k)), f = Math.min(1, Math.sqrt(T.px / (W * H)));
    const A = Math.max(1, Math.round((W * f) / 2)) * 2, B = Math.max(1, Math.round((H * f) / 2)) * 2, a = A / 2, b = B / 2;
    this.w = w; this.h = h; this.meter.forget();
    [this.main, this.refl, this.soft, this.trail, this.near, ...this.half].forEach((t) => t.dispose());
    this.main = target(A, B, { count: 2, depthBuffer: true }); this.main.textures[1]!.format = RGFormat;
    this.soft = target(A, B); this.trail = target(A, B); this.near = target(A, B, { count: 2 }); this.half = [target(a, b), target(a, b, { count: 2 })];
    this.near.textures[1]!.minFilter = this.near.textures[1]!.magFilter = NearestFilter;
    // from here on a frame fills only a part of them
    for (const t of [this.main, this.soft, this.trail, this.near, ...this.half]) t.scissorTest = true;
    // the mirror has no use for movement, but with the same outputs the browser need not compile every shader twice
    this.refl = target(Math.round(A * T.mirror), Math.round(B * T.mirror), { count: 2, depthBuffer: true, generateMipmaps: true, minFilter: LinearMipmapLinearFilter });
    const [, spare] = this.refl.textures; spare!.format = RGFormat; spare!.generateMipmaps = false; spare!.minFilter = LinearFilter;
    this.shared.uRefl!.value = this.refl.texture; this.pBlur.uniforms.uTaps!.value = T.taps;
    this.sharp = 0.65 + 0.65 * (1 - f);
    if (this.kept[0].width === W && this.kept[0].height === H) return;  // only the frames change: the picture goes on
    this.r.setSize(W, H, false); this.fresh = true;
    [...this.kept, ...this.down, ...this.up].forEach((t) => t.dispose());
    this.kept = [target(W, H), target(W, H)]; this.down = []; this.up = [];
    for (let i = 0, x = W >> 1, y = H >> 1; i < LEVELS; i++) { x = Math.max(2, x >> 1); y = Math.max(2, y >> 1); this.down.push(target(x, y, this.light3)); this.up.push(target(x, y, this.light3)); }
    this.pKeep.uniforms.uOut!.value.set(W, H, 1 / W, 1 / H); this.pGrade.uniforms.uPx!.value.set(1 / W, 1 / H);
  }
  /** The next picture has nothing to do with the last one. */
  cut() { this.fresh = true; }

  use(w: World) {
    if (this.world === w) return;
    this.world = w; this.cut(); w.scene.matrixWorldAutoUpdate = false; this.light();
  }
  /** The light of the room that is shown. */
  light() {
    const w = this.world;
    if (!w) return;
    const s = this.shared, L = w.look; this.spin(0);
    s.uEnv!.value = w.env.tex; s.uEnvLod!.value = w.env.lod;
    s.uBoxMin!.value.set(...L.room[0]); s.uBoxMax!.value.set(...L.room[1]); s.uProbe!.value.set(...L.room[2]);
    s.uFog!.value.set(...L.fog); s.uFogB!.value.set(...L.glow); s.uGlowDir!.value.set(...L.glowDir).normalize();
    this.pGrade.uniforms.uExpo!.value = L.expo;
  }

  /** Turns the lights of the room around the set (radians). */
  spin(a: number) { (this.shared.uSpin!.value as Vector2).set(Math.cos(a), Math.sin(a)); }
  /** Moves the room along with the place in it that is shown. */
  around(x: number) {
    const s = this.shared, [a, b, c] = this.world!.look.room;
    s.uBoxMin!.value.x = a[0] + x; s.uBoxMax!.value.x = b[0] + x; s.uProbe!.value.x = c[0] + x;
  }

  look(v: View) {
    const c = this.cam, e = (v.el * Math.PI) / 180, a = (v.az * Math.PI) / 180;
    c.position.set(v.at[0] + v.d * Math.cos(e) * Math.sin(a), v.at[1] + v.d * Math.sin(e), v.at[2] + v.d * Math.cos(e) * Math.cos(a));
    c.lookAt(...v.at); c.fov = v.fov; c.aspect = this.w / this.h; c.updateProjectionMatrix();
    c.projectionMatrix.elements[8] = v.sx; c.projectionMatrix.elements[9] = v.sy; c.projectionMatrixInverse.copy(c.projectionMatrix).invert(); c.updateMatrixWorld(true);
    (this.pFocus.uniforms.uFocus!.value as Vector4).set(Math.max(0.2, v.d + v.focus), v.blur * 0.8, 0, 0);
  }

  /** `shade`: how much the picture falls off to the left, right, bottom, top (behind text). */
  draw(w: World, t: number, fade: number, shade: readonly [number, number, number, number]) {
    const { r, cam, mcam, shared: u, main, refl, soft, trail, near } = this;
    this.use(w); u.uTime!.value = t;
    // where the camera and the moving things were in the last picture
    w.scene.updateMatrixWorld(); this.now.multiplyMatrices(cam.projectionMatrix, cam.matrixWorldInverse);
    (u.uWas!.value as Matrix4).copy(this.fresh ? this.now : this.before);
    let turn = 0; if (!this.fresh) for (let i = 0; i < 16; i++) turn += Math.abs(this.now.elements[i]! - this.before.elements[i]!);
    this.before.copy(this.now); const dt = t - this.last, moves = turn > 0.02; this.last = t;
    // while the camera moves the frames have to come in time: a slow card then draws fewer points, which nobody
    // sees in the movement; the finished picture keeps its size
    const { full } = this.meter, most = moves && full ? Math.sqrt(Math.min(1, Math.max(0.45, (this.time / full - FIXED) / (1 - FIXED)))) : 1;
    this.k = most < this.k ? most : this.k + (most - this.k) * 0.2;
    const part = this.pLens.uniforms.uPart!.value as Vector4, focus = this.pFocus.uniforms.uFocus!.value as Vector4, [half, half2] = this.half as [WebGLRenderTarget, WebGLRenderTarget];
    const W = Math.round(half.width * this.k) * 2, H = Math.round(half.height * this.k) * 2, f = W / this.kept[0].width;
    part.set(W / main.width, H / main.height, 0, 0); part.z = part.x - 0.5 / half.width; part.w = part.y - 0.5 / half.height; focus.z = 0.0125 * H * 0.5;
    for (const q of [main, soft, trail, near]) { q.viewport.set(0, 0, W, H); q.scissor.set(0, 0, W, H); }
    for (const q of [half, half2]) { q.viewport.set(0, 0, W / 2, H / 2); q.scissor.set(0, 0, W / 2, H / 2); }
    (this.pKeep.uniforms.uNear!.value as Vector3).set(0.73 / (f * f), 1 / main.width, 1 / main.height);
    this.meter.start(this.k);
    for (const o of w.movers) {
      const was = (o.userData.was ??= o.matrixWorld.clone()) as Matrix4, to = (o.material as ShaderMaterial).uniforms.uMoved!.value as Matrix4;
      if (this.fresh) to.identity(); else to.multiplyMatrices(was, this.m.copy(o.matrixWorld).invert());
      was.copy(o.matrixWorld);
    }
    const [x, y] = SHIFT[this.n % SHIFT.length]!, [mx, my] = SHIFT[(this.n * 5 + 3) % SHIFT.length]!, grid = u.uGrid!.value as Vector4, fine = u.uFine!.value as Vector2;
    // the floor's mirror: the same camera, below the floor
    const px = (2 * Math.tan((cam.fov * Math.PI) / 360)) / main.height, view = u.uView!.value as Matrix4;
    mcam.matrixAutoUpdate = false; mcam.matrixWorldAutoUpdate = false;
    mcam.matrixWorld.copy(this.flip).multiply(cam.matrixWorld).multiply(this.flip); mcam.matrixWorldInverse.copy(mcam.matrixWorld).invert(); mcam.matrix.copy(mcam.matrixWorld);
    mcam.projectionMatrix.copy(cam.projectionMatrix); mcam.projectionMatrix.elements[9]! *= -1; mcam.projectionMatrixInverse.copy(mcam.projectionMatrix).invert();
    const mpx = (px * main.height) / refl.height;
    w.arrange?.(cam, px, ((px * main.width) / this.kept[0].width) * TIERS[this.tier]!.fine, mcam, mpx, this.tier);
    const shift = (c: PerspectiveCamera, dx: number, dy: number, w: number, h: number) => { const e = c.projectionMatrix.elements; e[8]! -= (2 * dx) / w; e[9]! -= (2 * dy) / h; view.multiplyMatrices(c.projectionMatrix, c.matrixWorldInverse); };
    u.uMirror!.value = 1; grid.set(refl.width, refl.height, mx, my); fine.set(1, 0);
    shift(mcam, mx, my, refl.width, refl.height); (u.uReflSize!.value as Vector4).set(refl.width, refl.height, mx, my);
    r.setRenderTarget(refl); r.clear(); r.render(w.scene, mcam);
    u.uMirror!.value = 0; grid.set(W, H, x, y); fine.set(f, Math.log2(f) - 0.25);
    shift(cam, x, y, W, H);
    r.setRenderTarget(main); r.clear(); r.render(w.scene, cam);
    shift(cam, -x, -y, W, H);
    // the lens
    const src = main.textures[0]!, l = this.pLens.uniforms, blur = focus.y > 0.01;
    if (blur || moves) {
      this.pFocus.uniforms.uT!.value = src; this.pFocus.uniforms.uPx!.value.set(1 / main.width, 1 / main.height); this.pass(this.pFocus, half);
      const q = this.pBlur.uniforms; q.uT!.value = half.texture; q.uPx!.value.set(1 / half.width, 1 / half.height); q.uTurn!.value = (this.n % 8) * 0.7854 * 1.3; this.pass(this.pBlur, half2); l.uSoft!.value = half2.texture;
    }
    l.uT!.value = src; l.uOn!.value = blur ? 1 : 0; this.pass(this.pLens, soft);
    // the camera moves: what it sees is drawn out along the way
    let seen = soft; const m = this.pTrail.uniforms;
    if (moves) { m.uT!.value = soft.texture; m.uHalf!.value = half2.textures[1]; m.uMove!.value = main.textures[1]; m.uShut!.value.set(Math.min(0.6, Math.max(0.3, 0.005 / Math.max(dt, 0.001))), (this.n % 64) * 5.588238); this.pass(this.pTrail, trail); seen = trail; }
    // what this frame has seen joins the picture
    this.pAround.uniforms.uT!.value = seen.texture; this.pAround.uniforms.uMove!.value = main.textures[1]; this.pass(this.pAround, near);
    const p = this.pKeep.uniforms, done = this.kept[this.n % 2]!;
    p.uNow!.value = near.textures[0]; p.uMove!.value = near.textures[1]; p.uPast!.value = this.kept[(this.n + 1) % 2]!.texture; (p.uKeep!.value as Vector3).z = this.fresh ? 0 : 1;
    this.pass(this.pKeep, done); this.fresh = false; this.n++;
    // the glow and the grade
    const g = this.pGrade.uniforms; let from: WebGLRenderTarget = done;
    this.crisp = moves && this.meter.full > this.time ? 0 : this.crisp + (1 - this.crisp) * 0.2; g.uSharp!.value = this.sharp * this.crisp;
    this.down.forEach((d, i) => { const q = this.pDown.uniforms; q.uT!.value = from.texture; q.uPx!.value.set(1 / from.width, 1 / from.height); q.uFirst!.value = i ? 0 : 1; this.pass(this.pDown, d); from = d; });
    for (let i = LEVELS - 2; i >= 0; i--) { const q = this.pUp.uniforms; q.uT!.value = from.texture; q.uB!.value = this.down[i]!.texture; q.uPx!.value.set(1 / from.width, 1 / from.height); this.pass(this.pUp, this.up[i]!); from = this.up[i]!; }
    g.uT!.value = done.texture; g.uBloom!.value = from.texture; g.uFade!.value = fade; g.uShade!.value.set(...shade); g.uText!.value = this.text; g.uSeed!.value.set((this.n * 37) % 64, (this.n * 23) % 64);
    this.pass(this.pGrade, null); this.meter.stop();
  }
  private pass(m: ShaderMaterial, to: WebGLRenderTarget | null) { this.quad.material = m; this.quad.geometry = m === this.pGrade ? this.fine : this.plain; this.r.setRenderTarget(to); this.r.render(this.qs, this.ocam); }

  /** Where a point of the set is in the page area, in CSS pixels; `z` > 1 means behind the camera. */
  project(p: Vector3, out: Vector3) {
    out.copy(p).project(this.cam);
    out.set(((out.x + 1) / 2) * this.w, ((1 - out.y) / 2) * this.h, out.z);
    return out;
  }

  /** Compiles what a world needs without holding up the page. */
  async prepare(w: World) {
    this.r.setRenderTarget(this.speck);
    const done = this.r.compileAsync(w.scene, this.cam);
    this.r.setRenderTarget(null); await done;
  }
  /** The graphics card fetches and sets up a thing when it draws it for the first time: do that now, out of sight,
   *  and not in the middle of a movement. */
  warm(o: Object3D) {
    const back: (() => void)[] = [];
    o.traverse((m) => { const { visible, frustumCulled } = m; back.push(() => { m.visible = visible; m.frustumCulled = frustumCulled; }); m.visible = true; m.frustumCulled = false; });
    this.r.setRenderTarget(this.speck); this.r.render(o as Scene, this.cam); this.r.setRenderTarget(null); back.forEach((f) => f());
  }
  /** What only a moving picture needs. */
  warmTrail() { for (const k of ['uT', 'uHalf', 'uMove']) this.pTrail.uniforms[k]!.value = this.soft.texture; this.pass(this.pTrail, this.trail); }

  dispose() {
    this.filter?.dispose(); [this.speck, this.main, this.refl, this.soft, this.trail, this.near, ...this.kept, ...this.down, ...this.up, ...this.half].forEach((t) => t.dispose());
    this.r.dispose(); this.r.forceContextLoss();
  }
}
