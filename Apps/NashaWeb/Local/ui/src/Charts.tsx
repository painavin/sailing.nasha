// The two charts (uPlot): speed against time with the moving threshold, and
// distance from the Stay anchor with the diameter setting.
import { haversineM } from '@site/components/map/geo';
import { useEffect, useRef } from 'react';
import uPlot from 'uplot';
import 'uplot/dist/uPlot.min.css';
import { knots } from './format';
import type { GpsFix, LabelEvent } from './types';
import type { AttemptView } from './visible';

export interface ChartData {
  x: number[];
  // null where the playhead has not reached yet: the future is not drawn.
  series: (number | null)[][];
}

const seconds = (gpsFix: GpsFix, start: number): number => (Date.parse(gpsFix.time) - start) / 1000;

// Seconds since the window's first GPS fix, speeds in knots, and the threshold
// as a flat line; only up to the playhead.
export function speedData(
  gpsFixes: readonly GpsFix[],
  labels: readonly (LabelEvent | undefined)[],
  playhead: number,
): ChartData {
  const start = Date.parse(gpsFixes[0]?.time ?? '');
  const reached = (gpsFixIdx: number) => gpsFixIdx <= playhead;
  return {
    x: gpsFixes.map((gpsFix) => seconds(gpsFix, start)),
    series: [
      gpsFixes.map((_, idx) => (reached(idx) ? knots(labels[idx]?.speedMps ?? 0) : null)),
      gpsFixes.map((_, idx) => (reached(idx) ? knots(labels[idx]?.thresholdMps ?? 0) : null)),
    ],
  };
}

// The candidate being tested: its GPS fixes by distance from the anchor against
// the Stay diameter, up to the playhead.
export function anchorData(
  gpsFixes: readonly GpsFix[],
  testing: AttemptView | undefined,
  playhead: number,
): ChartData {
  const anchor = testing ? gpsFixes[testing.event.anchorIdx] : undefined;
  if (!testing || !anchor) {
    return { x: [], series: [[], []] };
  }
  const start = Date.parse(gpsFixes[0]?.time ?? '');
  const x: number[] = [];
  const distance: (number | null)[] = [];
  for (let gpsFixIdx = testing.event.anchorIdx; gpsFixIdx <= testing.event.lastIdx; gpsFixIdx++) {
    const gpsFix = gpsFixes[gpsFixIdx];
    if (gpsFix) {
      x.push(seconds(gpsFix, start));
      distance.push(
        gpsFixIdx <= playhead
          ? haversineM([anchor.longitude, anchor.latitude], [gpsFix.longitude, gpsFix.latitude])
          : null,
      );
    }
  }
  return {
    x,
    series: [
      distance,
      distance.map((value) => (value === null ? null : testing.event.stayDiameterM)),
    ],
  };
}

// Axis text, ticks and grid in colours that read on the page of the current
// theme.
function axisColours(dark: boolean) {
  const text = dark ? '#e6e6e6' : '#222222';
  const line = dark ? '#ffffff30' : '#00000020';
  return { stroke: text, grid: { stroke: line }, ticks: { stroke: line } };
}

interface Props {
  title: string;
  yLabel: string;
  data: ChartData;
  // Seconds since the window's first GPS fix at the playhead.
  playheadSeconds: number;
  // Changes when the x axis does (a new window or candidate), so the chart is
  // made again only then.
  xKey: string;
  dark: boolean;
}

export function Chart({ title, yLabel, data, playheadSeconds, xKey, dark }: Props) {
  const latest = useRef(data);
  const box = useRef<HTMLDivElement>(null);
  const chart = useRef<uPlot | null>(null);
  const playhead = useRef(playheadSeconds);

  useEffect(() => {
    latest.current = data;
  }, [data]);

  useEffect(() => {
    const element = box.current;
    if (!element) {
      return;
    }
    const observer = new ResizeObserver(() => {
      chart.current?.setSize({ width: element.clientWidth, height: 180 });
    });
    observer.observe(element);
    return () => {
      observer.disconnect();
    };
  }, []);

  useEffect(() => {
    if (!box.current || latest.current.x.length === 0) {
      return;
    }
    const plot = new uPlot(
      {
        width: box.current.clientWidth || 600,
        height: 180,
        scales: { x: { time: false } },
        axes: [
          { label: 'seconds since the first GPS fix', ...axisColours(dark) },
          { label: yLabel, ...axisColours(dark) },
        ],
        series: [
          {},
          { label: yLabel, stroke: dark ? '#5aa9ff' : '#0b5cad', width: 2 },
          { label: 'setting', stroke: dark ? '#ff7aa8' : '#c2255c', dash: [6, 4], width: 2 },
        ],
        hooks: {
          draw: [
            (u) => {
              const left = Math.round(u.valToPos(playhead.current, 'x', true));
              u.ctx.save();
              u.ctx.strokeStyle = dark ? '#ffffff' : '#000000';
              u.ctx.lineWidth = 2;
              u.ctx.beginPath();
              u.ctx.moveTo(left, u.bbox.top);
              u.ctx.lineTo(left, u.bbox.top + u.bbox.height);
              u.ctx.stroke();
              u.ctx.restore();
            },
          ],
        },
      },
      [latest.current.x, ...latest.current.series] as uPlot.AlignedData,
      box.current,
    );
    chart.current = plot;
    return () => {
      plot.destroy();
      chart.current = null;
    };
  }, [xKey, yLabel, dark]);

  useEffect(() => {
    chart.current?.setData([data.x, ...data.series] as uPlot.AlignedData);
  }, [data]);

  useEffect(() => {
    playhead.current = playheadSeconds;
    chart.current?.redraw(false);
  }, [playheadSeconds]);

  return (
    <div>
      <strong>{title}</strong>
      {data.x.length === 0 ? <p>Nothing to draw yet.</p> : null}
      <div ref={box} />
    </div>
  );
}
