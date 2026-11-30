import { useCallback, useEffect, useState } from 'react';
import {
  ChevronDown,
  ChevronUp,
  Compass,
  Eye,
  Grid3x3,
  Home,
  Layers,
  MapPin,
  Sun,
  Sunset,
  Trees,
  Users,
  X,
} from 'lucide-react';
import { MinimapOverlay } from './components/MinimapOverlay';
import {
  type CameraTelemetry,
  type LayerVisibility,
  type TimeOfDay,
  WorldMapCanvas,
} from './components/WorldMapCanvas';
import { unityToRoblox } from './map/terrain';
import { CAMERA_PRESETS, type CameraPreset, type MapMarker } from './map/worldData';

const CATEGORY_LABELS: Record<MapMarker['category'], string> = {
  character: 'شخصية رئيسية',
  animal: 'حيوان المزرعة / الغابة',
  structure: 'مبنى / منشأة',
  nature: 'مورد طبيعي',
};

export default function App() {
  const [layers, setLayers] = useState<LayerVisibility>({
    nature: true,
    structures: true,
    entities: true,
    grid: false,
  });
  const [timeOfDay, setTimeOfDay] = useState<TimeOfDay>('day');
  const [activePreset, setActivePreset] = useState<CameraPreset | null>(CAMERA_PRESETS[0]);
  const [jumpTarget, setJumpTarget] = useState<{ x: number; z: number; nonce: number } | null>(null);
  const [selectedMarker, setSelectedMarker] = useState<(MapMarker & { worldY: number }) | null>(null);
  const [telemetry, setTelemetry] = useState<CameraTelemetry>({
    x: 28,
    y: 34,
    z: 48,
    targetX: 3,
    targetZ: 4,
    azimuth: 0,
  });
  const [loadState, setLoadState] = useState<{ loaded: number; total: number; done: boolean }>({
    loaded: 0,
    total: 1,
    done: false,
  });
  const [contextLost, setContextLost] = useState(false);
  const [dockOpen, setDockOpen] = useState(true);

  const handleLoadProgress = useCallback((loaded: number, total: number, done: boolean) => {
    setLoadState({ loaded, total: Math.max(1, total), done });
  }, []);

  const handleJumpTo = useCallback((x: number, z: number) => {
    setActivePreset(null);
    setJumpTarget((prev) => ({ x, z, nonce: (prev?.nonce ?? 0) + 1 }));
  }, []);

  const toggleLayer = (key: keyof LayerVisibility) => {
    setLayers((prev) => ({ ...prev, [key]: !prev[key] }));
  };

  // Keyboard shortcut 'H' to toggle HUD dock
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'h' || e.key === 'H' || e.key === 'ا') {
        setDockOpen((prev) => !prev);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, []);

  const robloxCenter = unityToRoblox(telemetry.targetX, 0, telemetry.targetZ);
  const selectedRoblox = selectedMarker
    ? unityToRoblox(selectedMarker.x, selectedMarker.worldY, selectedMarker.z)
    : null;

  return (
    <div className="relative w-screen h-screen overflow-hidden bg-[#0e1410] text-stone-100">
      {/* Full-Viewport 3D Map */}
      <WorldMapCanvas
        layers={layers}
        timeOfDay={timeOfDay}
        activePreset={activePreset}
        jumpTarget={jumpTarget}
        selectedId={selectedMarker?.id ?? null}
        onSelectMarker={setSelectedMarker}
        onTelemetry={setTelemetry}
        onLoadProgress={handleLoadProgress}
        onContextLostChange={setContextLost}
      />

      {/* Loading Backdrop */}
      {!loadState.done && (
        <div className="absolute inset-0 z-30 flex items-center justify-center bg-[#0e1410]/90 pointer-events-none">
          <div className="bg-[#162019] border border-white/15 rounded-xl px-6 py-4 text-center shadow-2xl max-w-xs w-full mx-4">
            <p className="font-display text-base font-semibold text-stone-100">
              جارٍ تحميل مجسمات وخامات الخريطة
            </p>
            <p className="text-xs text-stone-400 mt-1 font-mono-num">
              {Math.min(100, Math.round((loadState.loaded / loadState.total) * 100))}%
            </p>
            <div className="w-full h-1.5 bg-white/10 rounded-full overflow-hidden mt-3">
              <div
                className="h-full bg-amber-400 transition-transform duration-150 origin-right"
                style={{
                  transform: `scaleX(${Math.max(0.08, Math.min(1, loadState.loaded / loadState.total))})`,
                }}
              />
            </div>
          </div>
        </div>
      )}

      {/* WebGL Context Lost Fallback */}
      {contextLost && (
        <div className="absolute inset-0 z-40 flex items-center justify-center bg-[#0e1410]/95 p-6">
          <div className="bg-[#18221b] border border-amber-500/30 rounded-xl p-6 max-w-md text-center">
            <h2 className="font-display text-lg font-bold text-amber-300">
              تم إيقاف العرض ثلاثي الأبعاد مؤقتاً
            </h2>
            <p className="text-sm text-stone-300 mt-2">
              فقد المتصفح سياق WebGL. أعد تحميل الصفحة لاستعادة الخريطة ثلاثية الأبعاد.
            </p>
          </div>
        </div>
      )}

      {/* Top HUD Overlay (Unobstructed Center) */}
      <div className="absolute top-4 inset-x-4 z-10 flex items-start justify-between pointer-events-none gap-4">
        {/* Top-Right Brand & Live Coordinate Readout */}
        <div className="bg-[#121914]/92 border border-white/15 rounded-xl px-4 py-2.5 shadow-xl pointer-events-auto">
          <div className="flex items-center gap-2.5">
            <Compass className="w-4 h-4 text-amber-400 shrink-0" />
            <h1 className="font-display text-sm md:text-base font-bold text-stone-100 whitespace-nowrap">
              خريطة عالم Family Time
            </h1>
          </div>
          <div className="flex flex-wrap items-center gap-x-3 gap-y-0.5 mt-1 text-[11px] text-stone-300 font-mono-num">
            <span>
              Unity ({telemetry.targetX.toFixed(1)}, {telemetry.targetZ.toFixed(1)})
            </span>
            <span className="text-stone-500" aria-hidden="true">
              ·
            </span>
            <span className="text-amber-300/90">
              Roblox ({robloxCenter[0]}, {robloxCenter[2]})
            </span>
          </div>
        </div>

        {/* Top-Left 2D Minimap Radar */}
        <MinimapOverlay
          telemetry={telemetry}
          selectedId={selectedMarker?.id ?? null}
          onJumpTo={handleJumpTo}
        />
      </div>

      {/* Selected Object Inspector Card (Compact, docked above bottom bar on the right) */}
      {selectedMarker && (
        <div className="absolute bottom-28 right-4 z-20 w-72 bg-[#121914]/95 border border-amber-400/35 rounded-xl p-3.5 shadow-2xl pointer-events-auto">
          <div className="flex items-start justify-between gap-2">
            <div>
              <p className="text-[11px] text-amber-300">
                {CATEGORY_LABELS[selectedMarker.category]}
              </p>
              <h2 className="font-display text-sm font-bold text-stone-100 mt-0.5">
                {selectedMarker.labelAr}
              </h2>
              <p className="text-xs text-stone-400">{selectedMarker.subtitleAr}</p>
            </div>
            <button
              type="button"
              onClick={() => setSelectedMarker(null)}
              className="p-1 rounded-md text-stone-400 hover:text-white hover:bg-white/10 transition-colors"
              aria-label="إغلاق"
            >
              <X className="w-4 h-4" />
            </button>
          </div>

          <div className="mt-2.5 pt-2.5 border-t border-white/10 space-y-1 text-[11px] font-mono-num text-stone-300">
            <div className="flex justify-between">
              <span className="text-stone-400">المجسم:</span>
              <span className="truncate max-w-[160px]" dir="ltr">
                {selectedMarker.meshFile}
              </span>
            </div>
            <div className="flex justify-between">
              <span className="text-stone-400">Unity (X, Y, Z):</span>
              <span dir="ltr">
                {selectedMarker.x.toFixed(1)}, {selectedMarker.worldY.toFixed(1)},{' '}
                {selectedMarker.z.toFixed(1)}
              </span>
            </div>
            {selectedRoblox && (
              <div className="flex justify-between text-amber-300">
                <span className="text-stone-400">Roblox Studs:</span>
                <span dir="ltr">
                  {selectedRoblox[0]}, {selectedRoblox[1]}, {selectedRoblox[2]}
                </span>
              </div>
            )}
          </div>

          <button
            type="button"
            onClick={() => handleJumpTo(selectedMarker.x, selectedMarker.z)}
            className="mt-3 w-full flex items-center justify-center gap-1.5 py-1.5 px-3 rounded-lg bg-amber-500 hover:bg-amber-400 text-stone-950 font-medium text-xs transition-colors"
          >
            <MapPin className="w-3.5 h-3.5" />
            <span>تركيز الكاميرا هنا</span>
          </button>
        </div>
      )}

      {/* Collapsible Bottom Control Dock */}
      <div
        className={`fixed bottom-4 left-1/2 -translate-x-1/2 z-20 w-[min(940px,95vw)] transition-transform duration-200 ${
          dockOpen ? 'translate-y-0' : 'translate-y-[calc(100%-34px)]'
        }`}
      >
        {/* Collapse / Expand Handle */}
        <div className="flex justify-center mb-1.5">
          <button
            type="button"
            onClick={() => setDockOpen((v) => !v)}
            className="flex items-center gap-1.5 px-3 py-1 rounded-t-lg bg-[#121914]/92 border border-b-0 border-white/15 text-[11px] text-stone-200 hover:text-amber-300 transition-colors cursor-pointer whitespace-nowrap"
          >
            {dockOpen ? (
              <>
                <ChevronDown className="w-3.5 h-3.5" />
                <span>إخفاء لوحة الخريطة (H)</span>
              </>
            ) : (
              <>
                <ChevronUp className="w-3.5 h-3.5" />
                <span>إظهار لوحة الخريطة (H)</span>
              </>
            )}
          </button>
        </div>

        {/* Main Dock Body */}
        <div className="bg-[#121914]/94 border border-white/15 rounded-xl px-3.5 py-2.5 shadow-2xl flex flex-col gap-2.5">
          {/* Camera Zones Row */}
          <div className="flex items-center gap-1.5 overflow-x-auto pb-0.5">
            <span className="text-[11px] text-stone-400 whitespace-nowrap shrink-0 ml-1 flex items-center gap-1">
              <Eye className="w-3.5 h-3.5 text-amber-400" />
              المناطق:
            </span>
            {CAMERA_PRESETS.map((preset) => {
              const isActive = activePreset?.id === preset.id;
              return (
                <button
                  key={preset.id}
                  type="button"
                  onClick={() => {
                    setJumpTarget(null);
                    setActivePreset({ ...preset });
                  }}
                  className={`px-3 py-1.5 rounded-lg text-xs font-medium whitespace-nowrap shrink-0 transition-colors cursor-pointer ${
                    isActive
                      ? 'bg-amber-500 text-stone-950'
                      : 'bg-white/5 text-stone-200 hover:bg-white/10'
                  }`}
                >
                  {preset.labelAr}
                </button>
              );
            })}
          </div>

          {/* Layer Toggles & Lighting Row */}
          <div className="flex flex-wrap items-center justify-between gap-2 pt-2 border-t border-white/10">
            <div className="flex flex-wrap items-center gap-1.5">
              <span className="text-[11px] text-stone-400 whitespace-nowrap shrink-0 ml-1 flex items-center gap-1">
                <Layers className="w-3.5 h-3.5 text-emerald-400" />
                الطبقات:
              </span>
              <button
                type="button"
                onClick={() => toggleLayer('nature')}
                className={`flex items-center gap-1.5 px-2.5 py-1 rounded-md text-xs whitespace-nowrap shrink-0 transition-colors cursor-pointer ${
                  layers.nature
                    ? 'bg-emerald-500/20 text-emerald-200 border border-emerald-400/35'
                    : 'bg-white/5 text-stone-400 border border-transparent hover:text-stone-200'
                }`}
              >
                <Trees className="w-3.5 h-3.5" />
                <span>الطبيعة والأشجار</span>
              </button>
              <button
                type="button"
                onClick={() => toggleLayer('structures')}
                className={`flex items-center gap-1.5 px-2.5 py-1 rounded-md text-xs whitespace-nowrap shrink-0 transition-colors cursor-pointer ${
                  layers.structures
                    ? 'bg-amber-500/20 text-amber-200 border border-amber-400/35'
                    : 'bg-white/5 text-stone-400 border border-transparent hover:text-stone-200'
                }`}
              >
                <Home className="w-3.5 h-3.5" />
                <span>المباني والأسوار</span>
              </button>
              <button
                type="button"
                onClick={() => toggleLayer('entities')}
                className={`flex items-center gap-1.5 px-2.5 py-1 rounded-md text-xs whitespace-nowrap shrink-0 transition-colors cursor-pointer ${
                  layers.entities
                    ? 'bg-sky-500/20 text-sky-200 border border-sky-400/35'
                    : 'bg-white/5 text-stone-400 border border-transparent hover:text-stone-200'
                }`}
              >
                <Users className="w-3.5 h-3.5" />
                <span>الشخصيات والحيوانات</span>
              </button>
              <button
                type="button"
                onClick={() => toggleLayer('grid')}
                className={`flex items-center gap-1.5 px-2.5 py-1 rounded-md text-xs whitespace-nowrap shrink-0 transition-colors cursor-pointer ${
                  layers.grid
                    ? 'bg-stone-200/20 text-stone-100 border border-white/30'
                    : 'bg-white/5 text-stone-400 border border-transparent hover:text-stone-200'
                }`}
              >
                <Grid3x3 className="w-3.5 h-3.5" />
                <span>شبكة الإحداثيات</span>
              </button>
            </div>

            {/* Time of Day Switch */}
            <div className="flex items-center gap-1 bg-white/5 p-0.5 rounded-lg shrink-0">
              <button
                type="button"
                onClick={() => setTimeOfDay('day')}
                className={`flex items-center gap-1 px-2.5 py-1 rounded-md text-xs whitespace-nowrap transition-colors cursor-pointer ${
                  timeOfDay === 'day'
                    ? 'bg-amber-400 text-stone-950 font-medium'
                    : 'text-stone-300 hover:text-white'
                }`}
              >
                <Sun className="w-3.5 h-3.5" />
                <span>نهار</span>
              </button>
              <button
                type="button"
                onClick={() => setTimeOfDay('sunset')}
                className={`flex items-center gap-1 px-2.5 py-1 rounded-md text-xs whitespace-nowrap transition-colors cursor-pointer ${
                  timeOfDay === 'sunset'
                    ? 'bg-orange-400 text-stone-950 font-medium'
                    : 'text-stone-300 hover:text-white'
                }`}
              >
                <Sunset className="w-3.5 h-3.5" />
                <span>غروب</span>
              </button>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
