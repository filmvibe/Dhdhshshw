import { useEffect, useRef } from 'react';
import { MAP_SIZE, getStreamCenterZ, getTerrainHeight } from '../map/terrain';
import { HERO_ENTITIES } from '../map/worldData';
import type { CameraTelemetry } from './WorldMapCanvas';

interface MinimapOverlayProps {
  telemetry: CameraTelemetry;
  selectedId: string | null;
  onJumpTo: (x: number, z: number) => void;
}

const MINIMAP_PX = 164;
const VIEW_SPAN = 140; // covers -70m .. +70m world meters around origin

export function MinimapOverlay({ telemetry, selectedId, onJumpTo }: MinimapOverlayProps) {
  const bgCanvasRef = useRef<HTMLCanvasElement | null>(null);
  const fgCanvasRef = useRef<HTMLCanvasElement | null>(null);

  // Pre-render static terrain contour & creek backdrop once
  useEffect(() => {
    const canvas = bgCanvasRef.current;
    if (!canvas) return;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;

    const img = ctx.createImageData(MINIMAP_PX, MINIMAP_PX);
    const halfSpan = VIEW_SPAN / 2;

    for (let py = 0; py < MINIMAP_PX; py++) {
      const wz = (py / (MINIMAP_PX - 1) - 0.5) * VIEW_SPAN;
      for (let px = 0; px < MINIMAP_PX; px++) {
        const wx = (px / (MINIMAP_PX - 1) - 0.5) * VIEW_SPAN;
        const h = getTerrainHeight(wx, wz);
        const streamDist = Math.abs(wz - getStreamCenterZ(wx));
        const idx = (py * MINIMAP_PX + px) * 4;

        if (streamDist < 3.4) {
          img.data[idx] = 52;
          img.data[idx + 1] = 136;
          img.data[idx + 2] = 178;
          img.data[idx + 3] = 255;
        } else {
          // Elevation bands
          const band = Math.floor((h + 2) * 0.9);
          const shade = Math.max(0, Math.min(45, Math.round(h * 3.2)));
          const contour = Math.abs(((h + 2) * 0.9) - band) < 0.08 ? 8 : 0;
          img.data[idx] = Math.min(255, 36 + shade + contour);
          img.data[idx + 1] = Math.min(255, 62 + shade + contour);
          img.data[idx + 2] = Math.min(255, 42 + Math.round(shade * 0.7) + contour);
          img.data[idx + 3] = 255;
        }
      }
    }
    ctx.putImageData(img, 0, 0);

    // Subtle homestead clearing circle
    const toPx = (v: number) => ((v + halfSpan) / VIEW_SPAN) * MINIMAP_PX;
    ctx.strokeStyle = 'rgba(255,255,255,0.14)';
    ctx.lineWidth = 1;
    ctx.beginPath();
    ctx.arc(toPx(0), toPx(-1), (18 / VIEW_SPAN) * MINIMAP_PX, 0, Math.PI * 2);
    ctx.stroke();
  }, []);

  // Draw dynamic markers & camera frustum cone
  useEffect(() => {
    const canvas = fgCanvasRef.current;
    if (!canvas) return;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;

    ctx.clearRect(0, 0, MINIMAP_PX, MINIMAP_PX);
    const halfSpan = VIEW_SPAN / 2;
    const toPx = (v: number) => ((v + halfSpan) / VIEW_SPAN) * MINIMAP_PX;

    // Draw hero entities
    for (const m of HERO_ENTITIES) {
      if (Math.abs(m.x) > halfSpan || Math.abs(m.z) > halfSpan) continue;
      const mx = toPx(m.x);
      const my = toPx(m.z);
      const isSelected = m.id === selectedId;

      ctx.beginPath();
      ctx.arc(mx, my, isSelected ? 4.5 : m.category === 'character' ? 3.5 : 2.3, 0, Math.PI * 2);
      ctx.fillStyle = isSelected ? '#ffffff' : m.colorHex;
      ctx.fill();
      if (isSelected) {
        ctx.strokeStyle = '#f59e0b';
        ctx.lineWidth = 1.5;
        ctx.stroke();
      }
    }

    // Draw camera position & look cone
    const cx = Math.max(6, Math.min(MINIMAP_PX - 6, toPx(telemetry.targetX)));
    const cy = Math.max(6, Math.min(MINIMAP_PX - 6, toPx(telemetry.targetZ)));

    ctx.save();
    ctx.translate(cx, cy);
    ctx.rotate(-telemetry.azimuth);
    ctx.fillStyle = 'rgba(250, 204, 21, 0.22)';
    ctx.beginPath();
    ctx.moveTo(0, 0);
    ctx.lineTo(-11, -18);
    ctx.lineTo(11, -18);
    ctx.closePath();
    ctx.fill();
    ctx.restore();

    ctx.beginPath();
    ctx.arc(cx, cy, 4, 0, Math.PI * 2);
    ctx.fillStyle = '#fde047';
    ctx.fill();
    ctx.strokeStyle = '#121914';
    ctx.lineWidth = 1.5;
    ctx.stroke();
  }, [telemetry, selectedId]);

  const handleClick = (e: React.MouseEvent<HTMLCanvasElement>) => {
    const rect = e.currentTarget.getBoundingClientRect();
    const nx = (e.clientX - rect.left) / rect.width - 0.5;
    const nz = (e.clientY - rect.top) / rect.height - 0.5;
    const worldX = Math.max(-MAP_SIZE / 2, Math.min(MAP_SIZE / 2, nx * VIEW_SPAN));
    const worldZ = Math.max(-MAP_SIZE / 2, Math.min(MAP_SIZE / 2, nz * VIEW_SPAN));
    onJumpTo(worldX, worldZ);
  };

  return (
    <div className="bg-[#121914]/92 border border-white/15 rounded-xl p-2 shadow-xl pointer-events-auto">
      <div className="flex items-center justify-between px-1 pb-1.5 text-[11px] text-stone-300">
        <span className="font-display font-semibold">الخريطة المصغرة</span>
        <span className="text-stone-400">اضغط للانتقال</span>
      </div>
      <div
        className="relative rounded-lg overflow-hidden border border-white/10 cursor-crosshair"
        style={{ width: MINIMAP_PX, height: MINIMAP_PX }}
      >
        <canvas ref={bgCanvasRef} width={MINIMAP_PX} height={MINIMAP_PX} className="block" />
        <canvas
          ref={fgCanvasRef}
          width={MINIMAP_PX}
          height={MINIMAP_PX}
          onClick={handleClick}
          className="absolute inset-0 block"
          title="اضغط على أي موقع للانتقال بالكاميرا"
        />
        <span className="absolute top-1 left-1/2 -translate-x-1/2 text-[10px] font-mono-num text-stone-200/80 pointer-events-none">
          N
        </span>
      </div>
    </div>
  );
}
