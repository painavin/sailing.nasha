/*
 * Module Name
 *
 *      Parts.tsx
 *
 * Reference
 *
 *      docs/architecture/site/accessibility-and-performance.md section 1
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      Small pieces both logbook pages use. Status is always text plus a shape,
 *      never colour alone.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type {
  ProjectKind,
  ProjectPriority,
  ProjectStatus,
  TaskStatus,
} from '../data/logbook-api';
import { Icon, type IconName } from './Icons';
import { statusLabel, type Job } from '../data/kind';
import {
  PRIORITY_LABELS,
  TASK_STATUS_LABELS,
  type Timing,
} from '../data/model';

const STATUS_STYLE: Record<ProjectStatus, { cls: string; icon: IconName }> = {
  Planned: { cls: 'planned', icon: 'planned' },
  Active: { cls: 'active', icon: 'progress' },
  Blocked: { cls: 'blocked', icon: 'paused' },
  Complete: { cls: 'complete', icon: 'complete' },
  Cancelled: { cls: 'cancelled', icon: 'cancelled' },
};

const TASK_ICON: Record<TaskStatus, IconName> = {
  ToDo: 'box',
  InProgress: 'boxHalf',
  Blocked: 'boxBlocked',
  Done: 'boxDone',
};

export function StatusChip({
  status,
  kind = 'Project',
}: {
  status: ProjectStatus;
  kind?: ProjectKind;
}) {
  const style = STATUS_STYLE[status];
  return (
    <span className={`lb-chip lb-st-${style.cls}`}>
      <Icon name={style.icon} />
      {statusLabel(status, kind)}
    </span>
  );
}

export function PriorityTag({ priority }: { priority: ProjectPriority }) {
  return (
    <span className={`lb-prio lb-prio-${priority.toLowerCase()}`}>
      {priority === 'High' && <Icon name="flag" />}
      {PRIORITY_LABELS[priority]}
      <span className="sr-only"> priority</span>
    </span>
  );
}

export function TaskIcon({ status }: { status: TaskStatus }) {
  return <Icon name={TASK_ICON[status]} />;
}

export function TaskStatusTag({ status }: { status: TaskStatus }) {
  const cls = status === 'InProgress' ? 'in-progress' : status.toLowerCase();
  return (
    <span className={`lb-tstat lb-tstat-${cls}`}>
      <TaskIcon status={status} />
      {TASK_STATUS_LABELS[status]}
    </span>
  );
}

// What the server worked out for an open job: overdue, or due soon.
export function jobTiming(job: Job | null, open: boolean): Timing | null {
  if (job === null || !open) {
    return null;
  }
  if (job.overdue) {
    return { kind: 'overdue', text: 'Overdue' };
  }
  return job.dueSoon ? { kind: 'soon', text: 'Due soon' } : null;
}

export function TimingTag({ timing }: { timing: Timing | null }) {
  if (timing === null) {
    return null;
  }
  return (
    <span className={`lb-due lb-due-${timing.kind}`}>
      {timing.kind === 'overdue' && <Icon name="alert" />}
      {timing.text}
    </span>
  );
}

// The person's initial; the assignees alternate between the prototype's two
// avatar colours.
export function Who({
  name,
  tone = 0,
  former = false,
}: {
  name: string | null;
  tone?: number;
  former?: boolean;
}) {
  if (name === null) {
    return <span className="lb-who lb-who-none">Unassigned</span>;
  }
  return (
    <span className={`lb-who lb-who-${tone % 2 === 0 ? 'a' : 'b'}`}>
      <span className="lb-avatar" aria-hidden="true">
        {name.slice(0, 1).toUpperCase()}
      </span>
      {name}
      {former && <FormerTag />}
    </span>
  );
}

// "(former)" after the name of someone who has left; the name stays theirs.
export function FormerTag() {
  return <span className="lb-former"> (former)</span>;
}

// Width set through the DOM, never a style attribute, which the CSP blocks
// (site-plumbing §3).
export function Bar({ percent, label }: { percent: number; label?: string }) {
  const clamped = Math.max(0, Math.min(100, percent));
  const fill = (element: HTMLSpanElement | null) => {
    if (element !== null) {
      element.style.width = `${String(clamped)}%`;
    }
  };
  return label === undefined ? (
    <span className="lb-bar" aria-hidden="true">
      <span ref={fill} />
    </span>
  ) : (
    <span className="lb-bar" role="img" aria-label={label}>
      <span ref={fill} />
    </span>
  );
}

export function formatSize(bytes: number): string {
  return bytes >= 1e6
    ? `${(bytes / 1e6).toFixed(1)} MB`
    : `${String(Math.max(1, Math.round(bytes / 1e3)))} KB`;
}
