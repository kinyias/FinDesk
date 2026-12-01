import { useState } from 'react';
import { formatCompactVnd, formatVnd } from '../../utils/formatters';

export interface ChartDataPoint {
  key: string;
  label: string;
  revenue: number;
  grossProfit?: number | null;
  orderCount?: number;
}

interface RevenueProfitBarChartProps {
  data: ChartDataPoint[];
  showProfit: boolean;
  height?: number;
  emptyText?: string;
}

export function RevenueProfitBarChart({
  data,
  showProfit,
  height = 220,
  emptyText = 'Chưa có dữ liệu phát sinh trong kỳ.',
}: RevenueProfitBarChartProps) {
  const [hoveredIdx, setHoveredIdx] = useState<number | null>(null);

  if (data.length === 0) {
    return (
      <div
        className="flex items-center justify-center border border-dashed border-slate-200 rounded bg-slate-50 text-xs text-slate-500"
        style={{ height }}
      >
        {emptyText}
      </div>
    );
  }

  const maxMagnitude = Math.max(
    1,
    ...data.map((d) =>
      Math.max(Math.abs(d.revenue), showProfit && d.grossProfit ? Math.abs(d.grossProfit) : 0),
    ),
  );

  const width = 760;
  const padLeft = 58;
  const padRight = 16;
  const padTop = 18;
  const padBottom = 34;
  const plotW = width - padLeft - padRight;
  const plotH = height - padTop - padBottom;
  const stepX = plotW / data.length;
  const showAllLabels = data.length <= 12;

  const gridRatios = [1, 0.5, 0];
  const activePoint = hoveredIdx !== null ? data[hoveredIdx] : null;

  return (
    <div className="space-y-2">
      <div className="flex flex-wrap items-center justify-between gap-2 text-xs">
        <div className="flex items-center gap-4">
          <span className="inline-flex items-center gap-1.5 text-slate-700 font-medium">
            <span className="w-2.5 h-2.5 rounded-sm bg-[#0070F4]" />
            <span>Doanh thu thuần</span>
          </span>
          {showProfit && (
            <span className="inline-flex items-center gap-1.5 text-slate-700 font-medium">
              <span className="w-2.5 h-2.5 rounded-sm bg-emerald-500" />
              <span>Lợi nhuận gộp</span>
            </span>
          )}
        </div>

        {activePoint ? (
          <div className="text-[11px] text-slate-700 bg-slate-50 border border-slate-200 rounded px-2 py-0.5 tabular-nums">
            <strong className="text-slate-900">{activePoint.label}</strong>
            {activePoint.orderCount !== undefined ? ` · ${activePoint.orderCount} đơn` : ''} · DT:{' '}
            <strong className="text-[#0070F4]">{formatVnd(activePoint.revenue)}</strong>
            {showProfit &&
              activePoint.grossProfit !== undefined &&
              activePoint.grossProfit !== null && (
                <>
                  {' '}
                  · LN gộp:{' '}
                  <strong className="text-emerald-700">{formatVnd(activePoint.grossProfit)}</strong>
                </>
              )}
          </div>
        ) : (
          <span className="text-[11px] text-slate-400">Rê chuột vào cột để xem chi tiết</span>
        )}
      </div>

      <svg
        viewBox={`0 0 ${width} ${height}`}
        className="w-full overflow-visible select-none"
        style={{ height }}
        role="img"
        aria-label="Biểu đồ Doanh thu và Lợi nhuận"
      >
        {gridRatios.map((ratio) => {
          const y = padTop + plotH * (1 - ratio);
          const tickVal = Math.round(maxMagnitude * ratio);
          return (
            <g key={ratio}>
              <line
                x1={padLeft}
                x2={width - padRight}
                y1={y}
                y2={y}
                stroke={ratio === 0 ? '#CBD5E1' : '#E2E8F0'}
                strokeDasharray={ratio === 0 ? undefined : '3 3'}
                strokeWidth={1}
              />
              <text
                x={padLeft - 8}
                y={y + 3}
                textAnchor="end"
                className="fill-slate-400 text-[10px] tabular-nums"
              >
                {ratio === 0 ? '0' : formatCompactVnd(tickVal)}
              </text>
            </g>
          );
        })}

        {data.map((d, idx) => {
          const centerX = padLeft + idx * stepX + stepX / 2;
          const groupW = Math.min(28, Math.max(6, stepX * 0.68));
          const barW = showProfit ? Math.max(3, (groupW - 2) / 2) : Math.max(5, groupW);

          const revHeight = Math.max(0, (Math.max(0, d.revenue) / maxMagnitude) * plotH);
          const revY = padTop + plotH - revHeight;
          const revX = showProfit ? centerX - barW - 1 : centerX - barW / 2;

          const profitVal = showProfit && d.grossProfit ? d.grossProfit : 0;
          const profitHeight = Math.max(0, (Math.abs(profitVal) / maxMagnitude) * plotH);
          const profitY = padTop + plotH - profitHeight;
          const profitX = centerX + 1;

          const labelVisible =
            showAllLabels || idx === 0 || idx === data.length - 1 || idx % 5 === 0;

          return (
            <g
              key={d.key}
              className="cursor-pointer"
              onMouseEnter={() => setHoveredIdx(idx)}
              onMouseLeave={() => setHoveredIdx(null)}
            >
              {hoveredIdx === idx && (
                <rect
                  x={padLeft + idx * stepX}
                  y={padTop}
                  width={stepX}
                  height={plotH}
                  fill="#EFF6FF"
                  rx={3}
                />
              )}
              <rect
                x={revX}
                y={revY}
                width={barW}
                height={revHeight}
                fill="#0070F4"
                rx={2}
                opacity={hoveredIdx === null || hoveredIdx === idx ? 0.95 : 0.65}
              />
              {showProfit && d.grossProfit !== undefined && d.grossProfit !== null && (
                <rect
                  x={profitX}
                  y={profitY}
                  width={barW}
                  height={profitHeight}
                  fill={profitVal < 0 ? '#DC2626' : '#10B981'}
                  rx={2}
                  opacity={hoveredIdx === null || hoveredIdx === idx ? 0.95 : 0.65}
                />
              )}
              {labelVisible && (
                <text
                  x={centerX}
                  y={height - 10}
                  textAnchor="middle"
                  className="fill-slate-500 text-[10px] tabular-nums"
                >
                  {d.label.length > 10 ? `${d.label.slice(0, 9)}…` : d.label}
                </text>
              )}
            </g>
          );
        })}
      </svg>
    </div>
  );
}
