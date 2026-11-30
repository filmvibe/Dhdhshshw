import { getDistanceToStream, getPathFactor, getTerrainHeight, getTerrainSlope } from './terrain';

export type EntityCategory = 'character' | 'animal' | 'structure' | 'nature';

export interface MapMarker {
  id: string;
  labelAr: string;
  subtitleAr: string;
  category: EntityCategory;
  meshFile: string;
  textureFile?: string;
  x: number;
  z: number;
  yOffset?: number;
  rotY?: number;
  scale?: number;
  colorHex: string;
}

export interface CameraPreset {
  id: string;
  labelAr: string;
  position: [number, number, number];
  target: [number, number, number];
  isTopDown?: boolean;
}

export const CAMERA_PRESETS: CameraPreset[] = [
  {
    id: 'overview',
    labelAr: 'نظرة شاملة',
    position: [28, 34, 48],
    target: [3, 1.5, 4],
  },
  {
    id: 'homestead',
    labelAr: 'منزل الذئبة',
    position: [-10, 9.5, 14],
    target: [0, 1.4, -1],
  },
  {
    id: 'pen',
    labelAr: 'حظيرة الحيوانات',
    position: [25, 8.5, 9],
    target: [15, 0.8, -4],
  },
  {
    id: 'well',
    labelAr: 'البئر والجدول',
    position: [-22, 10.5, 29],
    target: [-10, 0.6, 19],
  },
  {
    id: 'forest',
    labelAr: 'الغابة ومخيم الخشب',
    position: [44, 15, -7],
    target: [28, 2.5, -22],
  },
  {
    id: 'topdown',
    labelAr: 'خريطة علوية',
    position: [0, 118, 0.01],
    target: [0, 0, 0],
    isTopDown: true,
  },
];

// Curated hero entities, characters, structures, and landmarks built from extracted Family Time assets
export const HERO_ENTITIES: MapMarker[] = [
  // Characters (anchored to level0 wolf_mama pos [-0.132, 0, 1.019])
  {
    id: 'wolf_mama',
    labelAr: 'الأم الذئب',
    subtitleAr: 'نقطة البداية في level0',
    category: 'character',
    meshFile: 'wolf_mama.obj',
    textureFile: 'wolfmama_Albedo.png',
    x: -0.13,
    z: 1.02,
    rotY: 0.35,
    scale: 1.0,
    colorHex: '#f59e0b',
  },
  {
    id: 'wolf_girl',
    labelAr: 'الطفلة الذئب',
    subtitleAr: 'رفيقة منزل الذئبة',
    category: 'character',
    meshFile: 'wolf_girl.obj',
    textureFile: 'wolfgirl_Albedo.png',
    x: 1.35,
    z: 1.85,
    rotY: -0.45,
    scale: 1.0,
    colorHex: '#fbbf24',
  },

  // Homestead cabin & furnishings around (0, -3)
  {
    id: 'cabin_floor_1',
    labelAr: 'أرضية الكوخ الخشبية',
    subtitleAr: 'منصة منزل الذئبة',
    category: 'structure',
    meshFile: 'wood_planks01.obj',
    textureFile: 'wood_planks01.png',
    x: 0,
    z: -3.2,
    yOffset: 0.2,
    scale: 1.65,
    colorHex: '#d97706',
  },
  {
    id: 'cabin_wall_back',
    labelAr: 'جدار الكوخ الخلفي',
    subtitleAr: 'جدار خشبي مسقوف',
    category: 'structure',
    meshFile: 'wood_wall01.obj',
    textureFile: 'wood_wall01.png',
    x: 0,
    z: -6.4,
    rotY: Math.PI / 2,
    scale: 1.65,
    colorHex: '#b45309',
  },
  {
    id: 'cabin_wall_left',
    labelAr: 'جدار الكوخ الغربي',
    subtitleAr: 'جدار خشبي',
    category: 'structure',
    meshFile: 'wood_wall02.obj',
    textureFile: 'wood_wall01.png',
    x: -3.3,
    z: -3.2,
    rotY: 0,
    scale: 1.65,
    colorHex: '#b45309',
  },
  {
    id: 'cabin_wall_right',
    labelAr: 'جدار الكوخ الشرقي',
    subtitleAr: 'جدار خشبي',
    category: 'structure',
    meshFile: 'wood_wall02.obj',
    textureFile: 'wood_wall01.png',
    x: 3.3,
    z: -3.2,
    rotY: Math.PI,
    scale: 1.65,
    colorHex: '#b45309',
  },
  {
    id: 'cabin_bed_frame',
    labelAr: 'السرير الرئيسي',
    subtitleAr: 'أثاث منزل الذئبة',
    category: 'structure',
    meshFile: 'bed_frame.obj',
    textureFile: 'bed_Albedo.png',
    x: -1.6,
    z: -4.4,
    yOffset: 0.22,
    rotY: Math.PI / 2,
    scale: 1.0,
    colorHex: '#d97706',
  },
  {
    id: 'cabin_bed_sheets',
    labelAr: 'غطاء السرير',
    subtitleAr: 'أثاث منزل الذئبة',
    category: 'structure',
    meshFile: 'bed_sheets.obj',
    textureFile: 'bed_sheets_Albedo.png',
    x: -1.6,
    z: -4.4,
    yOffset: 0.22,
    rotY: Math.PI / 2,
    scale: 1.0,
    colorHex: '#d97706',
  },
  {
    id: 'cabin_bed_small',
    labelAr: 'سرير الطفلة الصغير',
    subtitleAr: 'سرير خشبي صغير',
    category: 'structure',
    meshFile: 'bed_small.obj',
    textureFile: 'bed_small_Albedo.png',
    x: 1.7,
    z: -4.6,
    yOffset: 0.22,
    rotY: 0,
    scale: 1.0,
    colorHex: '#d97706',
  },
  {
    id: 'cabin_hay',
    labelAr: 'فرش القش الدافئ',
    subtitleAr: 'قش أرضية المأوى',
    category: 'structure',
    meshFile: 'hay_floor.obj',
    textureFile: 'hay_floor_Albedo.png',
    x: 1.2,
    z: -2.0,
    yOffset: 0.21,
    rotY: 0.2,
    scale: 1.1,
    colorHex: '#eab308',
  },
  {
    id: 'cabin_bucket',
    labelAr: 'دلو الماء عند الباب',
    subtitleAr: 'أدوات المنزل',
    category: 'structure',
    meshFile: 'bucket_water.obj',
    textureFile: 'bucket_Albedo.png',
    x: -3.9,
    z: -0.6,
    scale: 1.0,
    colorHex: '#38bdf8',
  },

  // Livestock Pen (around x: 15, z: -4)
  {
    id: 'pen_hay_1',
    labelAr: 'قش الحظيرة الرئيسي',
    subtitleAr: 'منطقة تغذية الحيوانات',
    category: 'structure',
    meshFile: 'hay_floor.obj',
    textureFile: 'hay_floor_Albedo.png',
    x: 14.5,
    z: -4.2,
    scale: 1.5,
    colorHex: '#eab308',
  },
  {
    id: 'pen_hay_2',
    labelAr: 'قش ركن الدواجن',
    subtitleAr: 'منطقة أعشاش الدجاج',
    category: 'structure',
    meshFile: 'hay_floor.obj',
    textureFile: 'hay_floor_Albedo.png',
    x: 17.5,
    z: -6.2,
    rotY: 0.8,
    scale: 1.3,
    colorHex: '#eab308',
  },
  {
    id: 'pen_egg_1',
    labelAr: 'بيضة طازجة',
    subtitleAr: 'داخل حظيرة الدجاج',
    category: 'structure',
    meshFile: 'egg.obj',
    textureFile: 'egg_Albedo.png',
    x: 17.6,
    z: -6.0,
    yOffset: 0.08,
    scale: 1.15,
    colorHex: '#fde68a',
  },
  {
    id: 'pen_gate',
    labelAr: 'بوابة الحظيرة المفتوحة',
    subtitleAr: 'مدخل الحظيرة',
    category: 'structure',
    meshFile: 'wood_gate_open.obj',
    textureFile: 'wood_fence_Albedo.png',
    x: 12.2,
    z: -1.0,
    rotY: Math.PI / 2,
    scale: 1.25,
    colorHex: '#b45309',
  },

  // Livestock Animals
  {
    id: 'animal_hen_1',
    labelAr: 'الدجاجة الأم',
    subtitleAr: 'حظيرة الحيوانات',
    category: 'animal',
    meshFile: 'hen_lod0.obj',
    textureFile: 'hen_Albedo.png',
    x: 16.9,
    z: -5.4,
    rotY: -0.9,
    scale: 1.1,
    colorHex: '#fb923c',
  },
  {
    id: 'animal_rooster',
    labelAr: 'الديك',
    subtitleAr: 'حظيرة الحيوانات',
    category: 'animal',
    meshFile: 'rooster_lod0.obj',
    textureFile: 'rooster_Albedo.png',
    x: 15.6,
    z: -6.5,
    rotY: 0.6,
    scale: 1.15,
    colorHex: '#f97316',
  },
  {
    id: 'animal_chick_1',
    labelAr: 'كتكوت صغير ١',
    subtitleAr: 'حظيرة الحيوانات',
    category: 'animal',
    meshFile: 'baby_chick_lod0.obj',
    textureFile: 'baby_chick_albedo.png',
    x: 16.3,
    z: -4.9,
    rotY: 0.4,
    scale: 1.2,
    colorHex: '#facc15',
  },
  {
    id: 'animal_chick_2',
    labelAr: 'كتكوت صغير ٢',
    subtitleAr: 'حظيرة الحيوانات',
    category: 'animal',
    meshFile: 'baby_chick_lod0.obj',
    textureFile: 'baby_chick_albedo.png',
    x: 17.3,
    z: -4.5,
    rotY: -1.2,
    scale: 1.15,
    colorHex: '#facc15',
  },
  {
    id: 'animal_pig',
    labelAr: 'الخنزير',
    subtitleAr: 'حظيرة الحيوانات',
    category: 'animal',
    meshFile: 'pig_lod0.obj',
    textureFile: 'pig_Albedo.png',
    x: 14.2,
    z: -3.8,
    rotY: 2.1,
    scale: 1.0,
    colorHex: '#f472b6',
  },
  {
    id: 'animal_piglet',
    labelAr: 'صغير الخنزير',
    subtitleAr: 'حظيرة الحيوانات',
    category: 'animal',
    meshFile: 'piglet_lod0.obj',
    textureFile: 'pig_Albedo.png',
    x: 15.2,
    z: -3.1,
    rotY: 1.6,
    scale: 0.85,
    colorHex: '#f9a8d4',
  },

  // Water Well & Creek Crossing (around x: -9, z: 13)
  {
    id: 'water_well',
    labelAr: 'بئر الماء الحجري',
    subtitleAr: 'مصدر المياه العذبة',
    category: 'structure',
    meshFile: 'water_well_water.obj',
    textureFile: 'water_well_Albedo.png',
    x: -9.5,
    z: 13.0,
    rotY: 0.4,
    scale: 1.15,
    colorHex: '#38bdf8',
  },
  {
    id: 'well_bucket',
    labelAr: 'دلو البئر',
    subtitleAr: 'بجانب البئر',
    category: 'structure',
    meshFile: 'bucket_water.obj',
    textureFile: 'bucket_Albedo.png',
    x: -8.0,
    z: 13.7,
    scale: 1.0,
    colorHex: '#38bdf8',
  },

  // Timber Camp & Boars (around x: 30, z: -22)
  {
    id: 'timber_log_1',
    labelAr: 'جذوع الأشجار المقطوعة',
    subtitleAr: 'مخيم الحطب الشرقي',
    category: 'nature',
    meshFile: 'log1.obj',
    textureFile: 'log01.png',
    x: 29.5,
    z: -21.5,
    rotY: 0.4,
    scale: 1.15,
    colorHex: '#84cc16',
  },
  {
    id: 'timber_log_2',
    labelAr: 'جذوع مقشورة للبناء',
    subtitleAr: 'مخيم الحطب الشرقي',
    category: 'nature',
    meshFile: 'log1_stripped.obj',
    textureFile: 'log01_stripped.png',
    x: 31.8,
    z: -22.2,
    yOffset: 0.2,
    rotY: 0.35,
    scale: 1.0,
    colorHex: '#a3e635',
  },
  {
    id: 'wild_boar_1',
    labelAr: 'خنزير بري ١',
    subtitleAr: 'يتجول في الغابة الشرقية',
    category: 'animal',
    meshFile: 'boar_lod0.obj',
    textureFile: 'boar_Albedo.png',
    x: 34.5,
    z: -25.0,
    rotY: -1.4,
    scale: 1.05,
    colorHex: '#a8a29e',
  },
  {
    id: 'wild_boar_2',
    labelAr: 'خنزير بري ٢',
    subtitleAr: 'قرب الصخور الجنوبية',
    category: 'animal',
    meshFile: 'boar_lod0.obj',
    textureFile: 'boar_Albedo.png',
    x: -24.0,
    z: 38.0,
    rotY: 0.9,
    scale: 1.0,
    colorHex: '#a8a29e',
  },
];

// Generate perimeter fence segments around the Livestock Pen (centered near x: 15.5, z: -4.5)
export function getLivestockFencePlacements(): MapMarker[] {
  const fences: MapMarker[] = [];
  // Rectangle from x=12..20, z=-8..-1 (leaving front gate opening at x=12, z=-1)
  const pts: { x: number; z: number; rotY: number }[] = [
    // North edge (z = -8)
    { x: 13.5, z: -8, rotY: 0 },
    { x: 15.0, z: -8, rotY: 0 },
    { x: 16.5, z: -8, rotY: 0 },
    { x: 18.0, z: -8, rotY: 0 },
    { x: 19.5, z: -8, rotY: 0 },
    // East edge (x = 19.5)
    { x: 19.5, z: -6.5, rotY: Math.PI / 2 },
    { x: 19.5, z: -5.0, rotY: Math.PI / 2 },
    { x: 19.5, z: -3.5, rotY: Math.PI / 2 },
    { x: 19.5, z: -2.0, rotY: Math.PI / 2 },
    // South edge (z = -0.5)
    { x: 19.5, z: -0.5, rotY: Math.PI },
    { x: 18.0, z: -0.5, rotY: Math.PI },
    { x: 16.5, z: -0.5, rotY: Math.PI },
    { x: 15.0, z: -0.5, rotY: Math.PI },
    { x: 13.5, z: -0.5, rotY: Math.PI },
    // West edge (x = 12.2) leaving gap at z = -1 for gate
    { x: 12.2, z: -6.5, rotY: -Math.PI / 2 },
    { x: 12.2, z: -5.0, rotY: -Math.PI / 2 },
    { x: 12.2, z: -3.5, rotY: -Math.PI / 2 },
  ];

  pts.forEach((p, idx) => {
    fences.push({
      id: `pen_fence_${idx}`,
      labelAr: 'سياج حظيرة الحيوانات',
      subtitleAr: 'سياج خشبي',
      category: 'structure',
      meshFile: 'wood_fence.obj',
      textureFile: 'wood_fence_Albedo.png',
      x: p.x,
      z: p.z,
      rotY: p.rotY,
      scale: 1.45,
      colorHex: '#b45309',
    });
  });

  // Wooden footbridge planks across stream around x=-12, z=24
  for (let i = -3; i <= 3; i++) {
    fences.push({
      id: `bridge_plank_${i + 3}`,
      labelAr: 'جسر خشبي فوق الجدول',
      subtitleAr: 'معبر الجدول',
      category: 'structure',
      meshFile: 'wood_plank01.obj',
      textureFile: 'wood_planks01.png',
      x: -12 + i * 0.12,
      z: 24 + i * 1.15,
      yOffset: 0.55,
      rotY: 0.1,
      scale: 1.35,
      colorHex: '#d97706',
    });
  }

  return fences;
}

// Deterministic seeded scatter for procedural forest trees, rocks, and meadow grass
export interface ScatterTransform {
  x: number;
  y: number;
  z: number;
  rotY: number;
  scale: number;
}

function seededRand(seed: number): () => number {
  let s = seed % 2147483647;
  if (s <= 0) s += 2147483646;
  return () => {
    s = (s * 16807) % 2147483647;
    return (s - 1) / 2147483646;
  };
}

export function generateProceduralScatter(): {
  trees: ScatterTransform[];
  rocks: ScatterTransform[];
  grass: ScatterTransform[];
} {
  const rng = seededRand(202637);
  const trees: ScatterTransform[] = [];
  const rocks: ScatterTransform[] = [];
  const grass: ScatterTransform[] = [];

  // Trees (135 procedural forest trees avoiding homestead clearing, paths, and stream)
  let attempts = 0;
  while (trees.length < 135 && attempts < 1400) {
    attempts++;
    const angle = rng() * Math.PI * 2;
    const radius = 19 + rng() * 88;
    const x = Math.cos(angle) * radius;
    const z = Math.sin(angle) * radius;

    if (Math.hypot(x - 4, z + 1) < 21) continue; // Keep homestead & pen open
    if (Math.hypot(x + 9.5, z - 13) < 6.5) continue; // Keep well clear
    if (Math.hypot(x - 30, z + 22) < 6.5) continue; // Keep timber camp clear
    if (getDistanceToStream(x, z) < 5.5) continue;
    if (getPathFactor(x, z) > 0.25) continue;
    if (getTerrainSlope(x, z) > 0.55) continue;

    // Avoid overlapping existing trees
    let tooClose = false;
    for (let i = 0; i < trees.length; i++) {
      if (Math.hypot(x - trees[i].x, z - trees[i].z) < 5.2) {
        tooClose = true;
        break;
      }
    }
    if (tooClose) continue;

    trees.push({
      x,
      y: getTerrainHeight(x, z) - 0.12,
      z,
      rotY: rng() * Math.PI * 2,
      scale: 0.85 + rng() * 0.45,
    });
  }

  // Rocks (55 boulders along stream banks, ridge, and forest)
  attempts = 0;
  while (rocks.length < 55 && attempts < 800) {
    attempts++;
    const x = (rng() - 0.5) * 165;
    const z = (rng() - 0.5) * 165;
    if (Math.hypot(x - 4, z + 1) < 16) continue;
    if (getPathFactor(x, z) > 0.4) continue;
    const streamD = getDistanceToStream(x, z);
    const nearStream = streamD > 2.6 && streamD < 6.5;
    const onSlope = getTerrainSlope(x, z) > 0.24;
    if (!nearStream && !onSlope && rng() > 0.35) continue;

    rocks.push({
      x,
      y: getTerrainHeight(x, z) - 0.15,
      z,
      rotY: rng() * Math.PI * 2,
      scale: 0.7 + rng() * 1.4,
    });
  }

  // Grass tufts (260 meadow patches)
  attempts = 0;
  while (grass.length < 260 && attempts < 1400) {
    attempts++;
    const x = (rng() - 0.5) * 145;
    const z = (rng() - 0.5) * 145;
    if (Math.hypot(x - 0, z + 3) < 6) continue;
    if (getDistanceToStream(x, z) < 3.6) continue;
    if (getPathFactor(x, z) > 0.35) continue;
    if (getTerrainSlope(x, z) > 0.42) continue;

    grass.push({
      x,
      y: getTerrainHeight(x, z) - 0.04,
      z,
      rotY: rng() * Math.PI * 2,
      scale: 0.9 + rng() * 0.7,
    });
  }

  return { trees, rocks, grass };
}
