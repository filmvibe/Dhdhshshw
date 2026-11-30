import { useEffect, useRef } from 'react';
import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { RoomEnvironment } from 'three/addons/environments/RoomEnvironment.js';
import { MapAssetCache } from '../map/assetLoader';
import {
  MAP_SIZE,
  WATER_LEVEL,
  createTerrainAlbedoTexture,
  createTerrainGeometry,
  getStreamCenterZ,
  getTerrainHeight,
} from '../map/terrain';
import {
  CameraPreset,
  HERO_ENTITIES,
  MapMarker,
  generateProceduralScatter,
  getLivestockFencePlacements,
} from '../map/worldData';

export interface LayerVisibility {
  nature: boolean;
  structures: boolean;
  entities: boolean;
  grid: boolean;
}

export type TimeOfDay = 'day' | 'sunset';

export interface CameraTelemetry {
  x: number;
  y: number;
  z: number;
  targetX: number;
  targetZ: number;
  azimuth: number;
}

interface WorldMapCanvasProps {
  layers: LayerVisibility;
  timeOfDay: TimeOfDay;
  activePreset: CameraPreset | null;
  jumpTarget: { x: number; z: number; nonce: number } | null;
  selectedId: string | null;
  onSelectMarker: (marker: MapMarker & { worldY: number } | null) => void;
  onTelemetry: (t: CameraTelemetry) => void;
  onLoadProgress: (loaded: number, total: number, done: boolean) => void;
  onContextLostChange: (lost: boolean) => void;
}

// Pre-allocated scratch helpers (zero GC inside animation loop)
const _dummy = new THREE.Object3D();
const _tint = new THREE.Color();
const _vA = new THREE.Vector3();
const _vB = new THREE.Vector3();

function detectSoftwareGl(): boolean {
  try {
    const canvas = document.createElement('canvas');
    const gl = canvas.getContext('webgl2');
    if (!gl) return true;
    const ext = gl.getExtension('WEBGL_debug_renderer_info');
    const param = ext ? ext.UNMASKED_RENDERER_WEBGL : gl.RENDERER;
    const gpu = String(gl.getParameter(param));
    gl.getExtension('WEBGL_lose_context')?.loseContext();
    return /SwiftShader|llvmpipe|softpipe|Software|Basic Render/i.test(gpu);
  } catch {
    return true;
  }
}

export function WorldMapCanvas({
  layers,
  timeOfDay,
  activePreset,
  jumpTarget,
  selectedId,
  onSelectMarker,
  onTelemetry,
  onLoadProgress,
  onContextLostChange,
}: WorldMapCanvasProps) {
  const mountRef = useRef<HTMLDivElement | null>(null);

  const layersRef = useRef(layers);
  layersRef.current = layers;
  const timeOfDayRef = useRef(timeOfDay);
  timeOfDayRef.current = timeOfDay;
  const onSelectRef = useRef(onSelectMarker);
  onSelectRef.current = onSelectMarker;
  const onTelemetryRef = useRef(onTelemetry);
  onTelemetryRef.current = onTelemetry;
  const onProgressRef = useRef(onLoadProgress);
  onProgressRef.current = onLoadProgress;
  const onContextLostRef = useRef(onContextLostChange);
  onContextLostRef.current = onContextLostChange;

  // Imperative scene refs for prop updates without remounting WebGL
  const sceneHandlesRef = useRef<{
    natureGroup: THREE.Group;
    structuresGroup: THREE.Group;
    entitiesGroup: THREE.Group;
    gridGroup: THREE.Group;
    selectionRing: THREE.Mesh;
    applyLighting: (mode: TimeOfDay) => void;
    flyTo: (pos: [number, number, number], target: [number, number, number]) => void;
    markerMap: Map<string, { marker: MapMarker; worldY: number }>;
  } | null>(null);

  useEffect(() => {
    const container = mountRef.current;
    if (!container) return;

    const isSoftwareGl = detectSoftwareGl();
    const renderer = new THREE.WebGLRenderer({
      antialias: !isSoftwareGl,
      powerPreference: 'high-performance',
    });
    renderer.outputColorSpace = THREE.SRGBColorSpace;
    renderer.toneMapping = THREE.ACESFilmicToneMapping;
    renderer.toneMappingExposure = 1.08;
    renderer.setPixelRatio(isSoftwareGl ? 1 : Math.min(window.devicePixelRatio, 2));
    renderer.setSize(container.clientWidth, container.clientHeight);
    renderer.shadowMap.enabled = !isSoftwareGl;
    renderer.shadowMap.type = THREE.PCFSoftShadowMap;
    container.appendChild(renderer.domElement);

    const handleContextLost = (e: Event) => {
      e.preventDefault();
      onContextLostRef.current(true);
    };
    const handleContextRestored = () => {
      onContextLostRef.current(false);
    };
    renderer.domElement.addEventListener('webglcontextlost', handleContextLost);
    renderer.domElement.addEventListener('webglcontextrestored', handleContextRestored);

    const scene = new THREE.Scene();
    const daySky = new THREE.Color('#b8d7e8');
    const sunsetSky = new THREE.Color('#e3a778');
    scene.background = daySky.clone();
    scene.fog = new THREE.FogExp2('#b8d7e8', 0.0068);

    const pmremGenerator = new THREE.PMREMGenerator(renderer);
    const envTex = pmremGenerator.fromScene(new RoomEnvironment(), 0.04).texture;
    scene.environment = envTex;
    scene.environmentIntensity = 0.45;
    pmremGenerator.dispose();

    const camera = new THREE.PerspectiveCamera(
      52,
      container.clientWidth / container.clientHeight,
      0.25,
      520
    );
    camera.position.set(28, 34, 48);

    const controls = new OrbitControls(camera, renderer.domElement);
    controls.target.set(3, 1.5, 4);
    controls.enableDamping = !isSoftwareGl;
    controls.dampingFactor = 0.065;
    controls.maxPolarAngle = Math.PI * 0.485;
    controls.minDistance = 4;
    controls.maxDistance = 165;
    controls.update();

    // Lighting rig (warm sun key + cool hemisphere fill + subtle rim)
    const hemiLight = new THREE.HemisphereLight('#cde8ff', '#5b4b38', 0.85);
    scene.add(hemiLight);

    const sunLight = new THREE.DirectionalLight('#fff4df', 2.05);
    sunLight.position.set(48, 62, 34);
    sunLight.castShadow = !isSoftwareGl;
    sunLight.shadow.mapSize.set(2048, 2048);
    sunLight.shadow.camera.near = 5;
    sunLight.shadow.camera.far = 175;
    const shadowBound = 55;
    sunLight.shadow.camera.left = -shadowBound;
    sunLight.shadow.camera.right = shadowBound;
    sunLight.shadow.camera.top = shadowBound;
    sunLight.shadow.camera.bottom = -shadowBound;
    sunLight.shadow.bias = -0.0005;
    sunLight.shadow.normalBias = 0.02;
    scene.add(sunLight);

    const rimLight = new THREE.DirectionalLight('#9ec5e8', 0.45);
    rimLight.position.set(-45, 25, -40);
    scene.add(rimLight);

    const applyLighting = (mode: TimeOfDay) => {
      if (mode === 'day') {
        scene.background = daySky.clone();
        (scene.fog as THREE.FogExp2).color.copy(daySky);
        (scene.fog as THREE.FogExp2).density = 0.0068;
        sunLight.color.set('#fff4df');
        sunLight.intensity = 2.05;
        sunLight.position.set(48, 62, 34);
        hemiLight.color.set('#cde8ff');
        hemiLight.groundColor.set('#5b4b38');
        hemiLight.intensity = 0.85;
        renderer.toneMappingExposure = 1.08;
      } else {
        scene.background = sunsetSky.clone();
        (scene.fog as THREE.FogExp2).color.copy(sunsetSky);
        (scene.fog as THREE.FogExp2).density = 0.0078;
        sunLight.color.set('#ff9e5e');
        sunLight.intensity = 2.25;
        sunLight.position.set(-64, 24, 38);
        hemiLight.color.set('#ffd0a6');
        hemiLight.groundColor.set('#3d2e28');
        hemiLight.intensity = 0.7;
        renderer.toneMappingExposure = 1.02;
      }
    };

    // Groups for layer toggles
    const terrainGroup = new THREE.Group();
    const natureGroup = new THREE.Group();
    const structuresGroup = new THREE.Group();
    const entitiesGroup = new THREE.Group();
    const gridGroup = new THREE.Group();
    scene.add(terrainGroup, natureGroup, structuresGroup, entitiesGroup, gridGroup);

    // Coordinate Grid & Compass Ring (Unity meters)
    const gridHelper = new THREE.GridHelper(160, 32, 0xf59e0b, 0x3f624d);
    gridHelper.position.y = 0.06;
    const gridMat = gridHelper.material as THREE.Material | THREE.Material[];
    const setGridOpacity = (m: THREE.Material) => {
      m.transparent = true;
      m.opacity = 0.28;
    };
    if (Array.isArray(gridMat)) gridMat.forEach(setGridOpacity);
    else setGridOpacity(gridMat);
    gridGroup.add(gridHelper);
    gridGroup.visible = layersRef.current.grid;

    // Selection highlight ring
    const ringGeom = new THREE.RingGeometry(0.9, 1.22, 36);
    ringGeom.rotateX(-Math.PI / 2);
    const ringMat = new THREE.MeshBasicMaterial({
      color: 0xfbbf24,
      side: THREE.DoubleSide,
      transparent: true,
      opacity: 0.9,
      depthWrite: false,
    });
    const selectionRing = new THREE.Mesh(ringGeom, ringMat);
    selectionRing.visible = false;
    scene.add(selectionRing);

    // Procedural Terrain Mesh
    const terrainGeom = createTerrainGeometry(180);
    const terrainMat = new THREE.MeshStandardMaterial({
      color: 0x6b8e4e,
      roughness: 0.92,
      metalness: 0.02,
    });
    const terrainMesh = new THREE.Mesh(terrainGeom, terrainMat);
    terrainMesh.receiveShadow = !isSoftwareGl;
    terrainGroup.add(terrainMesh);

    createTerrainAlbedoTexture().then((albedoTex) => {
      if (disposed) {
        albedoTex.dispose();
        return;
      }
      albedoTex.anisotropy = renderer.capabilities.getMaxAnisotropy();
      terrainMat.map = albedoTex;
      terrainMat.color.set(0xffffff);
      terrainMat.needsUpdate = true;
    });

    // Winding Stream Water Strip Mesh
    const streamSegX = 110;
    const streamSegZ = 14;
    const streamWidth = 11.5;
    const waterGeom = new THREE.PlaneGeometry(MAP_SIZE, streamWidth, streamSegX, streamSegZ);
    waterGeom.rotateX(-Math.PI / 2);
    const wPos = waterGeom.attributes.position as THREE.BufferAttribute;
    for (let i = 0; i < wPos.count; i++) {
      const wx = wPos.getX(i);
      const localZ = wPos.getZ(i);
      wPos.setZ(i, getStreamCenterZ(wx) + localZ);
      wPos.setY(i, WATER_LEVEL);
    }
    waterGeom.computeVertexNormals();

    const waterMat = new THREE.MeshStandardMaterial({
      color: 0x3b9ec9,
      roughness: 0.16,
      metalness: 0.12,
      transparent: true,
      opacity: 0.84,
    });
    const waterMesh = new THREE.Mesh(waterGeom, waterMat);
    waterMesh.receiveShadow = !isSoftwareGl;
    terrainGroup.add(waterMesh);

    // Asset Loading Manager & Cache
    const manager = new THREE.LoadingManager();
    manager.onProgress = (_url, loaded, total) => {
      onProgressRef.current(loaded, total, false);
    };
    manager.onLoad = () => {
      onProgressRef.current(1, 1, true);
    };

    const assetCache = new MapAssetCache(manager, renderer.capabilities.getMaxAnisotropy());
    const clickableMeshes: THREE.Object3D[] = [];
    const markerMap = new Map<string, { marker: MapMarker; worldY: number }>();
    const animatedActors: { obj: THREE.Object3D; baseY: number; phase: number }[] = [];

    let waterTexRef: THREE.Texture | null = null;
    let disposed = false;

    // Load water flow texture
    assetCache.loadTexture('water_flow.png').then((tex) => {
      if (disposed) return;
      tex.wrapS = THREE.RepeatWrapping;
      tex.wrapT = THREE.RepeatWrapping;
      tex.repeat.set(22, 2);
      waterMat.map = tex;
      waterMat.needsUpdate = true;
      waterTexRef = tex;
    });

    // Populate hero entities, structures, fences & procedural scatter
    const allPlacedMarkers: MapMarker[] = [...HERO_ENTITIES, ...getLivestockFencePlacements()];

    Promise.all([
      ...allPlacedMarkers.map(async (m) => {
        try {
          const [geom, mat] = await Promise.all([
            assetCache.loadGeometry(m.meshFile),
            assetCache.getMaterial(m.textureFile, m.category === 'character' || m.category === 'animal' ? 0.72 : 0.85, 0.03),
          ]);
          if (disposed) return;
          const mesh = new THREE.Mesh(geom, mat);
          const groundY = getTerrainHeight(m.x, m.z);
          const worldY = groundY + (m.yOffset ?? 0);
          mesh.position.set(m.x, worldY, m.z);
          mesh.rotation.y = m.rotY ?? 0;
          const s = m.scale ?? 1;
          mesh.scale.setScalar(s);
          mesh.castShadow = !isSoftwareGl;
          mesh.receiveShadow = !isSoftwareGl;
          mesh.layers.enable(1);
          mesh.userData = { marker: m, worldY };
          clickableMeshes.push(mesh);
          markerMap.set(m.id, { marker: m, worldY });

          if (m.category === 'structure') {
            structuresGroup.add(mesh);
          } else if (m.category === 'nature') {
            natureGroup.add(mesh);
          } else {
            entitiesGroup.add(mesh);
            animatedActors.push({
              obj: mesh,
              baseY: worldY,
              phase: (m.x * 0.7 + m.z * 0.4) % (Math.PI * 2),
            });
          }
        } catch (err) {
          console.warn('Failed to load marker asset:', m.id, err);
        }
      }),
      // Procedural Instanced Forest Trees, Rocks, and Meadow Grass
      (async () => {
        const scatter = generateProceduralScatter();
        try {
          const [treeGeom, treeMat, rockGeom, rockMat, grassGeom, grassMat] = await Promise.all([
            assetCache.loadGeometry('tree01_LOD0.obj'),
            assetCache.getMaterial('tree01.png', 0.88, 0.0),
            assetCache.loadGeometry('rock01_lod0.obj'),
            assetCache.getMaterial('rock01.png', 0.9, 0.04),
            assetCache.loadGeometry('meadow_grass.obj'),
            assetCache.getMaterial('meadow_grass_Albedo.png', 0.9, 0.0),
          ]);
          if (disposed) return;

          // Instanced Trees
          const treeInst = new THREE.InstancedMesh(treeGeom, treeMat, scatter.trees.length);
          treeInst.castShadow = !isSoftwareGl;
          treeInst.receiveShadow = !isSoftwareGl;
          scatter.trees.forEach((t, i) => {
            _dummy.position.set(t.x, t.y, t.z);
            _dummy.rotation.set(0, t.rotY, 0);
            _dummy.scale.setScalar(t.scale);
            _dummy.updateMatrix();
            treeInst.setMatrixAt(i, _dummy.matrix);
            const shade = 0.86 + ((i * 37) % 28) / 100;
            _tint.setRGB(shade * 0.96, shade * 1.03, shade * 0.92);
            treeInst.setColorAt(i, _tint);
          });
          treeInst.instanceMatrix.needsUpdate = true;
          if (treeInst.instanceColor) treeInst.instanceColor.needsUpdate = true;
          treeInst.computeBoundingSphere();
          natureGroup.add(treeInst);

          // Instanced Rocks
          const rockInst = new THREE.InstancedMesh(rockGeom, rockMat, scatter.rocks.length);
          rockInst.castShadow = !isSoftwareGl;
          rockInst.receiveShadow = !isSoftwareGl;
          scatter.rocks.forEach((r, i) => {
            _dummy.position.set(r.x, r.y, r.z);
            _dummy.rotation.set(0, r.rotY, 0);
            _dummy.scale.set(r.scale, r.scale * (0.78 + ((i * 19) % 30) / 100), r.scale);
            _dummy.updateMatrix();
            rockInst.setMatrixAt(i, _dummy.matrix);
            const c = 0.82 + ((i * 23) % 24) / 100;
            _tint.setRGB(c, c, c * 0.98);
            rockInst.setColorAt(i, _tint);
          });
          rockInst.instanceMatrix.needsUpdate = true;
          if (rockInst.instanceColor) rockInst.instanceColor.needsUpdate = true;
          rockInst.computeBoundingSphere();
          natureGroup.add(rockInst);

          // Instanced Meadow Grass
          const grassInst = new THREE.InstancedMesh(grassGeom, grassMat, scatter.grass.length);
          grassInst.receiveShadow = !isSoftwareGl;
          scatter.grass.forEach((g, i) => {
            _dummy.position.set(g.x, g.y, g.z);
            _dummy.rotation.set(0, g.rotY, 0);
            _dummy.scale.setScalar(g.scale);
            _dummy.updateMatrix();
            grassInst.setMatrixAt(i, _dummy.matrix);
            const c = 0.85 + ((i * 17) % 26) / 100;
            _tint.setRGB(c * 0.95, c * 1.04, c * 0.88);
            grassInst.setColorAt(i, _tint);
          });
          grassInst.instanceMatrix.needsUpdate = true;
          if (grassInst.instanceColor) grassInst.instanceColor.needsUpdate = true;
          grassInst.computeBoundingSphere();
          natureGroup.add(grassInst);
        } catch (err) {
          console.warn('Failed to load procedural scatter meshes:', err);
        }
      })(),
    ]).then(() => {
      if (!disposed) {
        onProgressRef.current(1, 1, true);
        if (!isSoftwareGl) {
          renderer.compile(scene, camera);
        }
      }
    });

    // Camera Transition State
    let activeFly: { pos: THREE.Vector3; target: THREE.Vector3 } | null = null;
    const flyTo = (pos: [number, number, number], target: [number, number, number]) => {
      activeFly = {
        pos: new THREE.Vector3(...pos),
        target: new THREE.Vector3(...target),
      };
    };

    // Cancel scripted camera fly immediately if user grabs OrbitControls
    const onControlStart = () => {
      activeFly = null;
    };
    controls.addEventListener('start', onControlStart);

    sceneHandlesRef.current = {
      natureGroup,
      structuresGroup,
      entitiesGroup,
      gridGroup,
      selectionRing,
      applyLighting,
      flyTo,
      markerMap,
    };

    // Raycasting on clean click (not drag)
    const raycaster = new THREE.Raycaster();
    raycaster.layers.set(1);
    const pointer = new THREE.Vector2();
    let downX = 0;
    let downY = 0;

    const onPointerDown = (e: PointerEvent) => {
      downX = e.clientX;
      downY = e.clientY;
    };

    const onPointerUp = (e: PointerEvent) => {
      if (Math.hypot(e.clientX - downX, e.clientY - downY) > 6) return;
      const rect = renderer.domElement.getBoundingClientRect();
      pointer.x = ((e.clientX - rect.left) / rect.width) * 2 - 1;
      pointer.y = -((e.clientY - rect.top) / rect.height) * 2 + 1;
      raycaster.setFromCamera(pointer, camera);

      const hits = raycaster.intersectObjects(clickableMeshes, false);
      if (hits.length > 0) {
        const { marker, worldY } = hits[0].object.userData as {
          marker: MapMarker;
          worldY: number;
        };
        onSelectRef.current({ ...marker, worldY });
      } else {
        onSelectRef.current(null);
      }
    };

    renderer.domElement.addEventListener('pointerdown', onPointerDown);
    renderer.domElement.addEventListener('pointerup', onPointerUp);

    // Resize handling
    const onResize = () => {
      if (!container) return;
      const w = container.clientWidth;
      const h = container.clientHeight;
      camera.aspect = w / h;
      camera.updateProjectionMatrix();
      renderer.setSize(w, h);
    };
    window.addEventListener('resize', onResize);

    // Paced Animation Loop (using afterDraw on software WebGL)
    let frameId = 0;
    let lastTime = performance.now();
    let telemetryTimer = 0;

    function afterDraw(cb: () => void) {
      const gl = renderer.getContext() as WebGL2RenderingContext;
      const sync = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0);
      gl.flush();
      const poll = () => {
        if (disposed) return;
        const state = sync && gl.getSyncParameter(sync, gl.SYNC_STATUS);
        if (state === gl.UNSIGNALED) {
          frameId = window.setTimeout(poll, 5);
        } else {
          if (sync) gl.deleteSync(sync);
          frameId = window.setTimeout(cb, 80);
        }
      };
      frameId = window.setTimeout(poll, 5);
    }

    function tick() {
      if (disposed) return;
      const now = performance.now();
      const delta = Math.min(0.1, (now - lastTime) / 1000);
      lastTime = now;
      const elapsed = now * 0.001;

      // Smooth exponential camera fly-to
      if (activeFly) {
        const lambda = 4.2;
        camera.position.x = THREE.MathUtils.damp(camera.position.x, activeFly.pos.x, lambda, delta);
        camera.position.y = THREE.MathUtils.damp(camera.position.y, activeFly.pos.y, lambda, delta);
        camera.position.z = THREE.MathUtils.damp(camera.position.z, activeFly.pos.z, lambda, delta);

        controls.target.x = THREE.MathUtils.damp(controls.target.x, activeFly.target.x, lambda, delta);
        controls.target.y = THREE.MathUtils.damp(controls.target.y, activeFly.target.y, lambda, delta);
        controls.target.z = THREE.MathUtils.damp(controls.target.z, activeFly.target.z, lambda, delta);

        if (
          _vA.copy(camera.position).distanceTo(activeFly.pos) < 0.12 &&
          _vB.copy(controls.target).distanceTo(activeFly.target) < 0.08
        ) {
          activeFly = null;
        }
      }

      controls.update();

      // Scroll water stream UV gently
      if (waterTexRef) {
        waterTexRef.offset.x = (elapsed * 0.16) % 1;
      }

      // Subtle living bob for characters & farm animals
      for (let i = 0; i < animatedActors.length; i++) {
        const a = animatedActors[i];
        a.obj.position.y = a.baseY + Math.sin(elapsed * 2.1 + a.phase) * 0.025;
      }

      // Emit throttled camera telemetry for minimap & coordinate readout (~10 Hz)
      telemetryTimer += delta;
      if (telemetryTimer >= 0.1) {
        telemetryTimer = 0;
        const dx = controls.target.x - camera.position.x;
        const dz = controls.target.z - camera.position.z;
        onTelemetryRef.current({
          x: camera.position.x,
          y: camera.position.y,
          z: camera.position.z,
          targetX: controls.target.x,
          targetZ: controls.target.z,
          azimuth: Math.atan2(dx, dz),
        });
      }

      renderer.render(scene, camera);

      if (isSoftwareGl) {
        afterDraw(tick);
      } else {
        frameId = requestAnimationFrame(tick);
      }
    }

    tick();

    return () => {
      disposed = true;
      cancelAnimationFrame(frameId);
      clearTimeout(frameId);
      window.removeEventListener('resize', onResize);
      controls.removeEventListener('start', onControlStart);
      renderer.domElement.removeEventListener('pointerdown', onPointerDown);
      renderer.domElement.removeEventListener('pointerup', onPointerUp);
      renderer.domElement.removeEventListener('webglcontextlost', handleContextLost);
      renderer.domElement.removeEventListener('webglcontextrestored', handleContextRestored);

      controls.dispose();
      terrainGeom.dispose();
      terrainMat.map?.dispose();
      terrainMat.dispose();
      waterGeom.dispose();
      waterMat.dispose();
      ringGeom.dispose();
      ringMat.dispose();
      gridHelper.dispose();
      envTex.dispose();
      assetCache.dispose();
      renderer.dispose();
      if (renderer.domElement.parentElement === container) {
        container.removeChild(renderer.domElement);
      }
      sceneHandlesRef.current = null;
    };
  }, []);

  // Sync Layer Visibility
  useEffect(() => {
    const h = sceneHandlesRef.current;
    if (!h) return;
    h.natureGroup.visible = layers.nature;
    h.structuresGroup.visible = layers.structures;
    h.entitiesGroup.visible = layers.entities;
    h.gridGroup.visible = layers.grid;
  }, [layers]);

  // Sync Time of Day
  useEffect(() => {
    sceneHandlesRef.current?.applyLighting(timeOfDay);
  }, [timeOfDay]);

  // Fly to preset when activePreset changes
  useEffect(() => {
    if (!activePreset || !sceneHandlesRef.current) return;
    sceneHandlesRef.current.flyTo(activePreset.position, activePreset.target);
  }, [activePreset]);

  // Fly to minimap or marker click target
  useEffect(() => {
    if (!jumpTarget || !sceneHandlesRef.current) return;
    const gy = getTerrainHeight(jumpTarget.x, jumpTarget.z);
    sceneHandlesRef.current.flyTo(
      [jumpTarget.x + 12, gy + 14, jumpTarget.z + 15],
      [jumpTarget.x, gy + 0.8, jumpTarget.z]
    );
  }, [jumpTarget]);

  // Sync selection highlight ring
  useEffect(() => {
    const h = sceneHandlesRef.current;
    if (!h) return;
    if (!selectedId) {
      h.selectionRing.visible = false;
      return;
    }
    const found = h.markerMap.get(selectedId);
    if (found) {
      h.selectionRing.position.set(found.marker.x, found.worldY + 0.08, found.marker.z);
      h.selectionRing.visible = true;
    }
  }, [selectedId]);

  return <div ref={mountRef} className="w-full h-full relative" />;
}
