import * as THREE from 'three';

export const MAP_SIZE = 240;
export const WATER_LEVEL = -0.58;

// Deterministic hash & smooth 2D value noise for procedural terrain
function hash2(ix: number, iz: number): number {
  const n = Math.sin(ix * 127.1 + iz * 311.7) * 43758.5453123;
  return n - Math.floor(n);
}

function smoothstep(edge0: number, edge1: number, x: number): number {
  const t = Math.max(0, Math.min(1, (x - edge0) / (edge1 - edge0)));
  return t * t * (3 - 2 * t);
}

function noise2D(x: number, z: number): number {
  const ix = Math.floor(x);
  const iz = Math.floor(z);
  const fx = x - ix;
  const fz = z - iz;
  const ux = fx * fx * (3 - 2 * fx);
  const uz = fz * fz * (3 - 2 * fz);

  const a = hash2(ix, iz);
  const b = hash2(ix + 1, iz);
  const c = hash2(ix, iz + 1);
  const d = hash2(ix + 1, iz + 1);

  return a + (b - a) * ux + (c - a) * uz + (a - b - c + d) * ux * uz;
}

function fbm(x: number, z: number, octaves = 4): number {
  let value = 0;
  let amplitude = 0.5;
  let frequency = 1;
  for (let i = 0; i < octaves; i++) {
    value += amplitude * (noise2D(x * frequency, z * frequency) * 2 - 1);
    frequency *= 2.05;
    amplitude *= 0.5;
  }
  return value;
}

// Winding creek centerline X(z) or distance from creek spline
export function getStreamCenterZ(x: number): number {
  return 24 + Math.sin(x * 0.065) * 9.5 + Math.cos(x * 0.025) * 4.5;
}

export function getDistanceToStream(x: number, z: number): number {
  const sz = getStreamCenterZ(x);
  return Math.abs(z - sz);
}

// Distance to dirt footpaths connecting homestead, livestock pen, well, and woods
function distToSegment(px: number, pz: number, ax: number, az: number, bx: number, bz: number): number {
  const abx = bx - ax;
  const abz = bz - az;
  const lenSq = abx * abx + abz * abz;
  if (lenSq < 1e-6) return Math.hypot(px - ax, pz - az);
  const t = Math.max(0, Math.min(1, ((px - ax) * abx + (pz - az) * abz) / lenSq));
  return Math.hypot(px - (ax + t * abx), pz - (az + t * abz));
}

export function getPathFactor(x: number, z: number): number {
  const segments: [number, number, number, number][] = [
    [0, 2, 14, -4],      // Homestead to livestock pen
    [0, 2, -9, 13],      // Homestead to water well
    [-9, 13, -12, 24],   // Well to stream bridge
    [-12, 24, -18, 42],  // Bridge to southern woods
    [14, -4, 30, -22],   // Pen to timber camp
    [0, 2, -26, -18],    // Homestead to lookout ridge
  ];
  let minD = 999;
  for (const [ax, az, bx, bz] of segments) {
    const d = distToSegment(x, z, ax, az, bx, bz);
    if (d < minD) minD = d;
  }
  return 1 - smoothstep(1.1, 3.2, minD);
}

export function getTerrainHeight(x: number, z: number): number {
  const distCenter = Math.hypot(x, z);

  // Rolling base hills
  let h = fbm(x * 0.018 + 11.3, z * 0.018 - 7.1, 4) * 5.2;
  h += fbm(x * 0.045 - 3.7, z * 0.045 + 5.2, 2) * 1.1;

  // Gentle rise toward outer mountain/forest rim
  const rimFactor = smoothstep(52, 118, distCenter);
  h += rimFactor * (14.5 + fbm(x * 0.03, z * 0.03, 3) * 6.0);

  // Flatten the central Homestead & Livestock clearing around (2, 0)
  const clearingDist = Math.hypot(x - 3, z + 1);
  const clearingFlatten = 1 - smoothstep(12, 28, clearingDist);
  h *= 1 - clearingFlatten * 0.94;

  // Flatten small timber camp pad near (30, -22)
  const campDist = Math.hypot(x - 30, z + 22);
  const campFlatten = 1 - smoothstep(5, 13, campDist);
  h = THREE.MathUtils.lerp(h, 2.2, campFlatten * 0.72);

  // Lookout ridge plateau near (-28, -22)
  const ridgeDist = Math.hypot(x + 28, z + 22);
  const ridgeFlatten = 1 - smoothstep(5, 14, ridgeDist);
  h = THREE.MathUtils.lerp(h, 5.4, ridgeFlatten * 0.85);

  // Carve winding stream bed
  const streamDist = getDistanceToStream(x, z);
  const streamMask = 1 - smoothstep(2.4, 8.5, streamDist);
  // Keep stream smoothly depressed below WATER_LEVEL
  const streamBed = WATER_LEVEL - 1.05;
  h = THREE.MathUtils.lerp(h, streamBed, streamMask * 0.92);

  return h;
}

export function getTerrainSlope(x: number, z: number): number {
  const eps = 0.6;
  const hL = getTerrainHeight(x - eps, z);
  const hR = getTerrainHeight(x + eps, z);
  const hD = getTerrainHeight(x, z - eps);
  const hU = getTerrainHeight(x, z + eps);
  const dx = (hR - hL) / (2 * eps);
  const dz = (hU - hD) / (2 * eps);
  return Math.hypot(dx, dz);
}

// Exact Unity -> Roblox conversion formula documented in README_AR.md
export function unityToRoblox(x: number, y: number, z: number): [number, number, number] {
  return [
    Number((-x * 3.571).toFixed(2)),
    Number((y * 3.571).toFixed(2)),
    Number((z * 3.571).toFixed(2)),
  ];
}

export function createTerrainGeometry(segments = 192): THREE.BufferGeometry {
  const geom = new THREE.PlaneGeometry(MAP_SIZE, MAP_SIZE, segments, segments);
  geom.rotateX(-Math.PI / 2);

  const pos = geom.attributes.position as THREE.BufferAttribute;
  for (let i = 0; i < pos.count; i++) {
    const x = pos.getX(i);
    const z = pos.getZ(i);
    pos.setY(i, getTerrainHeight(x, z));
  }
  geom.computeVertexNormals();
  return geom;
}

function loadImage(src: string): Promise<HTMLImageElement | null> {
  return new Promise((resolve) => {
    const img = new Image();
    img.crossOrigin = 'anonymous';
    img.onload = () => resolve(img);
    img.onerror = () => resolve(null);
    img.src = src;
  });
}

function sampleTile(
  data: Uint8ClampedArray | null,
  w: number,
  h: number,
  u: number,
  v: number,
  fallback: [number, number, number]
): [number, number, number] {
  if (!data || w === 0 || h === 0) return fallback;
  const px = Math.abs(Math.floor(u * w)) % w;
  const py = Math.abs(Math.floor(v * h)) % h;
  const idx = (py * w + px) * 4;
  return [data[idx], data[idx + 1], data[idx + 2]];
}

export async function createTerrainAlbedoTexture(): Promise<THREE.CanvasTexture> {
  const [grassImg, dirtImg, rockImg] = await Promise.all([
    loadImage('/assets/map/textures/meadow_grass_Albedo.png'),
    loadImage('/assets/map/textures/dirt.png'),
    loadImage('/assets/map/textures/rock.png'),
  ]);

  const extractPixels = (img: HTMLImageElement | null) => {
    if (!img) return { data: null, w: 0, h: 0 };
    const c = document.createElement('canvas');
    c.width = Math.min(img.width, 256);
    c.height = Math.min(img.height, 256);
    const ctx = c.getContext('2d');
    if (!ctx) return { data: null, w: 0, h: 0 };
    ctx.drawImage(img, 0, 0, c.width, c.height);
    return { data: ctx.getImageData(0, 0, c.width, c.height).data, w: c.width, h: c.height };
  };

  const grassPx = extractPixels(grassImg);
  const dirtPx = extractPixels(dirtImg);
  const rockPx = extractPixels(rockImg);

  const res = 768;
  const canvas = document.createElement('canvas');
  canvas.width = res;
  canvas.height = res;
  const ctx = canvas.getContext('2d')!;
  const out = ctx.createImageData(res, res);
  const dst = out.data;

  const half = MAP_SIZE / 2;

  for (let py = 0; py < res; py++) {
    const worldZ = (py / (res - 1) - 0.5) * MAP_SIZE;
    for (let px = 0; px < res; px++) {
      const worldX = (px / (res - 1) - 0.5) * MAP_SIZE;

      const h = getTerrainHeight(worldX, worldZ);
      const slope = getTerrainSlope(worldX, worldZ);
      const streamDist = getDistanceToStream(worldX, worldZ);
      const pathW = getPathFactor(worldX, worldZ);

      // Tiling UVs for terrain detail textures
      const tileU = (worldX + half) * 0.14;
      const tileV = (worldZ + half) * 0.14;

      const [gr, gg, gb] = sampleTile(grassPx.data, grassPx.w, grassPx.h, tileU, tileV, [78, 118, 52]);
      const [dr, dg, db] = sampleTile(dirtPx.data, dirtPx.w, dirtPx.h, tileU * 1.15, tileV * 1.15, [122, 102, 82]);
      const [rr, rg, rb] = sampleTile(rockPx.data, rockPx.w, rockPx.h, tileU * 0.85, tileV * 0.85, [132, 138, 122]);

      // Warm dirt around footpaths, homestead yard & creek banks
      const bankW = 1 - smoothstep(2.0, 5.6, streamDist);
      const clearingYard = (1 - smoothstep(4.5, 10.5, Math.hypot(worldX, worldZ - 1.5))) * 0.45;
      const dirtWeight = Math.min(1, Math.max(pathW * 0.88, bankW * 0.92, clearingYard));

      // Rocky slopes & outer ridge crests
      const rockWeight = Math.min(1, Math.max(smoothstep(0.32, 0.72, slope), smoothstep(10.5, 18.0, h) * 0.8));

      // Macro biome tone variation so meadow looks organic and alive
      const macroVar = 0.92 + 0.16 * noise2D(worldX * 0.04 + 20, worldZ * 0.04 + 20);

      let r = gr * macroVar;
      let g = gg * macroVar;
      let b = gb * macroVar;

      // Blend dirt
      r = r * (1 - dirtWeight) + dr * 1.12 * dirtWeight;
      g = g * (1 - dirtWeight) + dg * 1.04 * dirtWeight;
      b = b * (1 - dirtWeight) + db * 0.92 * dirtWeight;

      // Blend rock
      r = r * (1 - rockWeight) + rr * 0.92 * rockWeight;
      g = g * (1 - rockWeight) + rg * 0.94 * rockWeight;
      b = b * (1 - rockWeight) + rb * 0.92 * rockWeight;

      // Darken underwater riverbed slightly for depth
      if (h < WATER_LEVEL + 0.15) {
        const wet = 1 - smoothstep(WATER_LEVEL - 0.8, WATER_LEVEL + 0.15, h);
        const shade = 1 - wet * 0.32;
        r *= shade;
        g *= shade;
        b *= shade;
      }

      const idx = (py * res + px) * 4;
      dst[idx] = Math.max(0, Math.min(255, r));
      dst[idx + 1] = Math.max(0, Math.min(255, g));
      dst[idx + 2] = Math.max(0, Math.min(255, b));
      dst[idx + 3] = 255;
    }
  }

  ctx.putImageData(out, 0, 0);
  const texture = new THREE.CanvasTexture(canvas);
  texture.colorSpace = THREE.SRGBColorSpace;
  texture.wrapS = THREE.ClampToEdgeWrapping;
  texture.wrapT = THREE.ClampToEdgeWrapping;
  texture.needsUpdate = true;
  return texture;
}
