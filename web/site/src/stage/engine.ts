// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Draws one world of the stage into the page: the floor's mirror first, then the
// picture with real edges (multisampled, high dynamic range), then the lens:
// depth of field, glow around the lights and the film grade. Everything a frame
// needs is allocated in resize(), so drawing allocates nothing.
import {
  BackSide, BoxGeometry, Color, CustomBlending, HalfFloatType, GLSL3, LinearFilter, LinearMipmapLinearFilter, Matrix4, Mesh, MeshBasicMaterial, NoBlending, NoToneMapping,
  OneFactor, OrthographicCamera, PerspectiveCamera, PlaneGeometry, PMREMGenerator, RGBAFormat, Scene, ShaderMaterial, Vector2, Vector3, Vector4, WebGLRenderer, WebGLRenderTarget, ZeroFactor,
  type IUniform, type Object3D, type ShaderMaterialParameters, type Texture,
} from 'three';
import { BLUR_F, COMMON, DOWN_F, FOCUS_F, GRADE_F, POST_V, UP_F } from './glsl';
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
  /** things that are only drawn in the picture, not in the floor's mirror */
  readonly noMirror: readonly Object3D[];
}
/** What a drawing may cost, from a strong graphics card (3) down to a weak one (0). */
export const TIERS = [
  { px: 0.75e6, dpr: 1, msaa: 0, mirror: 0.3, mm: 0, lens: false },
  { px: 1.4e6, dpr: 1.25, msaa: 2, mirror: 0.36, mm: 0, lens: false },
  { px: 2.4e6, dpr: 1.75, msaa: 4, mirror: 0.45, mm: 2, lens: true },
  { px: 4.2e6, dpr: 2, msaa: 4, mirror: 0.5, mm: 4, lens: true },
] as const;

type U = Record<string, IUniform>;
const target = (w: number, h: number, o: object = {}) => new WebGLRenderTarget(w, h, { type: HalfFloatType, format: RGBAFormat, depthBuffer: false, minFilter: LinearFilter, magFilter: LinearFilter, ...o });
const LEVELS = 6;

export class Engine {
  readonly r: WebGLRenderer;
  readonly shared: U = {
    uTime: { value: 0 }, uEnv: { value: null }, uEnvLod: { value: 5 }, uProbe: { value: new Vector3() }, uBoxMin: { value: new Vector3() }, uBoxMax: { value: new Vector3() },
    uFog: { value: new Vector4() }, uFogB: { value: new Vector4() }, uGlowDir: { value: new Vector3(0, 0, -1) }, uLight: { value: 1 }, uSpot: { value: new Vector4() },
    uBlob: { value: new Vector4(0, -9, 0, 1) }, uSpin: { value: new Vector2(1, 0) }, uMirror: { value: 0 }, uPix: { value: 0.001 }, uRefl: { value: null }, uReflSize: { value: new Vector2(1, 1) },
  };
  readonly cam = new PerspectiveCamera(30, 1, 0.08, 140);
  /** the size of the page area drawn, in CSS pixels */
  w = 1; h = 1;
  tier = 3;
  /** where the text below a picture starts, from the bottom of the window (0..1) */
  text = 0.4;
  private mcam = new PerspectiveCamera();
  private main = target(1, 1); private refl = target(1, 1);
  private down: WebGLRenderTarget[] = []; private up: WebGLRenderTarget[] = [];
  private half: WebGLRenderTarget[] = [];
  private quad: Mesh; private qs = new Scene(); private ocam = new OrthographicCamera(-1, 1, 1, -1, 0, 1);
  private flip = new Matrix4().makeScale(1, -1, 1);
  private pDown: ShaderMaterial; private pUp: ShaderMaterial; private pFocus: ShaderMaterial; private pBlur: ShaderMaterial; private pGrade: ShaderMaterial;
  private world: World | null = null;

  constructor(canvas: HTMLCanvasElement) {
    this.r = new WebGLRenderer({ canvas, antialias: false, alpha: false, stencil: false, depth: false, powerPreference: 'high-performance', failIfMajorPerformanceCaveat: true });
    this.r.toneMapping = NoToneMapping; this.r.autoClear = false; this.r.setPixelRatio(1); this.r.setClearColor(0x000000, 1);
    const post = (f: string, u: U) => new ShaderMaterial({ glslVersion: GLSL3, vertexShader: POST_V, fragmentShader: f, uniforms: u, depthTest: false, depthWrite: false, blending: NoBlending });
    const px = () => ({ value: new Vector2() }), tex = (): IUniform => ({ value: null });
    this.pDown = post(DOWN_F, { uT: tex(), uPx: px(), uFirst: { value: 0 } });
    this.pUp = post(UP_F, { uT: tex(), uB: tex(), uPx: px(), uMix: { value: 0.62 } });
    this.pFocus = post(FOCUS_F, { uT: tex(), uPx: px(), uFocus: { value: new Vector4(5, 0, 12, 0) } });
    this.pBlur = post(BLUR_F, { uT: tex(), uPx: px(), uFocus: this.pFocus.uniforms.uFocus! });
    this.pGrade = post(GRADE_F, { uT: tex(), uSoft: tex(), uBloom: tex(), uTime: this.shared.uTime!, uLens: { value: 0 }, uBloomK: { value: 0.06 }, uExpo: { value: 1 }, uVig: { value: 0.4 }, uPunch: { value: 1.6 }, uText: { value: 0.4 }, uFade: { value: 0 }, uPage: { value: new Color('#070c17').convertLinearToSRGB() }, uShade: { value: new Vector4() }, uAspect: { value: 1 } });
    this.quad = new Mesh(new PlaneGeometry(2, 2), this.pGrade); this.quad.frustumCulled = false; this.qs.add(this.quad);
  }

  /** A material that shares the room, the haze and the clock with everything else. */
  material(v: string, f: string, u: U = {}, o: ShaderMaterialParameters = {}) {
    return new ShaderMaterial({ glslVersion: GLSL3, vertexShader: v, fragmentShader: COMMON + f, uniforms: { ...this.shared, ...u }, ...o });
  }
  /** Light added to the picture; the distance stored for the lens stays as it was. */
  static readonly glowing: ShaderMaterialParameters = { transparent: true, depthWrite: false, blending: CustomBlending, blendSrc: OneFactor, blendDst: OneFactor, blendSrcAlpha: ZeroFactor, blendDstAlpha: OneFactor };

  /** Light of a room from boxes that glow, filtered for every roughness. */
  room(probe: V3, wall: readonly [number, number, number], size: V3, centre: V3, lights: readonly (readonly [size: V3, at: V3, colour: V3])[]) {
    const s = new Scene();
    const add = (sz: V3, at: V3, c: V3, inside = false) => { const m = new Mesh(new BoxGeometry(...sz), new MeshBasicMaterial({ color: new Color(...c), ...(inside ? { side: BackSide } : {}) })); m.position.set(...at); s.add(m); };
    add(size, centre, wall, true);
    lights.forEach(([sz, at, c]) => add(sz, at, c));
    const p = new PMREMGenerator(this.r), rt = p.fromScene(s, 0.008, 0.1, 200, { position: new Vector3(...probe) });
    p.dispose();
    s.traverse((o) => { if (o instanceof Mesh) { o.geometry.dispose(); (o.material as MeshBasicMaterial).dispose(); } });
    return { tex: rt.texture, lod: Math.log2(rt.width) - 3 };
  }

  resize(w: number, h: number, dpr: number) {
    const T = TIERS[this.tier]!, k = Math.min(dpr, T.dpr, Math.sqrt(T.px / (w * h)));
    const W = Math.max(2, Math.round(w * k)), H = Math.max(2, Math.round(h * k));
    this.w = w; this.h = h;
    this.r.setSize(W, H, false);
    [this.main, this.refl, ...this.down, ...this.up, ...this.half].forEach((t) => t.dispose());
    this.main = target(W, H, { samples: T.msaa, depthBuffer: true });
    this.refl = target(Math.round(W * T.mirror), Math.round(H * T.mirror), { samples: T.mm, depthBuffer: true, generateMipmaps: true, minFilter: LinearMipmapLinearFilter });
    this.shared.uRefl!.value = this.refl.texture; this.shared.uReflSize!.value.set(this.refl.width, this.refl.height);
    this.down = []; this.up = [];
    for (let i = 0, a = W, b = H; i < LEVELS; i++) { a = Math.max(2, a >> 1); b = Math.max(2, b >> 1); this.down.push(target(a, b)); this.up.push(target(a, b)); }
    this.half = T.lens ? [target(W >> 1, H >> 1), target(W >> 1, H >> 1)] : [];
    this.pGrade.uniforms.uAspect!.value = W / H;
  }

  use(w: World) {
    if (this.world === w) return;
    this.world = w; this.spin(0);
    const s = this.shared, L = w.look;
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
    (this.pFocus.uniforms.uFocus!.value as Vector4).set(Math.max(0.2, v.d + v.focus), v.blur * 1.5, 0.0125 * this.main.height * 0.5, 0);
  }

  /** `shade`: how much the picture falls off to the left, right, bottom, top (behind text). */
  draw(w: World, t: number, fade: number, shade: readonly [number, number, number, number]) {
    const { r, cam, mcam, shared: u, main, refl } = this;
    this.use(w); u.uTime!.value = t;
    // the floor's mirror: the same camera, below the floor
    const px = (2 * Math.tan((cam.fov * Math.PI) / 360)) / main.height;
    mcam.matrixAutoUpdate = false; mcam.matrixWorldAutoUpdate = false;
    mcam.matrixWorld.copy(this.flip).multiply(cam.matrixWorld).multiply(this.flip); mcam.matrixWorldInverse.copy(mcam.matrixWorld).invert(); mcam.matrix.copy(mcam.matrixWorld);
    mcam.projectionMatrix.copy(cam.projectionMatrix); mcam.projectionMatrix.elements[9]! *= -1; mcam.projectionMatrixInverse.copy(mcam.projectionMatrix).invert();
    const seen = w.noMirror.map((o) => o.visible);
    w.noMirror.forEach((o) => { o.visible = false; });
    u.uMirror!.value = 1; u.uPix!.value = (px * main.height) / refl.height;
    r.setRenderTarget(refl); r.clear(); r.render(w.scene, mcam);
    w.noMirror.forEach((o, i) => { o.visible = seen[i]!; });
    u.uMirror!.value = 0; u.uPix!.value = px;
    r.setRenderTarget(main); r.clear(); r.render(w.scene, cam);
    // the lens
    const g = this.pGrade.uniforms, lens = this.half.length > 0 && this.pFocus.uniforms.uFocus!.value.y > 0.01;
    if (lens) {
      this.pFocus.uniforms.uT!.value = main.texture; this.pFocus.uniforms.uPx!.value.set(1 / main.width, 1 / main.height); this.pass(this.pFocus, this.half[0]!);
      this.pBlur.uniforms.uT!.value = this.half[0]!.texture; this.pBlur.uniforms.uPx!.value.set(1 / this.half[0]!.width, 1 / this.half[0]!.height); this.pass(this.pBlur, this.half[1]!);
      g.uSoft!.value = this.half[1]!.texture;
    }
    g.uLens!.value = lens ? 1 : 0;
    let src: WebGLRenderTarget = main;
    this.down.forEach((d, i) => { const q = this.pDown.uniforms; q.uT!.value = src.texture; q.uPx!.value.set(1 / src.width, 1 / src.height); q.uFirst!.value = i ? 0 : 1; this.pass(this.pDown, d); src = d; });
    for (let i = LEVELS - 2; i >= 0; i--) { const q = this.pUp.uniforms; q.uT!.value = src.texture; q.uB!.value = this.down[i]!.texture; q.uPx!.value.set(1 / src.width, 1 / src.height); this.pass(this.pUp, this.up[i]!); src = this.up[i]!; }
    g.uT!.value = main.texture; g.uBloom!.value = src.texture; g.uFade!.value = fade; g.uShade!.value.set(...shade); g.uText!.value = this.text;
    this.pass(this.pGrade, null);
  }
  private pass(m: ShaderMaterial, to: WebGLRenderTarget | null) { this.quad.material = m; this.r.setRenderTarget(to); this.r.render(this.qs, this.ocam); }

  /** Where a point of the set is in the page area, in CSS pixels; `z` > 1 means behind the camera. */
  project(p: Vector3, out: Vector3) {
    out.copy(p).project(this.cam);
    out.set(((out.x + 1) / 2) * this.w, ((1 - out.y) / 2) * this.h, out.z);
    return out;
  }

  /** Compiles what a world needs without holding up the page. */
  async prepare(w: World) {
    this.use(w); this.r.setRenderTarget(this.main);
    await this.r.compileAsync(w.scene, this.cam);
    this.r.setRenderTarget(null);
  }

  dispose() {
    [this.main, this.refl, ...this.down, ...this.up, ...this.half].forEach((t) => t.dispose());
    this.r.dispose(); this.r.forceContextLoss();
  }
}
