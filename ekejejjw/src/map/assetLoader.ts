import * as THREE from 'three';
import { OBJLoader } from 'three/addons/loaders/OBJLoader.js';

export class MapAssetCache {
  private objLoader: OBJLoader;
  private textureLoader: THREE.TextureLoader;
  private geometryCache = new Map<string, THREE.BufferGeometry>();
  private textureCache = new Map<string, THREE.Texture>();
  private materialCache = new Map<string, THREE.Material>();
  private maxAnisotropy: number;

  constructor(manager: THREE.LoadingManager, maxAnisotropy: number) {
    this.objLoader = new OBJLoader(manager);
    this.textureLoader = new THREE.TextureLoader(manager);
    this.maxAnisotropy = maxAnisotropy;
  }

  async loadGeometry(meshFile: string): Promise<THREE.BufferGeometry> {
    const cached = this.geometryCache.get(meshFile);
    if (cached) return cached;

    const group = await this.objLoader.loadAsync(`/assets/map/meshes/${meshFile}`);
    let foundGeom: THREE.BufferGeometry | null = null;
    group.traverse((child) => {
      if (!foundGeom && (child as THREE.Mesh).isMesh) {
        foundGeom = (child as THREE.Mesh).geometry;
      }
    });

    const geom = foundGeom ?? new THREE.BoxGeometry(1, 1, 1);
    if (!geom.attributes.normal) {
      geom.computeVertexNormals();
    }
    geom.computeBoundingBox();
    geom.computeBoundingSphere();
    this.geometryCache.set(meshFile, geom);
    return geom;
  }

  async loadTexture(textureFile: string): Promise<THREE.Texture> {
    const cached = this.textureCache.get(textureFile);
    if (cached) return cached;

    // Special handling for tree01.png: left vertical strip is dark brown bark,
    // right side is a white tintable leaf mask in Unity. Tint leaves lush forest green!
    if (textureFile === 'tree01.png') {
      const tex = await this.createTintedTreeTexture('/assets/map/textures/tree01.png');
      this.textureCache.set(textureFile, tex);
      return tex;
    }

    const tex = await this.textureLoader.loadAsync(`/assets/map/textures/${textureFile}`);
    tex.colorSpace = THREE.SRGBColorSpace;
    tex.anisotropy = this.maxAnisotropy;
    tex.wrapS = THREE.RepeatWrapping;
    tex.wrapT = THREE.RepeatWrapping;
    tex.needsUpdate = true;
    this.textureCache.set(textureFile, tex);
    return tex;
  }

  private createTintedTreeTexture(url: string): Promise<THREE.Texture> {
    return new Promise((resolve) => {
      const img = new Image();
      img.crossOrigin = 'anonymous';
      img.onload = () => {
        const canvas = document.createElement('canvas');
        canvas.width = img.width;
        canvas.height = img.height;
        const ctx = canvas.getContext('2d')!;
        ctx.drawImage(img, 0, 0);
        const imgData = ctx.getImageData(0, 0, canvas.width, canvas.height);
        const d = imgData.data;
        const barkCutoffX = Math.floor(canvas.width * 0.055);

        for (let y = 0; y < canvas.height; y++) {
          for (let x = 0; x < canvas.width; x++) {
            const i = (y * canvas.width + x) * 4;
            if (x > barkCutoffX) {
              // Subtle vertical & dappled green gradient for natural stylized foliage
              const ny = y / canvas.height;
              const dapple = Math.sin(x * 0.14 + y * 0.11) * 14 + Math.cos(x * 0.07 - y * 0.09) * 10;
              d[i] = Math.max(0, Math.min(255, Math.round((56 + ny * 34 + dapple) * (d[i] / 255))));
              d[i + 1] = Math.max(0, Math.min(255, Math.round((128 + ny * 46 + dapple) * (d[i + 1] / 255))));
              d[i + 2] = Math.max(0, Math.min(255, Math.round((44 + ny * 20 + dapple * 0.5) * (d[i + 2] / 255))));
            }
          }
        }
        ctx.putImageData(imgData, 0, 0);
        const tex = new THREE.CanvasTexture(canvas);
        tex.colorSpace = THREE.SRGBColorSpace;
        tex.anisotropy = this.maxAnisotropy;
        tex.needsUpdate = true;
        resolve(tex);
      };
      img.onerror = () => {
        const c = document.createElement('canvas');
        c.width = 64;
        c.height = 64;
        const ctx = c.getContext('2d')!;
        ctx.fillStyle = '#3b7d2c';
        ctx.fillRect(0, 0, 64, 64);
        ctx.fillStyle = '#5a3e28';
        ctx.fillRect(0, 0, 4, 64);
        const tex = new THREE.CanvasTexture(c);
        tex.colorSpace = THREE.SRGBColorSpace;
        resolve(tex);
      };
      img.src = url;
    });
  }

  async getMaterial(textureFile?: string, roughness = 0.78, metalness = 0.04): Promise<THREE.MeshStandardMaterial> {
    const key = `${textureFile ?? 'default'}_${roughness}_${metalness}`;
    const existing = this.materialCache.get(key) as THREE.MeshStandardMaterial | undefined;
    if (existing) return existing;

    const map = textureFile ? await this.loadTexture(textureFile) : undefined;
    const mat = new THREE.MeshStandardMaterial({
      map,
      color: map ? 0xffffff : 0xcbd5e1,
      roughness,
      metalness,
      side: THREE.DoubleSide,
    });
    this.materialCache.set(key, mat);
    return mat;
  }

  dispose(): void {
    this.geometryCache.forEach((g) => g.dispose());
    this.geometryCache.clear();
    this.textureCache.forEach((t) => t.dispose());
    this.textureCache.clear();
    this.materialCache.forEach((m) => m.dispose());
    this.materialCache.clear();
  }
}
